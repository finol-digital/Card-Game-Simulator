import unittest
from workflow_timing import summarize, library_cache_outcome


class TimingTests(unittest.TestCase):
    def setUp(self):
        self.run = dict(id=1, created_at='2026-12-04T00:00:00Z', head_sha='abc',
                        event='pull_request', status='completed', conclusion='success')
        self.job = dict(id=2, name='Build', created_at='2026-12-04T00:10:00Z',
                        started_at='2026-12-04T00:15:00Z', completed_at='2026-12-04T01:05:00Z',
                        conclusion='success', steps=[])

    def test_cache_outcomes_require_explicit_library_messages(self):
        self.assertEqual(library_cache_outcome('Cache restored from key: Library-Android-123'), 'restored')
        self.assertEqual(library_cache_outcome('Cache not found for input keys: Library-Android-123'), 'miss')
        self.assertTrue(library_cache_outcome('Cache restored from key: Linux-lfs-123').startswith('unknown'))
        self.assertTrue(library_cache_outcome('Cache Library succeeded').startswith('unknown'))

    def test_queue_and_dependency_wait_are_distinct(self):
        report = summarize(self.run, [self.job])
        self.assertEqual(report['elapsed_seconds'], 3900)
        self.assertFalse(report['within_hour'])
        self.assertEqual(report['jobs'][0]['queue_seconds'], 300)
        self.assertEqual(report['jobs'][0]['start_offset_seconds'], 900)

    def test_event_time_includes_dispatch_delay(self):
        report = summarize(self.run, [self.job], '2026-12-03T23:59:00Z')
        self.assertEqual(report['elapsed_seconds'], 3960)
        self.assertEqual(report['start_basis'], 'event')

    def test_retry_keeps_original_clock(self):
        self.run['run_attempt'] = 2
        report = summarize(self.run, [self.job])
        self.assertEqual(report['attempt'], 2)
        self.assertEqual(report['elapsed_seconds'], 3900)

    def test_cancel_is_not_success(self):
        self.run['conclusion'] = 'cancelled'
        self.job['conclusion'] = 'cancelled'
        self.assertFalse(summarize(self.run, [self.job])['successful'])

    def test_incomplete_and_missing_queue_are_unknown(self):
        self.run['status'] = 'in_progress'
        self.job['completed_at'] = None
        self.job.pop('created_at')
        report = summarize(self.run, [self.job])
        self.assertIsNone(report['elapsed_seconds'])
        self.assertIsNone(report['jobs'][0]['queue_seconds'])

    def test_skipped_job_does_not_extend_finish(self):
        skipped = dict(self.job, id=3, conclusion='skipped', completed_at='2026-12-04T03:00:00Z')
        self.assertEqual(summarize(self.run, [self.job, skipped])['elapsed_seconds'], 3900)


if __name__ == '__main__':
    unittest.main()
