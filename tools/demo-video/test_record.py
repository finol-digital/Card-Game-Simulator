"""Check player isolation without launching Unity."""

import os
import shutil
import subprocess
from pathlib import Path
import tempfile
import unittest
from unittest.mock import Mock, patch

from record import alignment, compose, player_profile, wait_for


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
                        with player_profile("guest", output, ":11") as (guest, guest_args):
                            for key in ("HOME", "DISPLAY", "XDG_CONFIG_HOME", "XDG_DATA_HOME",
                                        "XDG_CACHE_HOME", "XDG_RUNTIME_DIR"):
                                self.assertNotEqual(host[key], guest[key])
                            self.assertNotIn("UNITY_PASSWORD", guest)
                            self.assertNotEqual(host_args[-1], guest_args[-1])
                            self.assertIn("-language=en", guest_args)
                            Path(guest_args[-1]).write_text("failure")
                            self.assertFalse((Path(guest["XDG_CONFIG_HOME"]) / "deck").exists())
                            raise RuntimeError("interrupted")
                    self.assertFalse(Path(guest["HOME"]).exists())
                    self.assertEqual(host_deck.read_text(), "host")
                self.assertFalse(Path(host["HOME"]).exists())
                self.assertEqual(Path(guest_args[-1]).read_text(), "failure")
                self.assertEqual(sentinel.read_text(), "personal")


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
            for index in range(1, 330):
                os.link(sample, directory / f"{index:04}.png")
        compose(self.root, self.root)
        self.assertTrue((self.root / "trial.mp4").is_file())
