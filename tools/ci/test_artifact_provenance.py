import unittest
from artifact_provenance import verify


class ProvenanceTests(unittest.TestCase):
    def setUp(self):
        self.expected = dict(source_sha='head', run_id='42', repository='owner/repo',
                             artifact='cgs-iOS', target='iOS')
        self.manifest = dict(self.expected, version='1.2.3', attempt='1')

    def test_same_revision_and_run_can_be_reused_on_retry(self):
        verify(self.manifest, self.expected, '1.2.3')

    def test_rejects_wrong_revision_run_platform_or_artifact(self):
        for key in self.expected:
            with self.subTest(key=key), self.assertRaises(ValueError):
                verify(dict(self.manifest, **{key: 'different'}), self.expected)

    def test_missing_or_unexpected_version_fails(self):
        for version in ['', None, 123]:
            with self.subTest(version=version), self.assertRaises(ValueError):
                verify(dict(self.manifest, version=version), self.expected)
        with self.assertRaises(ValueError):
            verify(self.manifest, self.expected, '9.9.9')

    def test_missing_identity_fails(self):
        with self.assertRaises(ValueError):
            verify({}, self.expected)


if __name__ == '__main__':
    unittest.main()
