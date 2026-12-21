"""Validate rejection boundaries independently of the Unity renderer."""

import json
import unittest

from compose import LICENSES, TRACK, validate_streams, validate_track
from media_checks import check_motion
from package_demo import description


class MediaTests(unittest.TestCase):
    def setUp(self):
        self.info = json.loads(TRACK.with_name("music.json").read_text())
        self.video = {"codec_type": "video", "profile": "High", "pix_fmt": "yuv420p",
                      "r_frame_rate": "30/1", "duration": "55"}
        self.audio = {"codec_type": "audio", "codec_name": "aac", "channels": 2, "duration": "55"}

    def test_credit_and_license(self):
        self.info.update(license="CC-BY-4.0", license_url=LICENSES["CC-BY-4.0"], attribution_required=True)
        validate_track(self.info, 90)
        text = description("1.2", self.info)
        for key in ("source", "author", "title", "license_url"):
            self.assertIn(self.info[key], text)
        self.assertIn("Edited", text)

    def test_short_or_unlicensed_track(self):
        with self.assertRaisesRegex(ValueError, "short"):
            validate_track(self.info, 45)
        self.info["license"] = "unknown"
        with self.assertRaisesRegex(ValueError, "license"):
            validate_track(self.info, 90)

    def test_invalid_formats_and_durations(self):
        validate_streams([self.video, self.audio], -14)
        for key, value in (("channels", 1), ("duration", "54.96"), ("codec_name", "opus")):
            streams = [self.video, {**self.audio, key: value}]
            with self.assertRaises(ValueError):
                validate_streams(streams, -14)
        for key, value in (("profile", "Main"), ("duration", "81"), ("duration", "49"),
                           ("pix_fmt", "yuv444p"), ("r_frame_rate", "60/1")):
            streams = [{**self.video, key: value}, self.audio]
            with self.assertRaises(ValueError):
                validate_streams(streams, -14)
        for loudness in (-15.01, -12.9):
            with self.assertRaisesRegex(ValueError, "loudness"):
                validate_streams([self.video, self.audio], loudness)

    def test_motion_windows_exclude_holds(self):
        windows = [(2, 4)]
        check_motion("freeze_start: 0.1 freeze_end: 2.4", windows, 5)
        check_motion("freeze_start: 4", windows, 5)
        with self.assertRaisesRegex(ValueError, "Frozen"):
            check_motion("freeze_start: 2.9", windows, 5)
        with self.assertRaisesRegex(ValueError, "Black"):
            check_motion("black_start:2 black_end:3", windows, 5)
