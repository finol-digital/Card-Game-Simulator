"""Run the seven-shot edit in isolated players on an approved Linux runner."""

import argparse
from contextlib import ExitStack
import json
from pathlib import Path
import shutil
import subprocess
import tempfile

from compose import music, render
from media_checks import verify_cut
from package_demo import package
from profiles import check_installed
from record import (Capture, ReplicationDrift, TRIAL_VIDEO, compose, launch, paired,
                    save_diagnostics, verify_version, wait_for)
from storyboard import load


def solo(player, version, root, output, shot):
    with ExitStack() as stack:
        process, config = launch(stack, player, "solo", root, output, "glcore", shot)
        capture = Capture(stack, root, "solo", 1920, 1080, shot["frames"])
        wait_for(root, ["solo.done"], {"solo": process}, 720, [capture])
        (root / "finish").touch()
        if process.wait(timeout=30):
            raise RuntimeError("Solo player failed at shutdown")
        capture.finish()
        verify_version(root, "solo", version)
        check_installed(config, "solo")
        if int((root / "solo.done").read_text()) != shot["frames"]:
            raise ValueError("Unexpected solo frame count")
    (root / "solo.mkv").replace(output.parent / (shot["id"] + ".mkv"))


def capture_segment(player, version, workspace, diagnostics, shot, name):
    output = workspace / name
    output.mkdir()
    logs = output / "diagnostics"
    logs.mkdir()
    with tempfile.TemporaryDirectory(dir=output) as directory:
        root = Path(directory)
        try:
            if shutil.disk_usage(root).free < 2 * 1024**3:
                raise RuntimeError("Low disk space before capture")
            if shot:
                solo(player, version, root, output, shot)
            else:
                paired(player, version, root, output, "glcore", exchange=True)
                compose(root, output, exchange=True)
                (output / TRIAL_VIDEO).replace(workspace / "shared.mp4")
        finally:
            save_diagnostics(root, logs)
            shutil.copytree(logs, diagnostics / name)


def record(player, version, workspace, diagnostics, board):
    failures = {}
    for shot in [None, *board["captures"]]:
        name = shot["id"] if shot else "shared"
        print(f"Recording {name}", flush=True)
        try:
            try:
                capture_segment(player, version, workspace, diagnostics, shot, name)
            except ReplicationDrift:
                capture_segment(player, version, workspace, diagnostics, shot, name + "-retry")
        except (RuntimeError, OSError, ValueError, subprocess.SubprocessError) as error:
            failures[name] = str(error)
            print(f"CGS_DEMO_FAILED {name}: {error}", flush=True)
    if failures:
        (diagnostics / "failure.json").write_text(json.dumps(failures, indent=2))
        raise RuntimeError("Failed shots: " + ", ".join(failures))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("player", type=Path)
    parser.add_argument("version")
    parser.add_argument("output", type=Path)
    parser.add_argument("sha")
    args = parser.parse_args()
    output = args.output.resolve()
    diagnostics = output / "diagnostics"
    diagnostics.mkdir(parents=True)
    try:
        board = load()
        music()
        with tempfile.TemporaryDirectory(dir=output) as directory:
            workspace = Path(directory)
            record(args.player.resolve(), args.version, workspace, diagnostics, board)
            render(board, workspace, output, args.version)
            verify_cut(output, board)
            package(output, board, args.version, args.sha)
            bundle = output / "package"
            bundle.mkdir()
            for path in output.iterdir():
                if path.is_file():
                    path.replace(bundle / path.name)
    except Exception as error:
        failure = diagnostics / "failure.json"
        if not failure.exists():
            failure.write_text(json.dumps({"error": str(error)}))
        raise


if __name__ == "__main__":
    main()
