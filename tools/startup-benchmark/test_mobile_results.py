# This Source Code Form is subject to the terms of the Mozilla Public
# License, v. 2.0. If a copy of the MPL was not distributed with this
# file, You can obtain one at http://mozilla.org/MPL/2.0/.
"""Exercise mobile benchmark parsing without a connected device."""

import queue
import time
import unittest
from types import SimpleNamespace

import android_benchmark as android
import ios_video_benchmark as ios


class MobileResultTests(unittest.TestCase):
    def test_android_uses_system_time_and_app_milestones(self):
        lines = queue.Queue()
        lines.put("Fully drawn example/.Main: +1s25ms")
        lines.put('[CgsBenchmark] {"outcome":"ok","launch":{"milestonesMs":{"mainMenuInteractive":900}},'
                  '"play":{"milestonesMs":{"firstCardAction":1200}}}')
        result, drawn = android.read_logcat(lines, android.fully_drawn_pattern("example"), time.monotonic() + 2)
        record = android.to_record("1", result, 400, drawn)
        self.assertTrue(record.ok)
        self.assertEqual(record.intervals_ms["launchToActionMs"], 1325)

    def test_android_preserves_failure_reason_without_system_timing(self):
        failed = {"outcome": "failed", "failedMilestone": "menu"}
        for result, reason in [(None, "noResult"), (failed, "menu"), ({"outcome": "ok"}, "noFullyDrawn")]:
            record = android.to_record("1", result, 400, None)
            self.assertFalse(record.ok)
            self.assertEqual(record.failure, reason)
            self.assertEqual(record.intervals_ms["launchToFirstFrameMs"], 400)

    def test_video_failure_precedence_and_json_disagreement(self):
        args = SimpleNamespace(reference=False, results_dir="results", fps=240)
        results = {"1": {"outcome": "ok"}}
        row = dict(run="1", tap="0", menu="10", start="20")
        for changes, reason in [({}, "missingFrames"), (dict(action="15"), "framesOutOfOrder"),
                                (dict(failed="yes"), "failedMarker")]:
            record = ios.video_record({**row, **changes}, results, args, 1)
            self.assertEqual(record.failure, reason)
            self.assertEqual(record.flags, ["videoJsonMismatch"])
        self.assertEqual(ios.video_record(dict(action="nan"), {}, args, 1).failure, "invalidFrames")

    def test_reference_needs_only_tap_and_menu(self):
        args = SimpleNamespace(reference=True, results_dir="results", fps=240)
        record = ios.video_record(dict(tap="0", menu="24"), {}, args, 2)
        self.assertTrue(record.ok)
        self.assertEqual(record.intervals_ms["launchToMenuMs"], 102)
        self.assertIsNone(record.intervals_ms["launchToActionMs"])
        self.assertEqual(record.flags, ["noJson"])
