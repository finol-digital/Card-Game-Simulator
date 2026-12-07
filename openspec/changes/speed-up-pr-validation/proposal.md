# Proposal

## Why

Develop-to-main PR validation and preview deployments take roughly three hours, delaying feedback and release testing. The target is to complete all existing checks and preview deployment submissions within 60 minutes without reducing platform coverage or weakening deployment gates.

## What Changes

- Run independent platform builds concurrently with tests and quality analysis, within verified runner and Unity license capacity.
- Make each deployment depend on its own artifacts and successful validation instead of unrelated platform builds.
- Accelerate Android AAB/APK builds and the UWP export/package pipeline through measured runner, toolchain, and cache improvements.
- Avoid duplicate preview pipelines for the same revision and cancel obsolete preview work without canceling releases.
- Preserve all checks, platform outputs, versioning, signing, and preview destinations; prevent stale revisions from deploying.
- Record end-to-end and per-stage timings, including queues, and validate the one-hour target with representative PR runs.

## Capabilities

### New Capabilities

- `pr-validation-pipeline`: Complete, timely validation and preview deployment of develop-to-main revisions, including deployment gates, artifact identity, concurrency, and timing evidence.

### Modified Capabilities

None.

## Impact

- Planned implementation affects `.github/workflows/main.yml` and potentially `.github/actions/unity-windows-python`, build helpers, runner infrastructure, and cache configuration.
- Runner capacity/cost and Unity activation concurrency must be established before increasing parallelism. Infrastructure purchases and external deployments are not authorized by this proposal.
- Internal measurement tools and operating guidance belong under `tools/` and `developer-docs/`; raw timing reports belong in ignored `Logs/` or `Temp/`.
- The repository currently prohibits agent edits under `.github`. A maintainer must implement those portions or explicitly override that restriction before an agent applies them. This change creates planning artifacts only.
