#!/usr/bin/env python3
"""Copy the Unity UWP player files that a generated WSAPlayer solution references.

The generated Visual Studio solution already contains IL2CPP. It only reads these
MetroSupport folders through $(UnityWSAPlayerDir), so packaging does not need a full
Unity installation when they are provided.
"""
import argparse
from pathlib import Path
import shutil


def support_folders(platform, configuration):
    return [
        Path('Players', 'UAP', 'il2cpp', platform, configuration),
        Path('External', 'AgilitySdk', platform),
        Path('External', 'DirectML', platform),
    ]


def export(metro_support, output, platform, configuration):
    metro_support, output = Path(metro_support), Path(output)
    for folder in support_folders(platform, configuration):
        source = metro_support / folder
        if not source.is_dir():
            raise FileNotFoundError(f'Missing Unity UWP support folder: {source}')
        shutil.copytree(source, output / folder, dirs_exist_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--metro-support', required=True, help='Unity PlaybackEngines/MetroSupport folder')
    parser.add_argument('--output', required=True)
    parser.add_argument('--platform', default='x64')
    parser.add_argument('--configuration', default='Master')
    args = parser.parse_args()
    export(args.metro_support, args.output, args.platform, args.configuration)
    print(f'Exported Unity UWP player support to {args.output}')


if __name__ == '__main__':
    main()
