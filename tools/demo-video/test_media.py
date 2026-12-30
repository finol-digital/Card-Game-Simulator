"""Validate rejection boundaries independently of the Unity renderer."""

import json
import struct
import unittest
from unittest.mock import patch

from compose import LICENSES, TRACK, soundtrack, validate_streams, validate_track
from media_checks import check_motion
from package_demo import POSTER, THUMBNAIL, description


class MediaTests(unittest.TestCase):
    def setUp(self):
        self.info = json.loads(TRACK.with_name("music.json").read_text())
        self.video = {"codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080,
                      "profile": "High", "pix_fmt": "yuv420p",
                      "r_frame_rate": "30/1", "duration": "55"}
        self.audio = {"codec_type": "audio", "codec_name": "aac", "channels": 2, "duration": "55"}

    def test_credit_and_license(self):
        self.info.update(license="CC-BY-4.0", license_url=LICENSES["CC-BY-4.0"], attribution_required=True)
        validate_track(self.info, 90)
        text = description("1.2", self.info)
        for key in ("source", "author", "title", "license_url"):
            self.assertIn(self.info[key], text)
        self.assertIn("Edited", text)
        self.assertIn("Arcmage", text)
        self.assertIn("licenses/by-sa/4.0", text)
        self.assertIn("licenses/by-nd/4.0", text)

    def test_logo_thumbnail(self):
        header = THUMBNAIL.read_bytes()[:24]
        self.assertEqual(header[:8], b"\x89PNG\r\n\x1a\n")
        self.assertEqual(struct.unpack(">II", header[16:]), (1280, 720))
        docs = THUMBNAIL.parents[2] / "docs"
        # The recording job unpacks only tools/demo-video.
        if docs.is_dir():
            self.assertTrue((docs / POSTER[1:]).is_file())

    def test_short_or_unlicensed_track(self):
        with self.assertRaisesRegex(ValueError, "short"):
            validate_track(self.info, 45)
        self.info["license"] = "unknown"
        with self.assertRaisesRegex(ValueError, "license"):
            validate_track(self.info, 90)

    def test_invalid_formats_and_durations(self):
        validate_streams([self.video, self.audio], -14, -1)
        for key, value in (("channels", 1), ("duration", "54.96"), ("codec_name", "opus")):
            streams = [self.video, {**self.audio, key: value}]
            with self.assertRaises(ValueError):
                validate_streams(streams, -14, -2)
        for key, value in (("width", 1280), ("height", 720), ("codec_name", "hevc"),
                           ("duration", "nan"), ("profile", "Main"), ("duration", "81"), ("duration", "49"),
                           ("pix_fmt", "yuv444p"), ("r_frame_rate", "60/1")):
            streams = [{**self.video, key: value}, self.audio]
            with self.assertRaises(ValueError):
                validate_streams(streams, -14, -2)
        for loudness in (-15.01, -12.9):
            with self.assertRaisesRegex(ValueError, "loudness"):
                validate_streams([self.video, self.audio], loudness, -2)

    def test_clipped_encode_retries_once(self):
        first = dict.fromkeys(("input_i", "input_tp", "input_lra", "input_thresh", "target_offset"), "0")
        for peak in ("-2.88", "4.38"):
            with patch("compose.ffmpeg") as encode, patch("compose.measure",
                    side_effect=[first, {"input_tp": "4.38"}, {"input_tp": peak}]):
                if peak == "4.38":
                    with self.assertRaisesRegex(ValueError, "soundtrack"):
                        soundtrack(None, self.info)
                else:
                    soundtrack(None, self.info)
                self.assertEqual(encode.call_count, 2)
                self.assertIn("fast", encode.call_args[0])

    def test_clipped_aac_with_normal_integrated_volume(self):
        for peak in (4.38, -0.99, float("nan")):
            with self.assertRaisesRegex(ValueError, "true peak"):
                validate_streams([self.video, self.audio], -14.09, peak)

    def test_motion_windows_exclude_holds(self):
        windows = [(2, 4)]
        check_motion("freeze_start: 0.1 freeze_end: 2.4", windows, 5)
        check_motion("freeze_start: 4", windows, 5)
        with self.assertRaisesRegex(ValueError, "Frozen"):
            check_motion("freeze_start: 2.9", windows, 5)
        with self.assertRaisesRegex(ValueError, "Black"):
            check_motion("black_start:2 black_end:3", windows, 5)
