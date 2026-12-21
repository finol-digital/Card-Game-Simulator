"""Process isolation for Linux demo captures. No Unity credentials are needed."""

import argparse
from contextlib import contextmanager, ExitStack
import json
import os
from pathlib import Path
import resource
import shutil
import subprocess
import tempfile
import time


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


def wait_for(root, markers, players, seconds):
    deadline = time.monotonic() + seconds
    while True:
        for role, player in players.items():
            if player.poll() is not None:
                raise RuntimeError(f"{role} exited before {markers} with status {player.returncode}")
        if all((root / name).is_file() for name in markers):
            return
        if time.monotonic() >= deadline:
            missing = [name for name in markers if not (root / name).is_file()]
            raise TimeoutError(f"Waiting for {missing}")
        time.sleep(0.05)


def alignment(root):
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
    # Use the same trim for both events in each continuous clip.
    delta = host[2] - guest[2]
    shift = delta - min(5, max(0, delta))
    if abs(shift) > 30 or not 0 <= host[3] - guest[3] - shift <= 5:
        raise ValueError("Replication drift exceeds available handles or five output frames")
    return max(0, shift), max(0, -shift)


def compose(root, output):
    host, guest = alignment(root)
    inputs = []
    for role, trim in (("host", host), ("guest", guest)):
        inputs.extend(["-framerate", "30", "-start_number", str(trim), "-i", str(root / role / "%04d.png")])
    video = output / "trial.mp4"
    font = Path("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf")
    if not font.exists():
        font = Path("/System/Library/Fonts/Supplemental/Arial.ttf")
    filters = (
        "[0:v]scale=960:540[left];[1:v]scale=960:540[right];"
        "[left][right]hstack,pad=1920:1080:0:270:color=0x101929,"
        f"drawtext=fontfile={font}:text='Player 1   /   Host':fontsize=46:fontcolor=white:x=480-tw/2:y=154,"
        f"drawtext=fontfile={font}:text='Player 2   /   Guest':fontsize=46:fontcolor=white:x=1440-tw/2:y=154,"
        f"drawtext=fontfile={font}:text='Play together with friends.':fontsize=58:fontcolor=white:x=(w-tw)/2:y=902"
    )
    subprocess.run(["ffmpeg", "-nostdin", "-loglevel", "error", *inputs, "-filter_complex", filters,
                    "-frames:v", "300", "-c:v", "libx264", "-crf", "17", "-pix_fmt", "yuv420p",
                    "-movflags", "+faststart", str(video)], check=True, timeout=300)
    probe = subprocess.check_output(["ffprobe", "-v", "error", "-count_frames", "-select_streams", "v:0",
                                     "-show_streams", "-of", "json", str(video)], timeout=90)
    stream = json.loads(probe)["streams"][0]
    expected = dict(codec_name="h264", width=1920, height=1080, avg_frame_rate="30/1", nb_read_frames="300")
    if any(stream.get(key) != value for key, value in expected.items()):
        raise ValueError("Unexpected trial video format or frame count")


def launch(stack, player, role, root, output, backend):
    env, args = stack.enter_context(player_profile(role, output, ""))
    env["CGS_DEMO_RUN"] = str(root)
    (root / role).mkdir()
    size = "1920x1080" if role == "solo" else "1280x720"
    # Xvfb chooses a free display and reports its number through a pipe.
    display = stack.enter_context(running(["Xvfb", "-displayfd", "1", "-screen", "0", size + "x24",
                                           "-nolisten", "tcp"], stdout=subprocess.PIPE))
    number = display.stdout.readline().strip()
    if not number.isdigit():
        raise RuntimeError("Xvfb failed to allocate a display")
    env["DISPLAY"] = ":" + number.decode("ascii")
    return stack.enter_context(running([str(player), "-force-" + backend, *args], env=env))


def verify_capture(root, role, count, version):
    if (root / f"{role}.version").read_text() != version:
        raise ValueError(f"Unexpected {role} version")
    width, height = (1920, 1080) if role == "solo" else (1280, 720)
    for frame in range(count):
        with (root / role / f"{frame:04}.png").open("rb") as image:
            header = image.read(24)
        if header[16:24] != width.to_bytes(4, "big") + height.to_bytes(4, "big"):
            raise ValueError(f"Wrong resolution for {role} frame {frame}")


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
                solo = launch(stack, player, "solo", root, output, backend)
                if solo.wait(timeout=300):
                    raise RuntimeError("Solo sample failed")
            verify_capture(root, "solo", 30, version)
            solo_time = time.monotonic() - start
            with ExitStack() as stack:
                players = {role: launch(stack, player, role, root, output, backend) for role in ("host", "guest")}
                wait_for(root, ["host.ready", "guest.ready", "card"], players, 360)
                start = time.monotonic()
                (root / "start").touch()
                wait_for(root, ["host.done", "guest.done"], players, 960)
                duration = time.monotonic() - start
                (root / "finish").touch()
                for role, process in players.items():
                    if process.wait(timeout=30):
                        raise RuntimeError(f"{role} failed at shutdown")
                    verify_capture(root, role, 330, version)
            usage = resource.getrusage(resource.RUSAGE_CHILDREN)
            stats = dict(version=version, backend=backend, solo_seconds_with_startup=solo_time,
                         paired_seconds=duration, paired_fps=330 / duration,
                         peak_child_rss_kib=usage.ru_maxrss, cpu_seconds=usage.ru_utime + usage.ru_stime,
                         png_bytes=sum(f.stat().st_size for f in root.glob("*/*.png")))
            (diagnostics / "metrics.json").write_text(json.dumps(stats, indent=2))
            compose(root, output)
        except Exception as error:
            (diagnostics / "failure.json").write_text(json.dumps({"error": str(error)}))
            raise
        finally:
            for path in root.iterdir():
                if path.is_file():
                    shutil.copy(path, diagnostics)
                else:
                    frames = sorted(path.glob("*.png"))
                    if frames:
                        shutil.copy(frames[-1], diagnostics / (path.name + ".png"))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("player", type=Path)
    parser.add_argument("version")
    parser.add_argument("output", type=Path)
    parser.add_argument("--backend", choices=["glcore", "vulkan"], required=True)
    arguments = parser.parse_args()
    trial(arguments.player.resolve(), arguments.version, arguments.output.resolve(), arguments.backend)
