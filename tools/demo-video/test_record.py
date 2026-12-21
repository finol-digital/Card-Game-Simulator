"""Check player isolation without launching Unity."""

from contextlib import ExitStack
import os
import shutil
import subprocess
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

from record import Capture, alignment, compose, player_profile, save_diagnostics, wait_for


class ProfileTests(unittest.TestCase):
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
        self.assertTrue((self.root / "trial.mp4").is_file())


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
