"""Process isolation for Linux demo captures. No Unity credentials are needed."""

import argparse
from contextlib import contextmanager, ExitStack
import json
import os
from pathlib import Path
import resource
import select
import shutil
import subprocess
import tempfile
import time

from profiles import GAMES, check_installed

TRIAL_VIDEO = "trial.mp4"


@contextmanager
def player_profile(role, output, display):
    """Keep the profile ephemeral and retain each role's log after cleanup."""
    if role not in ("host", "guest", "solo"):
        raise ValueError("Unknown recording role")
    diagnostics = Path(output).resolve() / "diagnostics"
    diagnostics.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=f"cgs-{role}-") as directory:
        root = Path(directory).resolve()
        env = {key: os.environ[key] for key in ("PATH", "LANG", "XAUTHORITY") if key in os.environ}
        env.update(CGS_DEMO_ROLE=role, CGS_DEMO_PROFILE=str(root), HOME=str(root),
                   DISPLAY=display, LIBGL_ALWAYS_SOFTWARE="1")
        for name in ("config", "data", "cache", "runtime"):
            path = root / ("." + name)
            path.mkdir(mode=0o700)
            env[f"XDG_{name.upper()}_{'DIR' if name == 'runtime' else 'HOME'}"] = str(path)
        width, height = (1920, 1080) if role == "solo" else (1280, 720)
        args = ["--cgs-demo", "-language=en", "-screen-fullscreen", "0",
                "-screen-width", str(width), "-screen-height", str(height),
                "-logFile", str(diagnostics / f"{role}.log")]
        yield env, args


@contextmanager
def running(command, **options):
    process = subprocess.Popen(command, **options)
    try:
        yield process
    finally:
        if process.poll() is None:
            process.terminate()
            try:
                process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


def wait_for(root, markers, players, seconds, captures=()):
    deadline = time.monotonic() + seconds
    while True:
        for role, player in players.items():
            if player.poll() is not None:
                raise RuntimeError(f"{role} exited before {markers} with status {player.returncode}")
        for capture in captures:
            capture.drain()
        if all((root / name).is_file() for name in markers):
            return
        if time.monotonic() >= deadline:
            missing = [name for name in markers if not (root / name).is_file()]
            raise TimeoutError(f"Waiting for {missing}")
        time.sleep(0.05)


class ReplicationDrift(ValueError):
    """Both actions replicated but no single continuous trim fits them."""


def response_delta(root):
    host, guest = [(root / f"{role}.response").read_text().splitlines() for role in ("host", "guest")]
    if len(host) != 3 or host[:2] != guest[:2] or not host[0].isdigit() or host[1] != (root / "response").read_text():
        raise ValueError("Host response identity mismatch")
    if not 288 <= int(host[2]) <= 315 or not 280 <= int(guest[2]) < 330:
        raise ValueError("Host response outside the shot")
    return int(host[2]) - int(guest[2])


def alignment(root, exchange=False):
    events = {}
    for role in ("guest", "host"):
        network_id, card, frame = (root / f"{role}.drop").read_text().splitlines()
        flip = int((root / f"{role}.flip").read_text())
        if not network_id.isdigit() or not card or not 0 <= int(frame) < flip < 330:
            raise ValueError(f"Invalid {role} events")
        events[role] = (network_id, card, int(frame), flip)
    guest, host = events["guest"], events["host"]
    if guest[:2] != host[:2] or not 98 <= guest[2] <= 120 or guest[3] < 190:
        raise ValueError("Gesture or replicated card mismatch")
    # A single trim must put BOTH host events zero to five frames after the guest.
    # Intersect the allowed offsets, then keep as much of the opening as possible.
    drop_delta, flip_delta = host[2] - guest[2], host[3] - guest[3]
    lower = max(-30, drop_delta - 5, flip_delta - 5)
    upper = min(30, drop_delta, flip_delta)
    if exchange:
        # For the reply, the guest must see the card at or after the host.
        delta = response_delta(root)
        lower, upper = max(lower, delta), min(upper, delta + 5)
    if lower > upper:
        raise ReplicationDrift("Replication drift exceeds available handles or five output frames")
    host_trim, guest_trim = max(0, lower), max(0, -upper)
    if host[3] - host_trim >= 300 or guest[3] - guest_trim >= 300:
        raise ValueError("Flip falls outside the final ten-second cut")
    return host_trim, guest_trim


def compose(root, output, exchange=False):
    host, guest = alignment(root, exchange)
    count = 330 if exchange else 300
    inputs = ["-i", str(root / "host.mkv"), "-i", str(root / "guest.mkv")]
    video = output / TRIAL_VIDEO
    font = Path("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf")
    if not font.exists():
        font = Path("/System/Library/Fonts/Supplemental/Arial.ttf")
    filters = (
        f"[0:v]trim=start_frame={host},setpts=PTS-STARTPTS,scale=960:540[left];"
        f"[1:v]trim=start_frame={guest},setpts=PTS-STARTPTS,scale=960:540[right];"
        "[left][right]hstack,pad=1920:1080:0:270:color=0x101929,"
        f"drawtext=fontfile={font}:text='Player 1   /   Host':fontsize=46:fontcolor=white:x=480-tw/2:y=154,"
        f"drawtext=fontfile={font}:text='Player 2   /   Guest':fontsize=46:fontcolor=white:x=1440-tw/2:y=154"
    )
    if not exchange:
        filters += f",drawtext=fontfile={font}:text='Play together with friends.':fontsize=58:fontcolor=white:x=(w-tw)/2:y=902"
    subprocess.run(["ffmpeg", "-nostdin", "-loglevel", "error", *inputs, "-filter_complex", filters,
                    "-frames:v", str(count), "-r", "30", "-c:v", "libx264", "-crf", "17", "-pix_fmt", "yuv420p",
                    "-movflags", "+faststart", str(video)], check=True, timeout=300)
    verify_video(video, count)


def verify_video(video, count=300):
    probe = subprocess.check_output(["ffprobe", "-v", "error", "-count_frames", "-select_streams", "v:0",
                                     "-show_streams", "-of", "json", str(video)], timeout=90)
    stream = json.loads(probe)["streams"][0]
    expected = {"codec_name": "h264", "width": 1920, "height": 1080, "avg_frame_rate": "30/1", "nb_read_frames": str(count)}
    if any(stream.get(key) != value for key, value in expected.items()):
        raise ValueError("Unexpected trial video format or frame count")


def launch(stack, player, role, root, output, backend, shot=None):
    env, args = stack.enter_context(player_profile(role, output, ""))
    env["CGS_DEMO_RUN"] = str(root)
    env["CGS_DEMO_GAMES"] = str(GAMES)
    if shot is not None:
        # The director parses solo gestures as JSON. LAN players compare a literal mode name.
        env["CGS_DEMO_SHOT"] = json.dumps(shot) if role == "solo" else shot
    (root / role).mkdir()
    size = "1920x1080" if role == "solo" else "1280x720"
    # Xvfb chooses a free display and reports its number through a pipe.
    display = stack.enter_context(running(["Xvfb", "-displayfd", "1", "-screen", "0", size + "x24",
                                           "-nolisten", "tcp"], stdout=subprocess.PIPE))
    if not select.select([display.stdout], [], [], 15)[0]:
        raise TimeoutError(f"{role} Xvfb startup stalled")
    number = display.stdout.readline().strip()
    if not number.isdigit():
        raise RuntimeError("Xvfb failed to allocate a display")
    env["DISPLAY"] = ":" + number.decode("ascii")
    process = stack.enter_context(running([str(player), "-force-" + backend, *args], env=env, cwd=env["HOME"]))
    return process, env["XDG_CONFIG_HOME"]


class Capture:
    """Drain atomically published PNGs in order, keeping just the last still on disk."""

    def __init__(self, stack, root, role, width, height, count=330):
        self.directory = root / role
        self.role = role
        self.size = width.to_bytes(4, "big") + height.to_bytes(4, "big")
        self.count = count
        self.index = 0
        self.total_bytes = 0
        # Mux without decoding. Recompressing on the same CPU would skew the rendering trial.
        self.encoder = stack.enter_context(running(
            ["ffmpeg", "-nostdin", "-loglevel", "error", "-f", "image2pipe", "-framerate", "30",
             "-vcodec", "png", "-i", "-", "-c:v", "copy", str(root / f"{role}.mkv")],
            stdin=subprocess.PIPE, bufsize=0))
        stack.callback(self.encoder.stdin.close)
        os.set_blocking(self.encoder.stdin.fileno(), False)

    def drain(self):
        if self.encoder.poll() is not None:
            raise RuntimeError(f"{self.role} encoder stopped early")
        if (self.directory / f"{self.index + 32:04}.png").exists():
            raise RuntimeError(f"{self.role} capture backlog exceeded 32 frames")
        while self.index < self.count:
            frame = self.directory / f"{self.index:04}.png"
            if not frame.exists():
                return
            data = memoryview(frame.read_bytes())
            if data[:8] != b"\x89PNG\r\n\x1a\n" or data[16:24] != self.size:
                raise ValueError(f"Invalid {self.role} frame {self.index}")
            self.total_bytes += len(data)
            self.write_frame(data)
            frame.replace(self.directory / "last.png")
            self.index += 1

    def write_frame(self, data):
        pipe = self.encoder.stdin
        while data:
            if not select.select([], [pipe], [], 10)[1]:
                raise TimeoutError(f"{self.role} encoder stalled at {self.index}")
            written = pipe.write(data)
            if written:
                data = data[written:]

    def finish(self):
        self.drain()
        if self.index != self.count:
            raise ValueError(f"Missing {self.role} frame {self.index}")
        self.encoder.stdin.close()
        if self.encoder.wait(timeout=30):
            raise RuntimeError(f"{self.role} encoding failed")


def verify_version(root, role, version):
    if (root / f"{role}.version").read_text() != version:
        raise ValueError(f"Unexpected {role} version")


def save_diagnostics(root, diagnostics):
    for path in root.iterdir():
        if path.is_file() and path.suffix != ".mkv":
            shutil.copy(path, diagnostics)
        elif path.is_dir():
            frames = sorted(path.glob("*.png"), key=lambda image: image.stat().st_mtime_ns)
            if frames:
                shutil.copy(frames[-1], diagnostics / (path.name + ".png"))


def paired(player, version, root, output, backend, exchange=False):
    shot = "shared" if exchange else None
    count = 360 if exchange else 330
    with ExitStack() as stack:
        sessions = {role: launch(stack, player, role, root, output, backend, shot) for role in ("host", "guest")}
        players = {role: session[0] for role, session in sessions.items()}
        markers = ["host.ready", "guest.ready", "card"]
        if exchange:
            markers.append("response")
        wait_for(root, markers, players, 360)
        captures = [Capture(stack, root, role, 1280, 720, count) for role in players]
        start = time.monotonic()
        (root / "start").touch()
        wait_for(root, ["host.done", "guest.done"], players, 960, captures)
        duration = time.monotonic() - start
        (root / "finish").touch()
        for role, process in players.items():
            if process.wait(timeout=30):
                raise RuntimeError(f"{role} failed at shutdown")
            verify_version(root, role, version)
            check_installed(sessions[role][1], role)
        for capture in captures:
            capture.finish()
    return duration, captures


def trial(player, version, output, backend):
    output.mkdir(parents=True, exist_ok=False)
    diagnostics = output / "diagnostics"
    diagnostics.mkdir()
    with tempfile.TemporaryDirectory() as directory:
        root = Path(directory)
        try:
            if shutil.disk_usage(root).free < 4 * 1024**3:
                raise RuntimeError("Trial requires 4 GiB of free temporary space")
            start = time.monotonic()
            with ExitStack() as stack:
                solo, _ = launch(stack, player, "solo", root, output, backend)
                if solo.wait(timeout=300):
                    raise RuntimeError("Solo sample failed")
            verify_version(root, "solo", version)
            with ExitStack() as stack:
                sample = Capture(stack, root, "solo", 1920, 1080, 30)
                sample.finish()
            solo_time = time.monotonic() - start
            duration, captures = paired(player, version, root, output, backend)
            solo_seconds = float((root / "solo.seconds").read_text())
            usage = resource.getrusage(resource.RUSAGE_CHILDREN)
            stats = {
                "version": version,
                "backend": backend,
                "solo_seconds_with_startup": solo_time,
                "solo_fps": 30 / solo_seconds,
                "solo_png_bytes": sample.total_bytes,
                "paired_png_bytes": sum(c.total_bytes for c in captures),
                "paired_seconds": duration,
                "paired_fps": 330 / duration,
                "peak_child_rss_kib": usage.ru_maxrss,
                "cpu_seconds": usage.ru_utime + usage.ru_stime,
                "png_bytes": sample.total_bytes + sum(c.total_bytes for c in captures),
                "intermediate_bytes": sum(f.stat().st_size for f in root.glob("*.mkv")),
            }
            (diagnostics / "metrics.json").write_text(json.dumps(stats, indent=2))
            compose(root, output)
        except Exception as error:
            (diagnostics / "failure.json").write_text(json.dumps({"error": str(error)}))
            raise
        finally:
            save_diagnostics(root, diagnostics)


def record_trial(player, version, output, backend):
    """Retry only timing drift once, with fresh processes, profiles and frame streams."""
    output.mkdir(parents=True, exist_ok=False)
    diagnostics = output / "diagnostics"
    diagnostics.mkdir()
    with tempfile.TemporaryDirectory(dir=output) as scratch:
        for attempt in (1, 2):
            work = Path(scratch) / str(attempt)
            destination = diagnostics
            try:
                trial(player, version, work, backend)
            except ReplicationDrift:
                if attempt == 2:
                    raise
                destination = diagnostics / "first-attempt"
                print("Replication drift. Retrying with fresh players.", flush=True)
                continue
            finally:
                if (work / "diagnostics").exists():
                    shutil.copytree(work / "diagnostics", destination, dirs_exist_ok=True)
            (work / TRIAL_VIDEO).replace(output / TRIAL_VIDEO)
            return


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("player", type=Path)
    parser.add_argument("version")
    parser.add_argument("output", type=Path)
    parser.add_argument("--backend", choices=["glcore", "vulkan"], required=True)
    arguments = parser.parse_args()
    record_trial(arguments.player.resolve(), arguments.version, arguments.output.resolve(), arguments.backend)
