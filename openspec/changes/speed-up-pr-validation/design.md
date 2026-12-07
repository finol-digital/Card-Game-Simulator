# Design

## Context

See proposal.md for motivation and specs/pr-validation-pipeline/spec.md for the behavior contract. The inspected workflow uses Unity 6000.6.8f1, GameCI, hosted Linux/Windows/macOS runners, and an `xcode-27` runner label. Its shared `unity` concurrency group spans push, PR, release, and manual events. PR events currently include only `opened`; develop pushes also run validation.

Measured successful PR baselines:

| Stage | Dec 4 minutes | Dec 2 minutes |
| --- | ---: | ---: |
| Tests | 19.6 | 18.7 |
| Android AAB job | 69.8 | 73.1 |
| Amazon APK job | 64.8 | 66.4 |
| Windows x64 job | 33.5 | 33.2 |
| UWP export job | 22.0 | 18.4 |
| Microsoft packaging/submission | 43.6 | 42.7 |

Sources: [Dec 4 run](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/47253373507), [Dec 2 run](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/46796226450). Dec 4's critical path is tests → Linux matrix → Windows matrix → UWP export → Microsoft submission, totaling about 189 minutes. Android alone and the UWP export/package chain exceed an hour. Existing Library cache declarations do not establish cache effectiveness; inspect logs before attributing build time to cache misses.

Repository policy prohibits agent modifications under `.github`. Applying workflow/action tasks requires a maintainer or an explicit policy override; preparing this change does not override that rule.

## Goals / Non-Goals

**Goals:** Shorten the critical path while retaining the current platform/check inventory; measure queue and execution time; keep versions, artifact provenance, and deployment gates correct as dependencies change. Aim for each longest build/submission path to finish in 45–50 minutes, reserving 10–15 minutes for coordination and variability.

**Non-Goals:** Removing architectures or preview destinations, changing release build quality, automatically purchasing infrastructure, publishing production releases, or guaranteeing when stores make submitted builds available. A 60-minute timeout alone is not a performance improvement.

## Decisions

### 1. Make preparation small and builds independent

Extract event mode, PR association, canonical head SHA, and semantic version into lightweight preparation. Tests and lint run alongside independent platform builds. Preserve existing tests of the PR merge revision where applicable; record both merge SHA and head SHA and ensure the gate corresponds to the current head. Do not silently change checkout semantics to gain speed.

Replace the Linux matrix dependency barrier with separately addressable Android, iOS, Linux, and WebGL jobs (shared implementation can use reusable components). Keep the web profile build distinct. Windows, UWP, and Amazon builds no longer depend on unrelated build outputs. Any retained serialization must document a measured resource or license limit.

Deployments require the shared successful validation gate plus their own verified artifacts: iOS → TestFlight, Android AAB → Google Play test, WebGL → Firebase preview, UWP → Microsoft flight; Steam requires its desktop artifacts. Preserve Amazon's current submission behavior. Preserve all release/manual modes and artifact consumers while replacing matrix-level version outputs with explicit version metadata.

Alternative: leave tests first and only remove platform dependencies. This is a low-risk intermediate step but retains approximately 20 minutes on every path. Starting independent work immediately is the final design; deployment remains gated.

### 2. Select execution capacity from benchmarks

First inventory runner parallelism and Unity activation limits. Benchmark Android on an available larger Linux runner and, if authorized and available, a persistent worker. Benchmark UWP export and packaging with a preinstalled matching Unity/UWP/Visual Studio toolchain. Prefer the least costly configuration that meets the target and maintains isolation. If no available configuration qualifies, report the infrastructure decision instead of declaring the target achieved.

Avoid repeated Unity installation in the UWP chain by colocating export and packaging on a prepared runner where practical. Keep upload gated even when packaging starts before validation finishes. Benchmark MSBuild parallelism against the generated solution. Prebuild versioned Unity/Python images or retain them on suitable workers; measure pull time too, since publishing an image alone does not eliminate downloads.

Alternative: only reorganize YAML. This is insufficient: the estimated Dec 4 path after immediate parallel starts is still approximately 73 minutes. The estimate assumes sufficient capacity and unchanged durations; it is not a measured result.

### 3. Reuse compatible build state, not unverified artifacts

Measure Library restore/save time, import/IL2CPP/Gradle time, and cache eviction/size. Key reusable state by OS/toolchain, Unity version, target/profile, backend and relevant configuration; allow source-change fallback only within compatible toolchains. Retain valid incremental state across source revisions. Confirm GitHub cache branch visibility; do not assume develop caches are available to PR merge refs.

Benchmark building the AAB and APK from a common Android export or retained workspace. Adopt shared compilation only when signing, ABI coverage, defines, versioning, and store-specific packaging are equivalent; otherwise keep independent concurrent builds. Do not reduce Android architectures or switch preview builds to weaker settings. Cold-cache runs must remain correct and visible.

Alternative: broad cross-platform Library sharing risks invalid imports and native compilation state. Avoid it even if restore time looks attractive.

### 4. Use one authoritative preview path per revision

Choose PR `opened`, `synchronize`, and `reopened` events as the authoritative open-PR preview path. Develop pushes retain appropriate non-PR validation but skip duplicate work when an equivalent open-PR revision is covered. Required checks must still attach to the correct revision; document path-filter behavior and branch-protection check names before rollout.

Use preview concurrency scoped to the repository/PR and separate release concurrency. Supersede old preview validation, serialize writes per shared destination, and recheck head identity immediately before submitting. A canceled upload may already have reached a store: use version/submission identity and destination ordering so a late older run cannot overwrite a newer preview. Reuse only artifacts with exact source/configuration identity; retries must inspect submission state to avoid duplicate uploads.

Alternative: keep a single global group. It avoids concurrent activations but adds cross-event queue time and allows PR cancellation to affect release work; explicit capacity controls are preferable.

### 5. Validate end-to-end results rather than job timeouts

Create a reproducible timing report from GitHub run/job/step timestamps and event metadata. Include initial queue time, workflow attempts, revision, cache outcomes, runner class, and acknowledged store submission times. Record store processing separately; TestFlight already skips waiting for build processing.

Compare the baseline against at least three consecutive representative qualifying PR revisions after rollout, including a C# change, a content/build-input change, and a deliberate cold-cache run. Require all applicable checks/submissions to succeed within 60 minutes for those acceptance runs. Report failed/canceled attempts separately without presenting a successful retry as the whole elapsed time. Keep raw reports in ignored Temp/ or Logs/ and summarize results in developer-docs/pr-validation-performance.md.

## Risks / Trade-offs

- Increased concurrent Unity activations → verify entitlements and activation behavior; cap concurrency to supported capacity.
- More build minutes when tests fail → retain strict deployment gates and cancel superseded work; compare cost as well as latency.
- Persistent workers retain credentials or state → isolate trusted jobs, clean workspaces/secrets, and validate cache provenance; do not run untrusted fork code with deployment credentials.
- Required check names change → map existing branch protection to the replacement gates before switching triggers; never count skipped required work as success.
- Store or runner delays exceed budgets → record them explicitly; keep the target unmet rather than hiding queue time or dropping destinations.
- Native cache reuse changes outputs → validate target, version, signing, and runtime smoke behavior before adopting reuse.

## Migration Plan

1. Capture inventory, baseline reports, runner/license constraints, and maintainer authorization for protected workflow edits.
2. Refactor preparation and dependency gates while retaining current runners; validate event modes and failure behavior.
3. Benchmark and adopt Android/UWP toolchain and cache improvements, then consolidate event/concurrency behavior.
4. Run representative preview validation with authorized test submissions, inspect every destination, and record timing acceptance results.
5. Roll back dependency/runner/trigger changes independently if checks, artifact identity, or submission ordering regress. Restore the prior workflow and required-check mapping together; retain useful diagnostics. Do not release merely to validate release-mode routing.

## Open Questions

- Which available runner size and cache layout offers the best measured cost/latency trade-off?
- Does sharing Android export state materially improve AAB/APK completion without changing store-specific outputs?

These are bounded benchmark selections within the design; the coverage, deployment gates, and timing target remain fixed.
