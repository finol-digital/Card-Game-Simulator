# Spec Delta

## Purpose

Provide timely, complete validation and preview deployment submissions for develop-to-main revisions while retaining release integrity and clear timing evidence.

## ADDED Requirements

### Requirement: One-hour validation target
The pipeline SHALL target completion of every applicable check and preview deployment submission within 60 minutes of the triggering GitHub event, including queue time. It SHALL report overruns without treating incomplete checks as successful. Store processing after an acknowledged submission SHALL be reported separately.

#### Scenario: Representative PR validation
- **WHEN** a qualifying develop-to-main revision is validated
- **THEN** the report measures from the triggering event through the last required check or preview submission
- **AND** identifies whether the 60-minute target was met and which stages caused any overrun

#### Scenario: Store processes an accepted upload
- **WHEN** a store acknowledges a preview submission but continues processing it
- **THEN** submission completion is recorded separately from tester availability

### Requirement: Preserve validation and platform coverage
The pipeline SHALL retain all currently applicable tests, quality gates, Unity log scans, startup regression checks, platform builds, and preview destinations. Performance improvements SHALL NOT silently skip checks, reduce shipped architecture coverage, or replace release-equivalent validation with weaker build settings.

#### Scenario: Full qualifying change
- **WHEN** a change requires full Unity validation
- **THEN** EditMode, PlayMode, quality analysis, log scanning, startup regression, and all existing applicable platform/profile outputs are accounted for
- **AND** each existing applicable preview destination receives its required artifact

### Requirement: Independent validation progress
The pipeline SHALL allow independent builds and checks to progress within available runner and license capacity. A deployment SHALL NOT wait for unrelated platform artifacts, except where a shared required validation gate or documented capacity limit requires it.

#### Scenario: Android build remains in progress
- **WHEN** iOS or WebGL artifacts and their required validation gates have succeeded
- **THEN** their preview submissions can proceed without waiting for Android

### Requirement: Deployment gates and revision identity
Every preview submission SHALL require successful applicable tests, quality gates, and artifact checks for the same identified revision. Artifacts SHALL retain source SHA, target/profile, and build version identity. Failed, canceled, missing, or skipped required checks SHALL NOT authorize deployment.

#### Scenario: Build completes before a failing test
- **WHEN** a platform build succeeds but a required validation check fails
- **THEN** its preview submission does not run

#### Scenario: Artifact belongs to another revision
- **WHEN** a deployment receives an artifact whose source identity differs from the revision being validated
- **THEN** it rejects that artifact and reports the mismatch

### Requirement: Current revision and release isolation
The pipeline SHALL validate new qualifying revisions of an open develop-to-main PR, avoid duplicate preview submissions for the same revision and destination, and prevent superseded revisions from replacing newer previews. Canceling obsolete preview work SHALL NOT cancel a release pipeline.

#### Scenario: Push updates an open PR
- **WHEN** develop receives a new qualifying revision while its PR is open
- **THEN** validation is associated with the new revision and obsolete pending preview work is superseded
- **AND** simultaneous push and PR events do not produce duplicate preview submissions

#### Scenario: Preview update during a release
- **WHEN** preview work is superseded while a release is active
- **THEN** release execution and release artifacts remain isolated

### Requirement: Auditable timing evidence
The pipeline SHALL expose run identity, revision, runner class, cache outcome, queue duration, job/step duration, and final check/submission status sufficient to compare baseline and optimized runs. Cache misses SHALL preserve correctness and remain visible in timing reports.

#### Scenario: Cold-cache execution
- **WHEN** a required build cache is unavailable
- **THEN** the pipeline rebuilds the necessary state and records the cache miss and resulting duration
- **AND** it does not reuse incompatible artifacts or hide the run from performance reporting
