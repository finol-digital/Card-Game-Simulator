"""Exercise the comparisons a maintainer runs on downloaded artifacts."""

import json
from pathlib import Path
import tempfile
import unittest

from review_demo import review_sources
from storyboard import SEGMENTS


class DownloadTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.sha = "1" * 40
        self.package = self.root / "cgs-demo-v1.2.3"
        self.package.mkdir()
        (self.package / "provenance.json").write_text(json.dumps({"sha": self.sha, "version": "1.2.3"}))
        (self.package / "youtube-description.txt").write_text("Recorded with CGS v1.2.3.\n")
        self.logs = self.root / "demo-diagnostics"
        for segment in SEGMENTS:
            (self.logs / segment).mkdir(parents=True)
            (self.logs / segment / "solo.version").write_text("1.2.3")
        self.shared = self.logs / "shared"
        self.shared.mkdir()
        (self.shared / "response").write_text("ace")
        for role, drop, flip, reply in (("host", 100, 191, 288), ("guest", 101, 190, 291)):
            (self.shared / f"{role}.version").write_text("1.2.3")
            (self.shared / f"{role}.drop").write_text(f"4\ntwo\n{drop}")
            (self.shared / f"{role}.flip").write_text(str(flip))
            (self.shared / f"{role}.response").write_text(f"5\nace\n{reply}")

    def test_approved_revision_and_aligned_events(self):
        _, report = review_sources(self.root, self.sha)
        self.assertEqual(report["replication_delay_frames"], {"drop": 0, "flip": 2, "response": 2})
        self.shared.rename(self.logs / "shared-retry")
        self.shared.mkdir()
        self.assertEqual(review_sources(self.root, self.sha)[1], report)

    def test_wrong_source_or_mixed_downloads(self):
        for sha in ("2" * 40, "develop", self.sha[:8]):
            with self.assertRaisesRegex(ValueError, "SHA"):
                review_sources(self.root, sha)
        (self.root / "cgs-demo-v1.2.4").mkdir()
        with self.assertRaisesRegex(ValueError, "fresh directory"):
            review_sources(self.root, self.sha)

    def test_wrong_role_version(self):
        for marker in ("games/solo.version", "shared/guest.version", "shared/host.version"):
            with self.subTest(marker=marker):
                (self.logs / marker).write_text("1.2.4")
                with self.assertRaisesRegex(ValueError, "version"):
                    review_sources(self.root, self.sha)
                (self.logs / marker).write_text("1.2.3")

    def test_wrong_publication_version(self):
        (self.package / "youtube-description.txt").write_text("Recorded with CGS v1.2.4.")
        with self.assertRaisesRegex(ValueError, "description"):
            review_sources(self.root, self.sha)
        self.package.rename(self.root / "cgs-demo-v1.2.4")
        with self.assertRaisesRegex(ValueError, "Artifact name"):
            review_sources(self.root, self.sha)
