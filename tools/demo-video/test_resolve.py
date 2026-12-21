"""Exercise source selection against actual Git objects, including annotated tags."""

import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import resolve


def release(tag, day=1, **flags):
    return dict({"tag_name": tag, "published_at": f"2026-01-{day:02}T00:00:00Z",
                 "draft": False, "prerelease": False}, **flags)


class SourceTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.addCleanup(os.chdir, os.getcwd())
        os.chdir(directory.name)
        git = resolve.git
        git("init", "-q")
        git("config", "user.name", "Fixture")
        git("config", "user.email", "fixture@example.invalid")
        git("config", "commit.gpgsign", "false")
        git("commit", "-qm", "old", "--allow-empty")
        git("tag", "v1.0")
        self.sha = self.commit("production")
        self.branch("main", self.sha)
        git("tag", "-a", "v1.1", "-m", "release")
        self.trial = self.commit("trial")
        self.branch("develop", self.trial)

    def commit(self, mode):
        for filename in resolve.COMMON | resolve.PRODUCTION:
            path = Path(filename)
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text("raise RuntimeError('candidate code must not run')")
        Path(resolve.MANIFEST).write_text(json.dumps({"schema": 1, "mode": mode}))
        resolve.git("add", ".")
        resolve.git("commit", "-qm", mode, "--allow-empty")
        return resolve.git("rev-parse", "HEAD")

    def branch(self, name, sha):
        resolve.git("update-ref", "refs/remotes/origin/" + name, sha)

    def reject(self, name, pages):
        with self.assertRaisesRegex(ValueError, "Unsupported"):
            resolve.resolve(name, pages)

    def test_default_and_old_release(self):
        pages = [[release("v1.0")]]
        self.assertEqual(resolve.resolve("", pages), ("main", self.sha, "production"))
        self.reject("v1.0", pages)

    def test_latest_compatible_by_publication_across_pages(self):
        resolve.git("tag", "v1.2", self.sha)
        pages = [[release("v1.2"), release("v1.0", 4)], [release("v1.1", 2)]]
        self.assertEqual(resolve.resolve("", pages), ("v1.1", self.sha, "production"))

    def test_only_explicit_develop_can_run_trial(self):
        self.branch("main", self.trial)
        self.assertEqual(resolve.resolve("develop", []), ("develop", self.trial, "trial"))
        self.reject("", [])
        self.reject("main", [])

    def test_untrusted_or_ambiguous(self):
        self.branch("v1.1", self.sha)
        for name in ["v1.1", self.sha, "refs/pull/1/head", "fork:main", "main~1",
                     "main\nsha=bad", "refs/heads/main", "--help"]:
            with self.subTest(name=name):
                self.reject(name, [[release("v1.1")]])

    def test_unpublished_or_unmerged(self):
        self.reject("v1.1", [])
        for flag in ["draft", "prerelease"]:
            self.reject("v1.1", [[release("v1.1", **{flag: True})]])
        resolve.git("tag", "v1.2", self.commit("production"))
        self.reject("v1.2", [[release("v1.2")]])

    def test_missing_or_symlinked_files(self):
        self.commit("production")
        path = Path("tools/demo-video/compose.py")
        path.unlink()
        for state in ["missing", "symlink"]:
            if state == "symlink":
                path.symlink_to("record.py")
            resolve.git("add", "-A")
            resolve.git("commit", "-qm", state)
            self.branch("main", resolve.git("rev-parse", "HEAD"))
            self.reject("main", [])

    def test_workflow_outputs_only_after_success(self):
        env = {"DEMO_REF": "develop", "GITHUB_OUTPUT": "outputs", "GITHUB_STEP_SUMMARY": "summary"}
        with patch.dict(os.environ, env), patch("sys.stdin", io.StringIO("[]")):
            resolve.main()
        self.assertEqual(Path("outputs").read_text(), f"sha={self.trial}\nmode=trial\n")
        self.assertIn(self.trial, Path("summary").read_text())
        env.update(DEMO_REF="v1.0", GITHUB_OUTPUT="rejected")
        with patch.dict(os.environ, env), patch("sys.stdin", io.StringIO("[]")):
            with self.assertRaisesRegex(SystemExit, "Unsupported"):
                resolve.main()
        self.assertFalse(Path("rejected").exists())

    def test_local_output_without_summary(self):
        with patch.dict(os.environ, DEMO_REF="develop", GITHUB_OUTPUT="outputs"), \
                patch("sys.stdin", io.StringIO("[]")):
            os.environ.pop("GITHUB_STEP_SUMMARY", None)
            resolve.main()
        self.assertEqual(Path("outputs").read_text(), f"sha={self.trial}\nmode=trial\n")

    def test_invalid_manifest(self):
        for value in ["{", '{"schema":2,"mode":"production"}', '{"schema":true,"mode":"trial"}']:
            Path(resolve.MANIFEST).write_text(value)
            resolve.git("commit", "-qam", "invalid manifest")
            self.branch("develop", resolve.git("rev-parse", "HEAD"))
            self.reject("develop", [])

    def test_branch_moves_after_snapshot(self):
        original = resolve.capability

        def move_branch(sha):
            self.branch("main", self.trial)
            return original(sha)

        with patch.object(resolve, "capability", move_branch):
            self.assertEqual(resolve.resolve("main", []), ("main", self.sha, "production"))
