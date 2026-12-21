"""Preview the real shared shot in two isolated macOS demo players."""

import argparse
import json
from contextlib import ExitStack
from pathlib import Path
import plistlib
import tempfile

from profiles import BUNDLED
from record import alignment, player_profile, running, save_diagnostics, wait_for


def preview(app, output, batch=False):
    contents = app.resolve() / "Contents"
    assemblies = contents / "Resources/Data/ScriptingAssemblies.json"
    if "CgsDemo.dll" not in json.loads(assemblies.read_text())["names"]:
        raise ValueError("Choose a CGS demo preview build. Release players cannot isolate profiles.")
    with (contents / "Info.plist").open("rb") as stream:
        executable = contents / "MacOS" / plistlib.load(stream)["CFBundleExecutable"]
    output.mkdir(parents=True, exist_ok=False)
    logs = output / "diagnostics"
    logs.mkdir()
    with tempfile.TemporaryDirectory(prefix="cgs-pair-") as directory:
        root = Path(directory)
        try:
            with ExitStack() as stack:
                players = {}
                profiles = {}
                for role in ("host", "guest"):
                    env, args = stack.enter_context(player_profile(role, output, ""))
                    if batch:
                        args.insert(0, "-batchmode")
                    env.update(CGS_DEMO_RUN=str(root), CGS_DEMO_SHOT="shared")
                    profiles[role] = Path(env["HOME"]) / "preview" / "games"
                    (root / role).mkdir()
                    players[role] = stack.enter_context(running(
                        [executable, *args], cwd=env["HOME"], env=env))
                wait_for(root, ["host.ready", "guest.ready", "card", "response"], players, 180)
                (root / "start").touch()
                wait_for(root, ["host.done", "guest.done"], players, 360)
                (root / "finish").touch()
                for role, player in players.items():
                    if player.wait(timeout=30):
                        raise RuntimeError(f"{role} failed at shutdown")
                    installed = {p.parent.name for p in profiles[role].glob("*/cgs.json") if p.is_file()}
                    if installed != BUNDLED:
                        raise ValueError(f"Unexpected games in {role} profile")
                print("Continuous host/guest trim", alignment(root, exchange=True))
        finally:
            save_diagnostics(root, logs)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("app", type=Path)
    parser.add_argument("output", type=Path, help="New directory for logs and markers")
    parser.add_argument("--batch", action="store_true", help="Exercise both players without visible windows")
    args = parser.parse_args()
    preview(args.app, args.output, args.batch)
