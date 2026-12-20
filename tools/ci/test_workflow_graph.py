"""Dependency contracts; run using the PyYAML environment documented in the guide."""
from pathlib import Path
import unittest
import os
import re
import subprocess
import tempfile
import yaml

ROOT = Path(__file__).resolve().parents[2]


class WorkflowTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.main = yaml.safe_load((ROOT / '.github/workflows/main.yml').read_text())
        cls.jobs = cls.main['jobs']
        cls.linux = yaml.safe_load((ROOT / '.github/workflows/unity-linux-build.yml').read_text())

    def ancestors(self, name):
        needs = self.jobs[name].get('needs', [])
        if isinstance(needs, str):
            needs = [needs]
        return set(needs).union(*(self.ancestors(n) for n in needs))

    def test_preview_routing_has_job_scoped_pull_request_access(self):
        self.assertNotIn('pull-requests', self.main['permissions'])
        for name, job in self.jobs.items():
            if not any('preview-routing.cjs' in step.get('with', {}).get('script', '')
                       for step in job.get('steps', [])):
                continue
            with self.subTest(name=name):
                self.assertIn(job['permissions']['pull-requests'], ('read', 'write'))
                self.assertEqual(job['permissions']['contents'], 'read')

    def test_all_builds_and_deployments_require_successful_validation(self):
        for name, job in self.jobs.items():
            if name.startswith('deploy') or name == 'publishReleaseArchives':
                with self.subTest(name=name):
                    self.assertLessEqual({'tests', 'lint'}, self.ancestors(name))
                    # No always()/failure() override of the implicit success gate.
                    self.assertNotIn('always()', job.get('if', ''))
                    self.assertNotIn('failure()', job.get('if', ''))

    def test_no_unrelated_platform_barriers(self):
        for name in ['buildWithWindows', 'buildWSAPlayer', 'buildAmazon']:
            self.assertEqual(self.jobs[name]['needs'], 'prepare')
        self.assertIn('buildAmazon', self.jobs['deployToAmazon']['needs'])
        for name, required in [('deployToAppleTest', 'buildIOS'), ('deployToFirebaseTest', 'buildWebGL')]:
            self.assertIn(required, self.ancestors(name))
            self.assertNotIn('buildAndroid', self.ancestors(name))
        self.assertLessEqual({'buildLinux', 'buildWithMac', 'buildWithWindows'}, self.ancestors('deployToSteam'))

    def test_linux_target_coverage_and_versioning(self):
        targets = {j['with']['target-platform'] for j in self.jobs.values() if j.get('uses', '').endswith('unity-linux-build.yml')}
        self.assertEqual(targets, {'Android', 'iOS', 'StandaloneLinux64', 'WebGL'})
        steps = self.linux['jobs']['build']['steps']
        self.assertTrue(any(s.get('name') == 'Startup Regression Check' for s in steps))
        checkout = next(s for s in steps if s.get('uses', '').startswith('actions/checkout'))
        self.assertEqual(checkout['with']['fetch-depth'], 0)
        self.assertIn('pull_request.head.sha', checkout['with']['ref'])

    def test_triggers_cover_helper_and_pr_updates(self):
        # PyYAML's YAML 1.1 parser interprets the unquoted 'on' key as True.
        events = self.main.get('on', self.main.get(True))
        self.assertEqual(set(events['pull_request']['types']), {'opened', 'synchronize', 'reopened'})
        self.assertEqual(events['push']['paths'], events['pull_request']['paths'])
        self.assertIn('.github/workflows/unity-linux-build.yml', events['push']['paths'])
        self.assertIn('tools/ci/**', events['push']['paths'])
        self.assertIn('github.event_name', self.main['concurrency']['group'])

    def test_builds_overlap_validation_but_never_publish(self):
        for name, job in self.jobs.items():
            if name.startswith('build'):
                expected = ['prepare', 'tests', 'lint', 'buildMacUnsigned'] if name == 'buildWithMac' else 'prepare'
                self.assertEqual(job['needs'], expected)
                self.assertIn("needs.prepare.outputs.run == 'true'", job['if'])
                for step in job.get('steps', []):
                    self.assertNotIn('upload-release-action', step.get('uses', ''))
                    self.assertNotIn('fastlane-action', step.get('uses', ''))
        for step in self.linux['jobs']['build']['steps']:
            self.assertNotIn('upload-release-action', step.get('uses', ''))

    def test_downloaded_builds_require_identity_verification(self):
        for name, job in self.jobs.items():
            if not name.startswith('deploy'):
                continue
            steps = job.get('steps', [])
            for index, step in enumerate(steps):
                if step.get('uses', '').startswith('actions/download-artifact'):
                    following = steps[index + 1]
                    self.assertEqual(following.get('uses'), './.github/actions/artifact-provenance')
                    self.assertEqual(following['with']['mode'], 'verify')
                    self.assertEqual(following['with']['artifact'], step['with']['name'])
                    self.assertIn('.outputs.buildVersion', following['with']['version'])

    def test_testflight_checks_head_after_build_before_upload(self):
        steps = self.jobs['deployToAppleTest']['steps']
        names = [s.get('name') for s in steps]
        build = names.index('Build and sign TestFlight package')
        verify = names.index('Verify preview is still current')
        upload = names.index('Upload TestFlight package')
        self.assertLess(build, verify)
        self.assertEqual(verify + 1, upload)
        self.assertIn('fastlane ios build', steps[build]['run'])
        self.assertIn('fastlane ios upload_beta', steps[upload]['run'])
        self.assertEqual(steps[verify]['if'], "needs.tests.outputs.isPr == 'true'")

    def test_mac_preview_only_uploads_current_signed_build(self):
        preview = self.jobs['deployToMacTestFlight']
        self.assertEqual(preview['if'], "github.event_name == 'pull_request' && needs.tests.outputs.isPr == 'true'")
        self.assertIn('buildWithMac', preview['needs'])
        verify, upload = preview['steps'][-2:]
        self.assertIn('await verifyCurrentPreview', verify['with']['script'])
        self.assertIn('fastlane mac upload_beta', upload['run'])
        steps = self.jobs['buildWithMac']['steps']
        sign = next(step for step in steps if 'MATCH_PASSWORD' in step.get('env', {}))
        guard = steps[steps.index(sign) - 1]
        self.assertEqual(guard['if'], "github.event_name == 'pull_request'")
        self.assertIn('await verifyCurrentPreview', guard['with']['script'])
        self.assertIn('mac prepare_signing', sign['run'])
        self.assertEqual(sign['working-directory'], 'signing')
        self.assertRegex(steps[0]['with']['ref'], r'^[a-f0-9]{40}$')
        self.assertEqual(steps[0]['with']['ref'], preview['steps'][0]['with']['ref'])
        download = next(step for step in steps if 'artifact-ids' in step.get('with', {}))
        self.assertLess(steps.index(sign), steps.index(download))
        self.assertNotIn('MATCH_PASSWORD', str(self.jobs['buildMacUnsigned']))
        self.assertNotIn('APPSTORE_P8', str(self.jobs['buildMacUnsigned']))
        self.assertNotIn('APPLE_INSTALLER_CERTIFICATE', sign['env'])

    def test_pr_version_is_calculated_once(self):
        prep = self.jobs['prepare']
        checkout = next(s for s in prep['steps'] if s.get('uses', '').startswith('actions/checkout'))
        self.assertEqual(checkout['with']['fetch-depth'], 0)
        self.assertIn('pull_request.head.sha', checkout['with']['ref'])
        versions = [s for job in self.jobs.values() for s in job.get('steps', [])
                    if s.get('name') == 'Version the PR Head']
        self.assertEqual(len(versions), 1)
        for name in ['buildAndroid', 'buildIOS', 'buildLinux', 'buildWebGL']:
            self.assertEqual(self.jobs[name]['with']['pr-version'], '${{ needs.prepare.outputs.prVersion }}')

    def test_prepared_version_matches_git_history(self):
        script = next(s['run'] for s in self.jobs['prepare']['steps'] if s.get('id') == 'prVersion')
        for tag, expected in [(None, '0.0.2'), ('v1.172', '1.172.1'), ('v1.2.3', '1.2.3')]:
            with self.subTest(tag=tag), tempfile.TemporaryDirectory() as directory:
                def git(*args):
                    return subprocess.run(['git', *args], cwd=directory, check=True,
                                          capture_output=True, text=True)
                git('init', '-q')
                git('config', 'user.name', 'CI fixture')
                git('config', 'user.email', 'ci@example.invalid')
                git('config', 'commit.gpgsign', 'false')
                git('commit', '--allow-empty', '-qm', 'first')
                if tag:
                    git('tag', tag)
                git('commit', '--allow-empty', '-qm', 'second')
                # GITHUB_OUTPUT must not dirty the checked-out working tree.
                output = Path(directory) / '.git' / 'outputs'
                subprocess.run(['bash', '-e', '-o', 'pipefail', '-c', script],
                               cwd=directory, env=dict(os.environ, GITHUB_OUTPUT=str(output)),
                               check=True, capture_output=True, text=True)
                self.assertEqual(output.read_text().strip(), 'version=' + expected)

    def test_amazon_reuses_android_library_without_saving(self):
        android = next(s for s in self.linux['jobs']['build']['steps'] if s.get('name') == 'Cache Library')
        amazon = next(s for s in self.jobs['buildAmazon']['steps'] if s.get('name') == 'Cache Library')
        self.assertTrue(amazon['uses'].startswith('actions/cache/restore@'))
        expected = android['with']['key'].replace('${{ inputs.target-platform }}', 'Android')
        self.assertEqual(amazon['with']['key'], expected)

    def test_microsoft_store_packages_without_installing_unity(self):
        build = self.jobs['buildWSAPlayer']['steps']
        export = next(s for s in build if s.get('name') == 'Export Unity UWP player support')
        self.assertIn('export_uwp_player_support.py', export['run'])
        self.assertEqual(export['if'], self.jobs['deployToMicrosoftStore']['if'].replace('needs.tests', 'needs.prepare'))
        deploy = self.jobs['deployToMicrosoftStore']['steps']
        self.assertFalse(any('setup-unity' in s.get('uses', '') for s in deploy))
        downloads = [s['with']['name'] for s in deploy if s.get('uses', '').startswith('actions/download-artifact')]
        self.assertIn('cgs-WSAPlayer-MetroSupport', downloads)
        prepare = next(s for s in deploy if s.get('name', '').startswith('Prepare project by fixing UnityWSAPlayerDir'))
        download = next(s for s in deploy if s.get('name') == 'Download Unity UWP player support')
        self.assertEqual(prepare['env']['UnityWsaPlayerDir'].rstrip('\\').replace('\\', '/'), download['with']['path'])

    def test_external_actions_are_pinned_to_full_shas(self):
        # The repository enforces "Require actions to be pinned to a full-length commit SHA".
        pinned = re.compile(r'^[^@\s]+@[0-9a-f]{40}$')
        for path in sorted((ROOT / '.github').rglob('*.y*ml')):
            for number, line in enumerate(path.read_text().splitlines(), 1):
                match = re.match(r'\s*(?:-\s*)?uses:\s*["\']?([^"\'\s#]+)', line)
                if match and not match.group(1).startswith('./') and not match.group(1).startswith('docker://'):
                    with self.subTest(file=str(path.relative_to(ROOT)), line=number):
                        self.assertRegex(match.group(1), pinned)

    def test_library_fallbacks_are_compatible(self):
        jobs = list(self.jobs.values()) + list(self.linux['jobs'].values())
        for job in jobs:
            for step in job.get('steps', []):
                if step.get('name') == 'Cache Library':
                    for prefix in step['with']['restore-keys'].splitlines():
                        self.assertIn('env.UNITY_VERSION', prefix)
                        self.assertIn('runner.os', prefix)
                        self.assertIn("hashFiles('Packages/**', 'ProjectSettings/**')", prefix)


if __name__ == '__main__':
    unittest.main()
