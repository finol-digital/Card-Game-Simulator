"""Fail when Rider would show warnings or errors in first-party C#.

Runs the InspectCode version pinned in .config/dotnet-tools.json, which needs the .NET 10 SDK
and the solution that Unity generates. Severities come from .editorconfig.
"""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from urllib.parse import unquote

ROOT = Path(__file__).resolve().parents[2]
SOLUTIONS = ('Card-Game-Simulator.slnx', 'Card-Game-Simulator.sln')
INCLUDE = 'Assets/Scripts/**;Assets/Tests/**'
# SonarQube reports its own rules; they only appear here when its analyzer is installed locally.
SONAR_RULE = re.compile(r'S\d+$')


def find_solution(root):
    for name in SOLUTIONS:
        if (root / name).is_file():
            return root / name
    raise SystemExit('No solution found. Generate it from Unity with Assets > Open C# Project.')


def inspect(solution, caches_home, report):
    subprocess.run(['dotnet', 'tool', 'restore'], cwd=ROOT, check=True)
    subprocess.run(
        ['dotnet', 'jb', 'inspectcode', str(solution), '--no-build', f'--caches-home={caches_home}',
         # A local `dotnet build` leaves NuGet files behind that make InspectCode apply the wrong naming rules.
         f'--properties:ProjectAssetsFile={report.with_name("ignored.assets.json")}',
         f'--include={INCLUDE}', '--severity=SUGGESTION', '--format=Sarif', f'--output={report}'],
        cwd=ROOT, check=True)


def problems(sarif):
    results = [result for run in sarif['runs'] for result in run.get('results', [])]
    # First-party code always has some suggestions, so none at all means that it wasn't analyzed.
    if not results:
        raise SystemExit('InspectCode reported nothing, not even suggestions. Did the solution load?')
    found = set()
    for result in results:
        rule = result['ruleId']
        if result.get('level', 'warning') not in ('warning', 'error') or SONAR_RULE.match(rule):
            continue
        location = result['locations'][0]['physicalLocation']
        found.add((unquote(location['artifactLocation']['uri']),
                   location.get('region', {}).get('startLine', 1), rule, result['message']['text']))
    return sorted(found)


def describe(problem, annotate):
    path, line, rule, message = problem
    if not annotate:
        return f'{path}:{line}: {rule}: {message}'
    message = message.replace('%', '%25').replace('\r', '%0D').replace('\n', '%0A')
    return f'::error file={path},line={line},title={rule}::{path}:{line} {message}'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--caches-home', type=Path, default=ROOT / 'Library/InspectCode',
                        help='where InspectCode keeps its caches between runs')
    args = parser.parse_args()
    solution = find_solution(ROOT)
    with tempfile.TemporaryDirectory() as directory:
        report = Path(directory) / 'inspections.sarif'
        inspect(solution, args.caches_home.resolve(), report)
        found = problems(json.loads(report.read_text(encoding='utf-8-sig')))
    for problem in found:
        print(describe(problem, os.environ.get('GITHUB_ACTIONS') == 'true'))
    print(f'Rider inspections: {len(found)} warnings or errors')
    return 1 if found else 0


if __name__ == '__main__':
    sys.exit(main())
