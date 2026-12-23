#!/usr/bin/env python3
"""Record/verify same-run build identity. This is metadata, not an attestation."""
import json
import os
from pathlib import Path
import subprocess

from steam_depot import stage_steam_input


def expected_identity(env):
    return {key: env[name] for key, name in {
        'source_sha': 'CGS_SOURCE_SHA', 'run_id': 'GITHUB_RUN_ID',
        'repository': 'GITHUB_REPOSITORY', 'artifact': 'CGS_ARTIFACT',
        'target': 'CGS_TARGET',
    }.items()}


def verify(manifest, expected, version=''):
    for key, value in expected.items():
        if not value or manifest.get(key) != value:
            raise ValueError(f'Artifact provenance mismatch: {key}')
    if not isinstance(manifest.get('version'), str) or not manifest['version'].strip():
        raise ValueError('Artifact provenance has no build version')
    if version and manifest['version'] != version:
        raise ValueError('Artifact provenance mismatch: version')


def main():
    env = os.environ
    expected = expected_identity(env)
    path = Path(env['CGS_PROVENANCE_FILE'])
    if env['CGS_PROVENANCE_MODE'] == 'write':
        sha = subprocess.check_output(['git', 'rev-parse', 'HEAD'], text=True).strip()
        if sha != expected['source_sha']:
            raise ValueError('Build checkout differs from the expected source revision')
        manifest = dict(expected, version=env['CGS_VERSION'], attempt=env['GITHUB_RUN_ATTEMPT'])
        verify(manifest, expected)
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(manifest, indent=2) + '\n')
    elif env['CGS_PROVENANCE_MODE'] == 'verify':
        if not env.get('CGS_VERSION', '').strip():
            raise ValueError('Expected producer build version is missing')
        verify(json.loads(path.read_text()), expected, env.get('CGS_VERSION', ''))
        # Steam downloads each platform into its own depot. Stage only after verifying that player.
        if env.get('GITHUB_JOB') == 'deployToSteam':
            stage_steam_input(Path('build') / expected['target'])
    else:
        raise ValueError('Expected provenance mode write or verify')
    print(f"Artifact identity verified: {expected['artifact']} at {expected['source_sha']}")


if __name__ == '__main__':
    main()
