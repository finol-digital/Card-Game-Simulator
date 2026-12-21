"""Review downloaded trial diagnostics and estimate the planned 55-second capture."""

import argparse
import json
import math
from pathlib import Path

from record import alignment, verify_version, verify_video

# The four-second hook and eleven-second shared shot use two streams.
# Allow one extra second of handles per shot, including the five solo shots.
SOLO_FRAMES = (40 + 5) * 30
PAIRED_FRAMES = (15 + 2) * 30


def project(metrics):
    for key in ("solo_fps", "paired_fps", "solo_png_bytes", "paired_png_bytes"):
        value = metrics[key]
        if not math.isfinite(value) or value <= 0:
            raise ValueError(f"Invalid measurement: {key}")
    seconds = SOLO_FRAMES / metrics["solo_fps"] + PAIRED_FRAMES / metrics["paired_fps"]
    storage = SOLO_FRAMES * metrics["solo_png_bytes"] / 30 + PAIRED_FRAMES * metrics["paired_png_bytes"] / 330
    return {
        "capture_seconds": math.ceil(seconds),
        "within_45_minute_capture_target": seconds <= 45 * 60,
        "estimated_png_bytes": math.ceil(storage),
    }


def event_frame(root, role, event, trim):
    return int((root / f"{role}.{event}").read_text().splitlines()[-1]) - trim


def review(root, video):
    metrics = json.loads((root / "metrics.json").read_text())
    for role in ("solo", "host", "guest"):
        verify_version(root, role, metrics["version"])
    host, guest = alignment(root)
    report = {"version": metrics["version"], "backend": metrics["backend"], **project(metrics)}
    for event in ("drop", "flip"):
        first = event_frame(root, "guest", event, guest)
        second = event_frame(root, "host", event, host)
        report[event] = {"guest": first, "host": second, "lag_frames": second - first}
    verify_video(video)
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("diagnostics", type=Path)
    parser.add_argument("video", type=Path)
    args = parser.parse_args()
    print(json.dumps(review(args.diagnostics, args.video), indent=2))
