import json
import os
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from steam_depot import stage_steam_input


class SteamDepotTests(unittest.TestCase):
    def test_common_install_path_for_every_steam_player(self):
        with tempfile.TemporaryDirectory() as root:
            for target in ('StandaloneLinux64', 'StandaloneWindows', 'StandaloneWindows64', 'StandaloneOSX'):
                with self.subTest(target=target):
                    depot = Path(root) / target
                    data = ('Card Game Simulator.app/Contents/Resources/Data' if target == 'StandaloneOSX'
                            else target + '_Data')
                    source = depot / data / 'StreamingAssets/SteamInput'
                    source.mkdir(parents=True)
                    (source / 'actions.vdf').write_text('manifest')
                    with self.assertRaisesRegex(ValueError, 'deck.vdf'):
                        stage_steam_input(depot)
                    self.assertFalse((depot / 'SteamInput').exists())

                    (source / 'deck.vdf').write_text('layout')
                    (source / 'deck.vdf.meta').touch()
                    stage_steam_input(depot)
                    staged = depot / 'SteamInput'
                    self.assertEqual({f.name for f in staged.iterdir()}, {'actions.vdf', 'deck.vdf'})
                    for file in staged.iterdir():
                        self.assertEqual(file.read_bytes(), (source / file.name).read_bytes())

    def test_only_verified_steam_downloads_stage_the_layout(self):
        with tempfile.TemporaryDirectory() as root:
            depot = Path(root) / 'build/StandaloneLinux64'
            source = depot / 'StandaloneLinux64_Data/StreamingAssets/SteamInput'
            source.mkdir(parents=True)
            for name in ('actions.vdf', 'deck.vdf'):
                (source / name).write_text(name)
            manifest = Path(root) / 'manifest.json'
            manifest.write_text(json.dumps(dict(source_sha='head', run_id='42', repository='owner/repo',
                                                artifact='cgs-StandaloneLinux64', target=depot.name, version='1')))
            env = dict(os.environ, CGS_PROVENANCE_FILE=str(manifest), CGS_PROVENANCE_MODE='verify',
                       CGS_ARTIFACT='cgs-StandaloneLinux64', CGS_TARGET=depot.name, CGS_VERSION='1',
                       CGS_SOURCE_SHA='head', GITHUB_RUN_ID='42', GITHUB_REPOSITORY='owner/repo')
            script = Path(__file__).resolve().with_name('artifact_provenance.py')
            for job, version, success in [('other', '1', True), ('deployToSteam', '2', False),
                                          ('deployToSteam', '1', True)]:
                result = subprocess.run([sys.executable, script], cwd=root, capture_output=True,
                                        env=dict(env, GITHUB_JOB=job, CGS_VERSION=version))
                self.assertEqual(result.returncode == 0, success, result.stderr)
                self.assertEqual((depot / 'SteamInput/actions.vdf').exists(), success and job == 'deployToSteam')
