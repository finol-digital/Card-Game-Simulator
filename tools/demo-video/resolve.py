"""Resolve a demo source from a full origin snapshot without checking it out."""

import json
import os
import re
import subprocess
import sys

MANIFEST = "tools/demo-video/manifest.json"
COMMON = {"Assets/Scripts/Cgs/Demo/CgsDemo.asmdef", "Assets/Scripts/Cgs/Demo/DemoBootstrap.cs",
          "Assets/Scripts/Cgs/Demo/DemoTrial.cs", "tools/demo-video/record.py"}
PRODUCTION = {"Assets/Scripts/Cgs/Demo/DemoDirector.cs", "tools/demo-video/storyboard.json",
              "tools/demo-video/compose.py", "tools/demo-video/music/music.json",
              "tools/demo-video/music/track.ogg"}
TAG = re.compile(r"v[0-9]+(?:\.[0-9]+){1,3}")
HELP = ("Select a compatible main, develop or published stable version tag. "
        "Only explicit develop supports the trial. Older versions lack recording tools.")


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def snapshot():
    refs = git("for-each-ref", "--format=%(refname) %(objectname)",
               "refs/remotes/origin", "refs/tags")
    return dict(line.split() for line in refs.splitlines())


def capability(sha):
    # Inspect regular files in the selected tree. Never follow links or import candidate code.
    entries = git("ls-tree", "-r", sha, "--", MANIFEST, *sorted(COMMON | PRODUCTION))
    files = {line.split("\t", 1)[1] for line in entries.splitlines()
             if line.startswith(("100644 blob ", "100755 blob "))}
    if MANIFEST not in files or not COMMON <= files:
        return None
    try:
        manifest = json.loads(git("cat-file", "blob", f"{sha}:{MANIFEST}"))
    except ValueError:
        return None
    if not isinstance(manifest, dict) or type(manifest.get("schema")) is not int:
        return None
    if manifest == {"schema": 1, "mode": "trial"}:
        return "trial"
    if manifest == {"schema": 1, "mode": "production"} and PRODUCTION <= files:
        return "production"
    return None


def resolve(request, pages):
    refs = snapshot()
    origin = "refs/remotes/origin/"
    main = refs[origin + "main"]
    releases = {r["tag_name"]: r["published_at"] for page in pages for r in page
                if not r["draft"] and not r["prerelease"] and r["published_at"]
                and TAG.fullmatch(r["tag_name"])}
    candidates = [request] if request else sorted(releases, key=releases.get, reverse=True) + ["main"]
    for name in candidates:
        branch = refs.get(origin + name)
        tag = refs.get("refs/tags/" + name)
        if branch and tag:
            continue
        if branch and name in ("main", "develop"):
            sha = branch
        elif tag and name in releases:
            sha = git("rev-parse", "--verify", tag + "^{commit}")
            check = subprocess.run(["git", "merge-base", "--is-ancestor", sha, main])
            if check.returncode == 1:
                continue
            check.check_returncode()
        else:
            continue
        mode = capability(sha)
        if mode == "production" or (mode == "trial" and request == "develop"):
            return name, sha, mode
    raise ValueError("Unsupported or unavailable demo source. " + HELP)


def main():
    try:
        name, sha, mode = resolve(os.environ.get("DEMO_REF", ""), json.load(sys.stdin))
    except (ValueError, KeyError, subprocess.CalledProcessError) as error:
        sys.exit(f"Demo validation failed: {error}")
    summary = f"Validated {mode} source {name} at {sha}. Review this commit and the workflow revision before approving the build."
    print(summary)
    if "GITHUB_OUTPUT" in os.environ:
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
            print(f"sha={sha}\nmode={mode}", file=output)
    if "GITHUB_STEP_SUMMARY" in os.environ:
        with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as report:
            print(summary, file=report)


if __name__ == "__main__":
    main()
