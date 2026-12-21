"""Guard the review boundary for the manual demo build."""

from pathlib import Path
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
        checkout = trial["steps"][0]["with"]
        self.assertEqual(checkout["ref"], "${{ needs.validate.outputs.sha }}")
        self.assertIs(checkout["lfs"], True)
        self.assertIs(checkout["persist-credentials"], False)
        self.assertNotIn("secrets.", str(trial))

    def test_only_gameci_receives_unity_secrets(self):
        build = self.workflow["jobs"]["build"]
        step, = [s for s in build["steps"] if s.get("uses", "").startswith("game-ci/unity-builder@")]
        self.assertEqual(step["with"]["customParameters"], "-cgsDemo")
        for key in ("UNITY_EMAIL", "UNITY_PASSWORD", "UNITY_SERIAL"):
            secret = key + "_PERSONAL"
            self.assertEqual(step["env"][key], "${{ secrets." + secret + " }}")
            self.assertEqual(self.source.count(secret), 1)
        self.assertEqual(self.source.count("secrets."), 3)
