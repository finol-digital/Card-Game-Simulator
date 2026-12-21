# Spec Delta

## Purpose

Lets an automated run of CGS act out a predefined demo storyboard through the app's real interface and capture it as smooth, predictable video frames, so the public demo video can be regenerated for a compatible app version.

## ADDED Requirements

### Requirement: Demo mode is excluded from release builds
Demo mode SHALL exist only in builds produced with the demo build option. Store, Steam, and web release builds MUST NOT contain demo mode and MUST ignore demo command-line arguments.

#### Scenario: Release build ignores the demo flag
- **WHEN** a release build is launched with `--cgs-demo`
- **THEN** CGS starts normally and no demo actions, captions, or frame files are produced

#### Scenario: Demo build honors the demo flag
- **WHEN** a demo build is launched with `--cgs-demo` and an output directory
- **THEN** CGS runs the demo storyboard and writes frames to that directory

### Requirement: Demo mode starts from a predictable state
In demo mode, CGS SHALL start with a fresh data directory, English interface, fixed player names, a fixed shuffle seed, and no developer overlays, so repeated runs of the same version produce the same storyboard.

#### Scenario: Previous user data does not affect the demo
- **WHEN** the machine already has CGS settings, decks, or downloaded games
- **THEN** the demo run does not read or change them and shows only bundled content

#### Scenario: Separate recording profiles
- **WHEN** the host and guest run concurrently or a developer previews the demo locally
- **THEN** settings, player identity, saves, logs and captures are isolated per instance and existing user data remains untouched even after failure

#### Scenario: Shuffle results repeat
- **WHEN** the same demo build runs the storyboard twice
- **THEN** the shuffled and dealt cards are identical in both runs

### Requirement: Demo drives the real interface
The demo SHALL perform each storyboard action through the same controls a player uses, show a visible pointer moving to each control before using it, and locate controls by identity, not fixed screen coordinates.

#### Scenario: Pointer precedes each interaction
- **WHEN** the storyboard plays a card from the hand to the table
- **THEN** the captured frames show the pointer moving to the card, dragging it, and releasing it on the table

#### Scenario: Layout change does not misdirect clicks
- **WHEN** a control moves to a different screen position in a newer version
- **THEN** the demo still interacts with that control at its new position

### Requirement: Demo fails loudly when the storyboard no longer matches the app
If a storyboard step cannot find its target control, or an expected result does not appear within its timeout, the demo SHALL stop, exit with a non-zero status, and report the failed step and a screenshot.

#### Scenario: Missing control
- **WHEN** a storyboard step targets a control that no longer exists
- **THEN** the run exits with a non-zero status naming that step, and no final video is produced

### Requirement: Frame capture is deterministic and smooth
The demo SHALL capture frames at a fixed rate in game time (30 fps), regardless of how fast the machine renders, so animations and pointer movements play back at their intended speed.

#### Scenario: Slow rendering
- **WHEN** a machine renders only a few frames per second in real time
- **THEN** the captured frames still play back smoothly at 30 fps, with animations at normal speed

### Requirement: Loading time is omitted from the video
The demo SHALL pause frame capture while it waits for scenes, decks, or card images to load, and resume once the expected content is visible.

#### Scenario: Deck load
- **WHEN** the storyboard loads a deck that takes several seconds to prepare
- **THEN** the captured frames move directly from the confirmation to the deck on the table

### Requirement: Captions come from an editable storyboard
The demo SHALL show captions on screen according to a storyboard data file. Editing the file's caption text or timing MUST NOT require code changes.

#### Scenario: Reworded caption
- **WHEN** a maintainer changes a caption in the storyboard file and reruns the demo
- **THEN** the new caption text appears in the captured frames at the same point in the storyboard

### Requirement: Demo features only bundled games
The storyboard SHALL use only games bundled with CGS and MUST NOT download or show third-party game content.

#### Scenario: Game showcase
- **WHEN** the storyboard shows game selection
- **THEN** only Standard Playing Cards, Mahjong, and Dominoes appear in the captured frames

### Requirement: Two real players share a table
The demo SHALL record two full-motion views of one LAN session. Both players MUST remain responsive during synchronization and resume recording together at agreed gameplay checkpoints. Recordings SHALL identify the same card and action in both views.

#### Scenario: Replicated action
- **WHEN** a guest drops a card and the host receives the move
- **THEN** both recordings show the same card on the shared table and provide timing information for aligning the two views

#### Scenario: One player loads slowly
- **WHEN** only one player has finished loading
- **THEN** both continue processing network traffic and neither includes loading footage in the shared shot

#### Scenario: Join or replication failure
- **WHEN** either player cannot connect, reach a checkpoint or confirm the same move before its deadline
- **THEN** both runs fail with diagnostics identifying the role and step and no publishable video is produced
