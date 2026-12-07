# Tasks

## 1. Baseline and implementation prerequisites

- [x] 1.1 Inventory all event modes, checks, platform/profile outputs, deployment consumers, source/version semantics, and required-check names; verify the inventory against main.yml and branch protection and record it in developer-docs/pr-validation-performance.md.
- [x] 1.2 Add a timing report helper under tools/ that records event-to-completion, queues, attempts, job/step durations, revision, runner and cache outcomes; verify calculations with timestamp fixtures including retries, skipped and canceled jobs, and reproduce the two baseline runs from design.md.
- [ ] 1.3 Document available runner capacity, Unity activation concurrency, and cache visibility/limits; verify them against account configuration and representative logs before selecting parallelism limits.
- [x] 1.4 Establish a maintainer implementation handoff or explicit override of AGENTS.md's protected-file rule before editing .github; verify authorization is recorded and identify any separate infrastructure approval needed.

## 2. Independent builds and deployment gates

- [x] 2.1 Extract lightweight event/PR/revision/version preparation and separate the test/quality deployment gate; verify push, PR, release, and manual inputs retain intended SHA and semantic-version behavior.
- [x] 2.2 Split Linux targets into independently consumable jobs and remove unrelated Windows, UWP, and Amazon dependencies; verify the graph permits builds alongside tests/lint and preserves every platform/profile artifact.
- [x] 2.3 Reconnect preview and release consumers to their actual artifacts and required validation gates; verify failing, skipped, canceled, or missing required checks block submission and mismatched artifact identities are rejected.
- [x] 2.4 Add focused workflow/event-condition verification and run a YAML/action linter; verify TestFlight/Firebase do not wait for Android and Steam retains required desktop dependencies. Document the resulting graph and required-check mapping in the internal guide.

## 3. Android build acceleration

- [ ] 3.1 Profile AAB and APK import, native compilation, Gradle, cache, and transfer times on current and available faster runners; verify reports include identical source/settings and cold/warm cases with cost estimates.
- [ ] 3.2 Implement compatible Android cache/toolchain reuse and select the measured runner configuration within approved resources; verify cache misses succeed and keys cannot restore incompatible Unity/target/backend state.
- [ ] 3.3 Benchmark shared Android export/compilation for AAB and APK and adopt it only if equivalent and beneficial; verify signing, version codes, ABIs, defines, and store package validation, documenting either the adopted path or evidence for keeping independent builds.
- [ ] 3.4 Verify the selected Android paths meet the 45–50 minute build/submission budget in benchmark runs; document measured limits and outstanding capacity needs rather than marking an unmet target complete.

## 4. UWP and Windows toolchain acceleration

- [ ] 4.1 Benchmark UWP export/package on a prepared matching Unity/UWP/MSVC environment, including MSBuild parallelism; verify package equivalence and record toolchain/install/compile durations.
- [ ] 4.2 Implement the selected prepared environment or combined export/package execution without delaying packaging on unrelated builds; verify the resulting msixupload retains version, architecture, and store metadata and is withheld when validation fails.
- [ ] 4.3 Eliminate repeated Unity/Python image preparation where measurements justify it using versioned images or retained toolchains; verify Python catalog validation still runs and compare total pull/setup time, not only image build time.
- [ ] 4.4 Document worker cleanup, credential isolation, cache compatibility, and recovery procedures; verify the complete UWP submission path against its 45–50 minute budget and scan Unity logs if assets/settings/packages change.

## 5. Event routing and submission ordering

- [x] 5.1 Make qualifying PR opened/synchronize/reopened events authoritative for previews and suppress equivalent develop-push preview work; verify event fixtures cover PR updates, no-open-PR pushes, path filtering, manual modes, and releases without missing required checks.
- [ ] 5.2 Replace global cancellation with isolated preview/release concurrency and capacity controls; verify superseding a PR does not cancel release work or exceed licensed Unity concurrency.
- [ ] 5.3 Add current-head and exact-artifact checks immediately before submission, destination ordering, and retry/submission identity handling; verify duplicate events and superseded runs cannot duplicate submissions or replace newer previews.
- [x] 5.4 Update the internal guide with trigger ownership, check-name migration, cancellation/retry behavior, and rollback steps; verify the documented event scenarios against workflow-condition checks.

## 6. End-to-end acceptance

- [ ] 6.1 Validate all spec failure scenarios across the integrated pipeline, including failed tests, absent artifacts, stale revisions, concurrent release/preview work, and cache loss; retain results in ignored Logs/ or Temp/.
- [ ] 6.2 Run at least three consecutive representative qualifying PR revisions, covering a C# change, content/build-input change, and deliberate cold cache, with authorized preview submissions; verify every existing applicable check and submission succeeds within 60 minutes including queues and report store processing separately.
- [ ] 6.3 Summarize before/after durations, runner cost, cache behavior, destination receipts, and any remaining overruns in developer-docs/pr-validation-performance.md; verify release/manual routing without publishing a production release and confirm rollback/check-mapping procedures remain valid.

## Implementation notes (2026-12-06)

- User explicitly authorized `.github` workflow edits. Implemented the dependency refactor, PR event ownership, release-isolated cancellation, current-head checks, compatible Library cache prefixes, and MSBuild `/m:2` locally.
- Builds now overlap tests/lint after preparation. GitHub release archives and Amazon publication moved to gated jobs. Preparation calculates the PR version once, preserving legacy Git semantics; fixture repositories verify the calculation.
- Timing helper and fixture tests reproduce both baselines and support explicit Library cache outcome parsing via --cache-logs. Historical job-log downloads were unavailable; missing cache evidence is reported as unknown, not inferred.
- Provenance manifests now bind consumed builds and release archives to repository, source SHA, workflow run, target/profile and producer version. Task 5.3 remains open for store retry idempotency and fully closing submission races. Same-run downloads and current-head checks provide partial safeguards.
- No new infrastructure, live CI run, push, or deployment was performed. Runner/license capacity, Android/UWP benchmarks, and the three-run one-hour acceptance test remain unverified. See developer-docs/pr-validation-performance.md for the implementation and remaining work.

- Follow-up: TestFlight packaging and upload are separate steps, with a fresh current-head check between them. Manual preview submissions now verify the associated PR's current head and source repository too. Upload-only lane tests use a fake Fastlane DSL; no Apple service was contacted. Full store retry reconciliation and live acceptance still require integration verification.
