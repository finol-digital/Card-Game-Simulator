"""Check player isolation without launching Unity."""

from contextlib import ExitStack
import json
import os
import shutil
import subprocess
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

from profiles import check_installed
from review_trial import project, review
from record import (Capture, ReplicationDrift, alignment, compose, launch, player_profile, record_trial,
                    save_diagnostics, wait_for)


class ProfileTests(unittest.TestCase):
    def test_player_launch_contract(self):
        with ExitStack() as stack:
            root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
            run = stack.enter_context(patch("record.running"))
            stack.enter_context(patch("record.select.select", return_value=([1], [], [])))
            display = run.return_value.__enter__.return_value
            display.stdout.readline.return_value = b"12"
            solo = {"id": "home", "steps": []}
            for role, shot in (("guest", "shared"), ("host", "shared"), ("solo", solo)):
                launch(stack, "player", role, root, root, "glcore", shot)
                env = run.call_args[1]["env"]
                self.assertEqual(env["CGS_DEMO_ROLE"], role)
                value = env["CGS_DEMO_SHOT"]
                self.assertEqual(json.loads(value) if role == "solo" else value, shot)

    def test_profiles_exclude_existing_settings_and_downloads(self):
        with tempfile.TemporaryDirectory() as output:
            relative = Path("unity3d/Finol Digital LLC/Card Game Simulator")
            personal = Path(output) / relative
            settings = personal / "prefs"
            deck = personal / "games/other/decks/saved.txt"
            deck.parent.mkdir(parents=True)
            deck.write_text("private")
            settings.write_text("old settings")
            with patch.dict(os.environ, HOME=output, XDG_CONFIG_HOME=output):
                with player_profile("guest", output, ":11") as (env, _):
                    config = Path(env["XDG_CONFIG_HOME"])
                    app = config / relative
                    self.assertFalse(app.exists())
                    games = app / "games"
                    for name in ("Standard Playing Cards", "Dominoes", "Mahjong"):
                        folder = games / (name + "@www.cardgamesimulator.com")
                        folder.mkdir(parents=True)
                        (folder / "cgs.json").touch()
                    check_installed(config, "guest")
                    with self.assertRaisesRegex(ValueError, "Arcmage"):
                        check_installed(config, "solo", "Arcmage")
                    extra = games / "other"
                    extra.mkdir()
                    (extra / "cgs.json").touch()
                    with self.assertRaisesRegex(ValueError, "guest profile"):
                        check_installed(config, "guest")
                    check_installed(config, "solo", "other")
                    (extra / "cgs.json").unlink()
                    (games / "Mahjong@www.cardgamesimulator.com/cgs.json").unlink()
                    with self.assertRaisesRegex(ValueError, "guest profile"):
                        check_installed(config, "guest")
            self.assertFalse(config.exists())
            self.assertEqual(deck.read_text(), "private")
            self.assertEqual(settings.read_text(), "old settings")

    def test_concurrent_players_and_failure_cleanup(self):
        with tempfile.TemporaryDirectory() as output:
            sentinel = Path(output) / "deck"
            sentinel.write_text("personal")
            with patch.dict(os.environ, HOME=output, XDG_CONFIG_HOME=output, UNITY_PASSWORD="dummy"):
                with player_profile("host", output, ":10") as (host, host_args):
                    host_deck = Path(host["XDG_CONFIG_HOME"]) / "deck"
                    host_deck.write_text("host")
                    with self.assertRaisesRegex(RuntimeError, "interrupted"):
                        self.interrupt_guest(output, host, host_args)
                    self.assertEqual(host_deck.read_text(), "host")
                self.assertFalse(Path(host["HOME"]).exists())
                self.assertEqual((Path(output) / "diagnostics/guest.log").read_text(), "failure")
                self.assertEqual(sentinel.read_text(), "personal")

    def interrupt_guest(self, output, host, host_args):
        with player_profile("guest", output, ":11") as (guest, guest_args):
            for key in ("HOME", "DISPLAY", "XDG_CONFIG_HOME", "XDG_DATA_HOME",
                        "XDG_CACHE_HOME", "XDG_RUNTIME_DIR"):
                self.assertNotEqual(host[key], guest[key])
            self.assertNotIn("UNITY_PASSWORD", guest)
            self.assertNotEqual(host_args[-1], guest_args[-1])
            self.assertIn("-language=en", guest_args)
            self.addCleanup(self.check_removed, Path(guest["HOME"]))
            Path(guest_args[-1]).write_text("failure")
            self.assertFalse((Path(guest["XDG_CONFIG_HOME"]) / "deck").exists())
            raise RuntimeError("interrupted")

    def check_removed(self, path):
        self.assertFalse(path.exists())


class TrialTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        for role, drop, flip in (("host", 108, 202), ("guest", 100, 194)):
            (self.root / (role + ".drop")).write_text(f"12\nace\n{drop}")
            (self.root / (role + ".flip")).write_text(str(flip))

    def test_capture_budget_accounts_for_handles_and_both_players(self):
        metrics = {"solo_fps": 15, "paired_fps": 5, "solo_png_bytes": 300, "paired_png_bytes": 6600}
        result = project(metrics)
        self.assertEqual(result["capture_seconds"], 192)
        self.assertEqual(result["estimated_png_bytes"], 23700)
        self.assertTrue(result["within_45_minute_capture_target"])
        metrics["paired_fps"] = 0.1
        self.assertFalse(project(metrics)["within_45_minute_capture_target"])
        for invalid in (0, -1, float("nan"), float("inf")):
            metrics["solo_fps"] = invalid
            with self.assertRaisesRegex(ValueError, "solo_fps"):
                project(metrics)

    def test_hosted_drift_needs_a_fresh_capture(self):
        for role, drop, flip in (("host", 101, 197), ("guest", 102, 190)):
            (self.root / f"{role}.drop").write_text(f"4\n2_of_diamonds\n{drop}")
            (self.root / f"{role}.flip").write_text(str(flip))
        with self.assertRaises(ReplicationDrift):
            alignment(self.root)

    def test_only_drift_retries_and_keeps_diagnostics(self):
        output = self.root / "output"

        def attempt(player, version, work, backend):
            logs = work / "diagnostics"
            logs.mkdir(parents=True)
            (logs / "guest.step").write_text(work.name)
            if work.name == "1":
                raise ReplicationDrift("drift")
            (work / "trial.mp4").write_bytes(b"second")

        with patch("record.trial", side_effect=attempt):
            record_trial("player", "version", output, "glcore")
        self.assertEqual((output / "diagnostics/first-attempt/guest.step").read_text(), "1")
        self.assertEqual((output / "diagnostics/guest.step").read_text(), "2")
        self.assertEqual((output / "trial.mp4").read_bytes(), b"second")

    def test_retry_is_bounded_and_never_hides_wrong_identity(self):
        for error, attempts in ((ReplicationDrift("drift"), 2), (ValueError("wrong card"), 1)):
            output = self.root / str(attempts)
            with patch("record.trial", side_effect=error) as run:
                with self.assertRaises(type(error)):
                    record_trial("player", "version", output, "glcore")
                self.assertEqual(run.call_count, attempts)
                self.assertFalse((output / "trial.mp4").exists())

    def test_continuous_alignment(self):
        self.assertEqual(alignment(self.root), (3, 0))
        (self.root / "host.drop").write_text("12\nace\n98")
        (self.root / "host.flip").write_text("192")
        self.assertEqual(alignment(self.root), (0, 2))

    def test_trim_satisfies_both_drop_and_flip(self):
        (self.root / "host.flip").write_text("205")
        self.assertEqual(alignment(self.root), (6, 0))
        (self.root / "host.flip").write_text("208")
        with self.assertRaisesRegex(ValueError, "drift"):
            alignment(self.root)

    def test_late_flip_cannot_be_trimmed_out(self):
        (self.root / "host.flip").write_text("315")
        (self.root / "guest.flip").write_text("307")
        with self.assertRaisesRegex(ValueError, "outside"):
            alignment(self.root)

    def test_wrong_identity_or_drift(self):
        for event in ["13\nace\n108", "12\nking\n108", "12\nace\n150", "12\nace\n90"]:
            with self.subTest(event=event):
                (self.root / "host.drop").write_text(event)
                with self.assertRaises(ValueError):
                    alignment(self.root)

    def test_missing_peer_or_late_setup(self):
        peer = Mock()
        peer.poll.return_value = None
        with self.assertRaises(TimeoutError):
            wait_for(self.root, ["guest.ready"], {"guest": peer}, 0)
        (self.root / "guest.ready").touch()
        wait_for(self.root, ["guest.ready"], {"guest": peer}, 0)
        peer.poll.return_value = 1
        with self.assertRaisesRegex(RuntimeError, "guest exited"):
            wait_for(self.root, ["guest.done"], {"guest": peer}, 1)

    @unittest.skipUnless(shutil.which("ffmpeg") and shutil.which("ffprobe"), "needs FFmpeg")
    def test_ten_second_video(self):
        for role, color in (("host", "navy"), ("guest", "teal")):
            directory = self.root / role
            directory.mkdir()
            sample = directory / "0000.png"
            subprocess.run(["ffmpeg", "-loglevel", "error", "-f", "lavfi", "-i", f"color={color}:s=160x90",
                            "-frames:v", "1", str(sample)], check=True)
            source = self.root / (role + ".png")
            sample.rename(source)
            with ExitStack() as stack:
                capture = Capture(stack, self.root, role, 160, 90)
                for index in range(330):
                    shutil.copyfile(source, directory / f"{index:04}.png")
                    if index % 10 == 9:
                        capture.drain()
                capture.finish()
            self.assertEqual(list(directory.iterdir()), [directory / "last.png"])
        compose(self.root, self.root)
        for role in ("host", "guest", "solo"):
            (self.root / f"{role}.version").write_text("1.2.3")
        metrics = {"version": "1.2.3", "backend": "glcore", "solo_fps": 15, "paired_fps": 5,
                   "solo_png_bytes": 300, "paired_png_bytes": 6600}
        (self.root / "metrics.json").write_text(json.dumps(metrics))
        result = review(self.root, self.root / "trial.mp4")
        self.assertEqual(result["drop"], {"guest": 100, "host": 105, "lag_frames": 5})
        self.assertEqual(result["flip"], {"guest": 194, "host": 199, "lag_frames": 5})


@unittest.skipUnless(shutil.which("ffmpeg"), "needs FFmpeg")
class CaptureTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        self.root = Path(stack.enter_context(tempfile.TemporaryDirectory()))
        self.directory = self.root / "guest"
        self.directory.mkdir()
        self.capture = Capture(stack, self.root, "guest", 1280, 720)

    def test_missing_frame(self):
        (self.directory / "0001.png").touch()
        with self.assertRaisesRegex(ValueError, "Missing guest frame 0"):
            self.capture.finish()

    def test_wrong_dimensions(self):
        (self.directory / "0000.png").write_bytes(b"\x89PNG\r\n\x1a\n" + bytes(16))
        with self.assertRaisesRegex(ValueError, "Invalid guest frame 0"):
            self.capture.drain()

    def test_backlog(self):
        (self.directory / "0032.png").touch()
        with self.assertRaisesRegex(RuntimeError, "backlog"):
            self.capture.drain()

    def test_encoder_stopped(self):
        self.capture.encoder.kill()
        self.capture.encoder.wait(timeout=5)
        with self.assertRaisesRegex(RuntimeError, "encoder stopped"):
            self.capture.drain()

    def test_encoder_stalled(self):
        with patch("record.select.select", return_value=([], [], [])):
            with self.assertRaisesRegex(TimeoutError, "encoder stalled"):
                self.capture.write_frame(b"data")

    def test_diagnostics_exclude_intermediate(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        output = Path(temp.name)
        (self.root / "guest.step").write_text("capture")
        (self.root / "host.mkv").touch()
        (self.directory / "last.png").write_bytes(b"still")
        save_diagnostics(self.root, output)
        self.assertEqual({p.name for p in output.iterdir()}, {"guest.step", "guest.png"})
        self.assertEqual((output / "guest.png").read_bytes(), b"still")
