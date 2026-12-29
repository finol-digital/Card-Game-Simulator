"""Compare a downloaded production demo and diagnostics with the approved source."""

import argparse
import json
from pathlib import Path
import re
import subprocess

from compose import MOVIE, TARGET, measure, probe, validate_streams
from record import alignment, verify_version, verify_video
from review_trial import event_frame
from storyboard import SEGMENTS


def review_sources(download, approved_sha):
    # The workflow commit and the recorded source may differ. Use the SHA from
    # validation, never the current branch tip or the workflow run's head SHA.
    if not re.fullmatch("[0-9a-f]{40}", approved_sha):
        raise ValueError("Expected the full source SHA from the validation summary")
    packages = list(download.glob("cgs-demo-v*"))
    if len(packages) != 1 or not packages[0].is_dir():
        raise ValueError("Download one recording and its diagnostics into a fresh directory")
    package = packages[0]
    info = json.loads((package / "provenance.json").read_text())
    if info["sha"] != approved_sha:
        raise ValueError("Recording does not match the approved source SHA")
    version = info["version"]
    if not re.fullmatch(r"\d+(?:\.\d+){1,3}", version, re.ASCII) or package.name != f"cgs-demo-v{version}":
        raise ValueError("Artifact name does not match the recorded version")
    if f"Recorded with CGS v{version}." not in (package / "youtube-description.txt").read_text().splitlines():
        raise ValueError("YouTube description does not match the recorded version")

    diagnostics = download / "demo-diagnostics"
    if (diagnostics / "failure.json").exists():
        raise ValueError("Recording diagnostics contain a failure")
    for segment in SEGMENTS:
        verify_version(diagnostics / segment, "solo", version)
    shared = diagnostics / "shared-retry"
    if not shared.exists():
        shared = diagnostics / "shared"
    for role in ("host", "guest"):
        verify_version(shared, role, version)
    host, guest = alignment(shared, exchange=True)
    delays = {}
    for event in ("drop", "flip", "response"):
        delta = event_frame(shared, "host", event, host) - event_frame(shared, "guest", event, guest)
        delays[event] = -delta if event == "response" else delta
    return package, {"sha": approved_sha, "version": version, "replication_delay_frames": delays}


def review(download, approved_sha):
    package, report = review_sources(download.resolve(), approved_sha)
    video = package / MOVIE
    verify_video(video, 1650)
    levels = measure(package, video, TARGET)
    loudness, peak = float(levels["input_i"]), float(levels["input_tp"])
    validate_streams(probe(video)["streams"], loudness, peak)
    return {**report, "lufs": loudness, "true_peak_dbtp": peak}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("download", type=Path, help="Directory containing both extracted artifacts")
    parser.add_argument("approved_sha", help="Full source commit shown by the validate job")
    args = parser.parse_args()
    try:
        print(json.dumps(review(args.download, args.approved_sha), indent=2))
    except (ValueError, KeyError, OSError, RuntimeError, subprocess.SubprocessError) as error:
        parser.exit(1, f"Demo review failed: {error}\n")
