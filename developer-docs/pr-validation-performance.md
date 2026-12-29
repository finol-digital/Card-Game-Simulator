# PR validation performance

## Current implementation

The `speed-up-pr-validation` change targets all applicable checks and automated
preview submissions within an hour. The workflow refactor is implemented locally;
the target has **not** been demonstrated in CI.

`prepare` selects event ownership, source/validation revisions and the PR build
version before Unity startup. Tests and these builds then run independently:

- Android AAB, iOS export, Linux player and WebGL (one reusable workflow, four jobs).
- Web single-player profile, macOS, Windows x86/x64, UWP export and Amazon APK.

Quality analysis starts after the tests, because it sends their code coverage to
SonarQube. It still runs, without coverage, when the tests fail. Tests only wait on
`prepare`, so this lengthens a PR only where quality analysis finishes after the builds.
It also runs Rider's inspections (`tools/ci/rider_inspections.py`), and reports the
SonarQube result before failing on them.

TestFlight depends on iOS, Google Play test on Android, Firebase preview on WebGL,
and Microsoft flight on UWP. Steam still requires Linux, macOS and both Windows
artifacts. All deployments retain successful tests and quality analysis as gates.
Linux retains its startup regression check. Tests retain EditMode, PlayMode and
Unity log scans. No platform, architecture, signing option or build-quality
setting has been removed. Amazon preview still produces an APK for manual Live
App Testing submission; it cannot automatically finish that store's test upload.

Build jobs only stage Actions artifacts. GitHub release archives are published by
`publishReleaseArchives` after tests, quality analysis and all archive producers
succeed. Amazon APK compilation is separate from its gated publication job.
No release upload or store submission is permitted by a build-only success.

The graph can schedule up to ten Unity builds plus tests and quality analysis on a
full PR. Verify Unity entitlement and hosted-runner concurrency before CI rollout.
No larger runner, license purchase, or persistent worker was provisioned. This
local implementation does not establish that the account can run all jobs at once.

## Trigger ownership and identity

- PR `opened`, `synchronize` and `reopened` events run qualifying previews.
- A develop push skips duplicate validation only when an open main-targeting PR
  from this repository's develop branch has the identical head SHA. Other pushes
  retain validation. New helper/workflow paths are included in both path filters.
- Tests retain their PR merge checkout. Builds retain the PR head checkout and
  full history. Preparation computes the existing PR semantic version once and
  passes it to all builds; non-PR events retain GameCI Semantic versioning.
- Deployments download artifacts from the same workflow run. Download actions do
  not specify another run or an external repository. Each consumed build/archive
  has a separate provenance artifact containing source SHA, repository, run ID,
  target/profile and version. Writers check the actual checkout SHA; consumers
  compare identity and the producer job's version before using the artifact.
  Retries can reuse successful producer artifacts from the same run. This metadata
  is not a signed attestation or a checksum of the payload. Store-side retry
  idempotency remains outstanding work.
- Release and manual modes remain separate from automatic PR cancellation.
  Preview destination jobs serialize writes and recheck the current PR head before
  submission. This check is not a transaction with the external store: already
  accepted uploads can race with a later PR push. TestFlight now builds/signs
  first, rechecks the head, then uploads the explicit IPA in a separate Fastlane
  invocation. Manual runs associated with an open PR also recheck its current
  head and repository. Strong store-side stale-submission protection and retry
  reconciliation remain outstanding.
- Do not enable duplicate legacy push preview paths alongside the PR event path.
  For rollback, restore trigger ownership and dependencies together.

## Caches and Windows packaging

Library keys/fallbacks now include OS, Unity version, package/project settings and
platform. Windows no longer falls back to another Windows architecture's Library.
The first run after migration will be cold. Source-only changes can restore a
compatible previous Library; package/project-setting changes intentionally start
fresh. Do not attribute a successful cache step to a hit without inspecting logs.

Read-only inspection on 2026-12-06 found 9 caches totaling 10,461,913,084 bytes.
The Android Library occupied 6,118,610,110 bytes and the two Windows Libraries
occupied 4,132,049,603 bytes. The returned entries were scoped to a PR merge ref;
no other platform Library appeared in that snapshot. This strongly motivates
investigating cache retention/eviction and capacity, but does not prove which
historical build stages missed their caches. PR merge-ref caches are not a shared
cache available to every branch or a future PR. Avoid adding a large Unity
installation cache without accounting for existing cache pressure.

PR #651 measurements on 2026-12-07 found 7 caches totaling 15.7 GB, above the
10 GB default, so Android and Amazon Libraries (about 6 GB each) evicted each
other: Android took 13 minutes with a cache hit and 62 minutes without one. The
Amazon APK job now restores the Android Library read-only (same target and
settings; only APK vs AAB differs) instead of saving a second copy.

Microsoft packaging uses MSBuild `/m:2`; the solution has only two projects and
IL2CPP parallelizes its own C++ compile, so a higher `/m` would not help. The Store
job no longer installs Unity (about 10-15 minutes). The generated solution bundles
IL2CPP and only reads `Players/UAP/il2cpp/x64/Master`, `External/AgilitySdk/x64`
and `External/DirectML/x64` through `$(UnityWSAPlayerDir)`, so `buildWSAPlayer`
exports those folders from its Unity container (`tools/ci/export_uwp_player_support.py`)
as `cgs-WSAPlayer-MetroSupport`. If a Unity upgrade adds references, extend that
list. The remaining Store cost is the roughly 29-minute MSBuild/IL2CPP compile. Linux image
pre-pulls now use explicit Ubuntu module tags (android, ios, webgl, linux-il2cpp),
instead of constructing invalid module names from Unity target names.

## Repository controls checked

The legacy branch-protection endpoint returns 404, but active repository rulesets
protect main. `Require develop releases to main` requires the `Develop to main`
status check. The `main` ruleset prevents deletion and non-fast-forward updates.
These controls are unchanged. The repository runner endpoint returned no
repository-level self-hosted runners; it does not establish organization runner
availability or licensed Unity concurrency.

Reusable Linux builds change their displayed check names to nested names such as
`Build for Android / Build for Android`. No inspected ruleset requires the former
Linux build names. Review any external automation using those names before rollout.
Unit Tests, Quality Check and the separate Develop to main check keep their names.

The user explicitly authorized this change's `.github` edits on 2026-12-06.
That authorization does not purchase runner capacity, modify account entitlements,
or authorize production deployment.

## Local verification

```sh
python3 -m venv /tmp/cgs-ci-validation-venv
/tmp/cgs-ci-validation-venv/bin/pip install -r tools/ci/requirements.txt
/tmp/cgs-ci-validation-venv/bin/python -m unittest discover -s tools/ci -p 'test_*.py'
node --test tools/ci/test-preview-routing.cjs
ruby tools/ci/test_fastlane_preview.rb
ruby -c fastlane/Fastfile
actionlint -config-file tools/ci/actionlint.yaml -shellcheck='' -ignore 'constant expression "false" in condition' .github/workflows/main.yml .github/workflows/unity-linux-build.yml
git diff --check
```

The actionlint invocation recognizes the existing `xcode-27` label and excludes
only the pre-existing disabled Microsoft Store CLI packaging block (`if: false`).
ShellCheck is not part of this invocation. The graph tests enforce validation
ancestors for deployments, independent build starts, target coverage, provenance
consumers, Git-derived version behavior and cache compatibility;
the Node tests exercise event ownership and current-head rejection. Ruby tests
exercise the upload-only lane using a fake Fastlane DSL without store access.
Keep tool environments outside Unity's Temp directory, which the Editor can clear.

## Timing collection and acceptance

```sh
python3 tools/ci/workflow_timing.py 47253373507 --cache-logs --output Temp/pr-validation/baseline-dec4.json
python3 tools/ci/workflow_timing.py 46796226450 --cache-logs --output Temp/pr-validation/baseline-dec2.json
```

The helper uses authenticated `gh`, paginates jobs and reports every attempt with
the original run start. Pass `--event-at <ISO-8601 timestamp>` when the original
event time is known. Otherwise the clock starts at workflow creation, excluding
any event-to-creation delay; do not label that as exact event latency. It separates
job execution, queue duration (when available), and start offset including upstream
waits. Failed/canceled runs are never labeled successful. `--cache-logs` parses
explicit Library restore/miss messages in retained job logs without printing raw
logs. Download failures and missing messages remain unknown, never inferred from
step success. Baseline job-log downloads were unavailable during this session;
timing metadata was available. Store processing is outside this measurement.
Raw reports stay in ignored Temp/ or Logs/.

Reproduced baselines from job timestamps: Dec 4, 11,323 seconds; Dec 2, 11,179
seconds. These end at the last non-skipped job, so they differ by roughly a second
from run-updated timestamps.

Optimized PR #651 runs (minutes from workflow creation to the last job):

| Run | Head | Total | Notes |
| --- | --- | --- | --- |
| 47761875163 | 56a0e223 | 67 | Android/Amazon Library evicted; Store installed Unity |
| 47783648600 | 0a8a937a | 73 | Android/Amazon Library evicted; Store used exported MetroSupport (54) |

In both, every other preview finished by 58 minutes, and Android took 13
minutes on the one run that restored its Library. The repository cache limit was
raised from 10 GB to 15 GB on 2026-12-07; the full Library set is roughly 25 GB,
so later runs must confirm that Android's Library survives eviction.

Before marking the change complete, benchmark Android and UWP on available
capacity, validate cold-cache behavior, confirm store/package equivalence, and run
three consecutive representative PR revisions (code, build/content inputs, cold
cache). Include queues and unsuccessful attempts. Every applicable check and
automated preview submission must succeed within 60 minutes; record manual Amazon
submission and external processing separately. Keep unmet targets explicit.

Rollback the main/reusable workflows, provenance action and CI helpers together; restore
prior check-name consumers if configured. Existing artifacts and cache entries
need not be deleted. Do not change public release settings just to test routing.
