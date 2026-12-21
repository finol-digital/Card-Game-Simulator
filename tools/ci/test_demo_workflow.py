"""Guard the review boundary for the manual demo build."""

from pathlib import Path
import os
import subprocess
import tempfile
import unittest

import yaml


class DemoWorkflowTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        path = Path(__file__).resolve().parents[2] / ".github/workflows/demo_video.yml"
        cls.source = path.read_text()
        cls.workflow = yaml.safe_load(cls.source)

    def test_build_requires_approval_and_validated_source(self):
        events = self.workflow.get("on", self.workflow.get(True))
        self.assertEqual(set(events), {"workflow_dispatch"})
        self.assertEqual(self.workflow["permissions"], {"contents": "read"})
        build = self.workflow["jobs"]["build"]
        self.assertEqual(build["environment"], "demo-build")
        self.assertEqual(build["needs"], "validate")
        checkout = build["steps"][0]["with"]
        self.assertEqual(checkout["ref"], "${{ needs.validate.outputs.sha }}")
        self.assertIs(checkout["persist-credentials"], False)
        self.assertIs(checkout["lfs"], True)

    def test_recorders_use_the_same_revision_without_build_credentials(self):
        trial = self.workflow["jobs"]["record"]
        self.assertEqual(set(trial["needs"]), {"validate", "build"})
        self.assertNotIn("environment", trial)
        self.assertEqual(trial["timeout-minutes"], 120)
        package = trial["steps"][-1]
        self.assertIn("success() && needs.validate.outputs.mode == 'production'", package["if"])
        self.assertEqual(package["with"]["retention-days"], 30)
        self.assertEqual(package["with"]["path"], "recording/package")
        self.assertNotIn("actions/checkout", str(trial))
        download, verify = trial["steps"][:2]
        self.assertEqual(download["with"]["name"], "demo-player")
        self.assertEqual(verify["env"]["SOURCE_DIGEST"], "${{ needs.build.outputs.source_digest }}")
        self.assertLess(verify["run"].index("sha256sum demo-source.tar"), verify["run"].index("tar -xf"))
        self.assertNotIn("secrets.", str(trial))

    def test_recording_inputs_are_pinned_before_the_build_without_shared_cache(self):
        build = self.workflow["jobs"]["build"]
        self.assertNotIn("actions/cache", self.source)
        self.assertEqual(build["outputs"]["source_digest"], "${{ steps.source.outputs.digest }}")
        source = build["steps"][1]
        self.assertEqual(source["id"], "source")
        self.assertEqual(source["env"]["APPROVED_SHA"], "${{ needs.validate.outputs.sha }}")
        self.assertLess(source["run"].index("git rev-parse HEAD"), source["run"].index("tar -cf"))
        for item in ("tools/demo-video", "Exo2-Bold.ttf", "Logo.png", "sha256sum"):
            self.assertIn(item, source["run"])
        upload = build["steps"][-1]["with"]
        self.assertEqual(upload["name"], "demo-player")
        for archive in ("demo-player.tar", "demo-source.tar"):
            self.assertIn(archive, upload["path"])

    def test_version_describes_the_approved_source(self):
        build = self.workflow["jobs"]["build"]
        step, = [s for s in build["steps"] if s.get("id") == "version"]
        builder, = [s for s in build["steps"] if s.get("id") == "player"]
        self.assertEqual(builder["with"]["versioning"], "Custom")
        self.assertEqual(builder["with"]["version"], "${{ steps.version.outputs.version }}")
        with tempfile.TemporaryDirectory() as root:
            output = Path(root) / "output"
            environment = {**os.environ, "GITHUB_OUTPUT": str(output)}

            def git(*args):
                subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.com",
                                "-c", "commit.gpgsign=false", "-c", "tag.gpgsign=false", *args],
                               cwd=root, check=True, capture_output=True)

            def version():
                output.write_text("")
                result = subprocess.run(["bash", "-e", "-c", step["run"]], cwd=root, env=environment,
                                        capture_output=True, text=True)
                return result.returncode, output.read_text().strip()

            git("init", "-q")
            git("commit", "-q", "--allow-empty", "-m", "first")
            self.assertEqual(version(), (1, ""))
            git("tag", "v1.174")
            self.assertEqual(version(), (0, "version=1.174.0"))
            git("commit", "-q", "--allow-empty", "-m", "second")
            self.assertEqual(version(), (0, "version=1.174.1"))
            git("checkout", "-q", "v1.174")
            self.assertEqual(version(), (0, "version=1.174.0"))

    def test_only_gameci_receives_unity_secrets(self):
        build = self.workflow["jobs"]["build"]
        step, = [s for s in build["steps"] if s.get("uses", "").startswith("game-ci/unity-builder@")]
        self.assertEqual(step["with"]["customParameters"], "-cgsDemo")
        for key in ("UNITY_EMAIL", "UNITY_PASSWORD", "UNITY_SERIAL"):
            secret = key + "_PERSONAL"
            self.assertEqual(step["env"][key], "${{ secrets." + secret + " }}")
            self.assertEqual(self.source.count(secret), 1)
        self.assertEqual(self.source.count("secrets."), 3)
