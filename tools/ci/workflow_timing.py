#!/usr/bin/env python3
"""Report GitHub Actions timing; requires gh authentication for live collection."""
import argparse
import datetime as dt
import json
from pathlib import Path
import subprocess


def timestamp(value):
    return dt.datetime.fromisoformat(value.replace('Z', '+00:00')) if value else None


def seconds(start, end):
    a, b = timestamp(start), timestamp(end)
    return max(0, (b - a).total_seconds()) if a and b else None


def summarize(run, jobs, event_at=None):
    start = event_at or run['created_at']
    required = [j for j in jobs if j.get('conclusion') != 'skipped']
    complete = run['status'] == 'completed' and all(j.get('completed_at') for j in required)
    end = max((j['completed_at'] for j in required if j.get('completed_at')), default=None)
    elapsed = seconds(start, end) if complete else None
    return {
        'run_id': run['id'], 'url': run.get('html_url'), 'head_sha': run['head_sha'],
        'attempt': run.get('run_attempt', 1), 'event': run['event'],
        'status': run['status'], 'conclusion': run.get('conclusion'),
        'start': start, 'start_basis': 'event' if event_at else 'workflow_created_at',
        'elapsed_seconds': elapsed,
        'within_hour': elapsed <= 3600 if elapsed is not None else None,
        'successful': run.get('conclusion') == 'success',
        'notes': [
            'Workflow creation excludes event-to-creation delay unless --event-at is supplied.',
            'All attempts retain the original start; a retry does not reset elapsed time.',
            'Job queue time is unknown when the API omits created_at.',
            'Store processing and Amazon manual Live App Testing submission are not measured.',
            'Cache outcomes require log inspection; no cache hit is inferred from step success.',
        ],
        'jobs': [{
            'id': j['id'], 'name': j['name'], 'conclusion': j.get('conclusion'),
            'runner': j.get('runner_name'), 'labels': j.get('labels', []),
            'queue_seconds': seconds(j.get('created_at'), j.get('started_at')),
            'start_offset_seconds': seconds(start, j.get('started_at')),
            'execution_seconds': seconds(j.get('started_at'), j.get('completed_at')),
            'cache_outcome': 'unknown; inspect cache step logs',
            'steps': [{'name': s['name'], 'conclusion': s.get('conclusion'),
                       'seconds': seconds(s.get('started_at'), s.get('completed_at'))}
                      for s in j.get('steps', [])],
        } for j in jobs],
    }


def api(path):
    return json.loads(subprocess.check_output(['gh', 'api', path], text=True))


def library_cache_outcome(log):
    """Use explicit action messages, never infer a cache hit from step success."""
    for line in log.splitlines():
        if 'Cache restored from key: Library-' in line:
            return 'restored'
        if 'Cache hit occurred on the primary key Library-' in line:
            return 'exact-hit'
        if 'Cache not found for input keys: Library-' in line:
            return 'miss'
    return 'unknown; no Library cache outcome in log'


def collect(repo, run_id, event_at=None, cache_logs=False):
    run = api(f'repos/{repo}/actions/runs/{run_id}')
    reports = []
    for attempt in range(1, run.get('run_attempt', 1) + 1):
        detail = api(f'repos/{repo}/actions/runs/{run_id}/attempts/{attempt}')
        # Preserve original creation even if the attempt API uses a later timestamp.
        detail['created_at'] = run['created_at']
        jobs, page = [], 1
        while True:
            batch = api(f'repos/{repo}/actions/runs/{run_id}/attempts/{attempt}/jobs?per_page=100&page={page}')['jobs']
            jobs.extend(batch)
            if len(batch) < 100:
                break
            page += 1
        report = summarize(detail, jobs, event_at)
        if cache_logs:
            for job in report['jobs']:
                if not any(s['name'] == 'Cache Library' for s in job['steps']):
                    job['cache_outcome'] = 'not-applicable'
                    continue
                result = subprocess.run(
                    ['gh', 'api', f"repos/{repo}/actions/jobs/{job['id']}/logs"],
                    capture_output=True, text=True, encoding='utf-8', errors='replace',
                )
                job['cache_outcome'] = (library_cache_outcome(result.stdout) if result.returncode == 0
                                        else 'unavailable; log download failed')
        reports.append(report)
    return reports


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run_id', type=int)
    parser.add_argument('--repo', default='finol-digital/Card-Game-Simulator')
    parser.add_argument('--event-at', help='Original event UTC timestamp, when available')
    parser.add_argument('--output', type=Path)
    parser.add_argument('--cache-logs', action='store_true', help='Inspect retained job logs for Library cache outcomes')
    args = parser.parse_args()
    result = json.dumps(collect(args.repo, args.run_id, args.event_at, args.cache_logs), indent=2)
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(result + '\n')
    else:
        print(result)


if __name__ == '__main__':
    main()
