# demo-video-production Specification

## Purpose

Lets a maintainer generate a finished, YouTube-ready CGS demo video for a chosen version on demand and download it in one package, without screen recording by hand.

## Requirements

### Requirement: Demo video is generated on demand
The repository SHALL provide a GitHub Actions workflow that runs only when started manually. It SHALL accept the ref to build, defaulting to main until the first compatible stable release and then to the latest compatible stable release, and MUST NOT run on pushes, pull requests, releases, or a schedule.

#### Scenario: Manual run for a release
- **WHEN** a maintainer starts the workflow for a release tag
- **THEN** it builds that version, records the demo, and publishes a downloadable artifact named with the app version

#### Scenario: Unsupported source
- **WHEN** a request selects an untrusted ref or a revision missing required demo capabilities
- **THEN** it fails before executing selected code or exposing Unity credentials and explains which versions are supported

#### Scenario: Branch moves during a run
- **WHEN** the chosen branch changes after validation
- **THEN** the player, storyboard, music and production tools all come from the originally validated commit identified in the download

#### Scenario: Ordinary development activity
- **WHEN** commits are pushed or pull requests are opened
- **THEN** the demo video workflow does not run

### Requirement: Demo generation does not disrupt release builds
The demo workflow SHALL use its own concurrency group. Starting it MUST NOT cancel or block the test, build, and deploy workflow.

#### Scenario: Release build running
- **WHEN** the demo workflow starts while a release build is in progress
- **THEN** the release build continues unaffected

### Requirement: Video meets YouTube upload expectations
The composed video SHALL be an MP4 file using H.264 video, at 1920×1080 and 30 fps, with AAC stereo audio normalized to about −14 LUFS.

#### Scenario: Default output
- **WHEN** the workflow runs with default inputs
- **THEN** the MP4 file is 1920×1080 at 30 fps with H.264 video and AAC audio

### Requirement: Video is short and paced for new viewers
The composed video SHALL run between 50 and 80 seconds. It SHALL open with tabletop play in the first 4 seconds and end with a card telling viewers to play free in the browser at `cgs.gg`. The closing card MUST NOT show the app version, which stays in the package.

#### Scenario: Length check
- **WHEN** composition would produce a video outside 50–80 seconds
- **THEN** the workflow fails and reports the actual length

#### Scenario: End card
- **WHEN** the video reaches its final seconds
- **THEN** it shows the CGS logo and `cgs.gg` without a version number

### Requirement: Two-player segment is shown side by side
The video SHALL include a segment that shows the host's and the joining player's screens side by side, each labeled by player.

#### Scenario: Multiplayer segment
- **WHEN** the video reaches the multiplayer segment
- **THEN** both players' screens are visible at the same time, and an action by one player appears on the other player's screen

### Requirement: Music is openly licensed and attributed
The video SHALL use only music under an open license that allows commercial use on YouTube, preferring CC0. The repository MUST record each track's source, author, and license next to the file. Any required attribution MUST appear in the generated YouTube description.

#### Scenario: Attribution-required track
- **WHEN** the selected track is licensed under CC BY
- **THEN** the generated description includes the title, author, source URL, and license required by that license

#### Scenario: Missing license record
- **WHEN** a music file has no license record
- **THEN** composition fails before producing a video

### Requirement: Artifact contains everything needed to publish
The workflow artifact SHALL contain the MP4 video, a 1280×720 thumbnail of the CGS logo, a contact sheet of stills for quick review, a website metadata template with placeholders for the YouTube ID and upload date, and a text file with a suggested title, description, version, and music and Arcmage attribution.

#### Scenario: Maintainer downloads the artifact
- **WHEN** a maintainer downloads the artifact from a successful run
- **THEN** it contains the video, thumbnail, contact sheet, and YouTube description text file

### Requirement: Failed recordings do not produce a video
If recording fails at any step, the workflow SHALL fail, MUST NOT publish a video artifact, and SHALL upload diagnostics: the player logs and the screenshot of the failed step.

#### Scenario: Storyboard step fails
- **WHEN** the demo stops because a control is missing
- **THEN** the workflow run fails and its diagnostics artifact contains logs and a screenshot of that step

### Requirement: The cut explains CGS without sound
The demo SHALL show two people playing in the opening four seconds, all three bundled games, dealing and moving cards, deck editing and game creation controls. It SHALL use readable English captions, instrumental music without narration and one shared caption area for multiplayer. Connection details MUST stay off screen.

#### Scenario: Muted phone playback
- **WHEN** the video is reviewed muted at phone size
- **THEN** both players can be distinguished, the guest drop and host appearance are visible within five output frames of each other, and the final invitation is legible

### Requirement: Publication checks reject defective output
The workflow SHALL verify the finished media, music coverage and recording evidence before publishing the package.

#### Scenario: Broken recording or encode
- **WHEN** required artwork is missing, an action shot is black or frozen, the two views disagree, audio ends prematurely or the encoded media fails format or loudness checks
- **THEN** the run fails with diagnostics identifying the failed check and publishes no video package

#### Scenario: Final timing
- **WHEN** transitions overlap source clips
- **THEN** duration and any published timestamps reflect the finished edit and music covers the entire cut including fades
