# Design

## Context

CGS renders uGUI into a single browser canvas. A dedicated desktop player lets the director locate live controls and capture actual gameplay on a software renderer. The existing Linux build lives in `.github/workflows/unity-linux-build.yml`. Its startup check runs without graphics, so it does not establish capture quality. GitHub only accepts manual dispatch after the workflow exists on the default branch, currently `main`. Older releases such as `v1.174` lack the director and tools.

## Goals / Non-Goals

Deliver a repeatable, caption-led, roughly 55-second demo from a known commit. Show a real shared table immediately and finish with a clear invitation to play. Keep the director out of shipped players. Support local iteration without touching personal data.

Exclude automatic upload, deployment, narration, alternate frame rates, vertical cuts, community downloads and live Internet lobbies.

## Decisions

### 1. Bootstrap and trust

Add only the approved `.github/workflows/demo_video.yml`. Start with a manual validation workflow, lint it and test its resolver locally. It must reach `main` through the normal develop-to-main release process before the first dispatch. Keep ordinary release jobs unchanged. After registration, run the reviewed trial workflow from develop with explicit develop input. Distinguish GitHub's workflow branch selector from the source input.

Use `workflow_dispatch` with one optional string input `ref`, `contents: read` and a dedicated `demo-video` concurrency group. Run the build in the demo-build environment with explicit main and develop branch rules, required review by davidmfinol, self-review permitted for manual dispatch and admin bypass disabled. Review the workflow and validated source commits before approval. Reuse the existing repository Unity secrets only in the GameCI step. This protects the job while retaining existing repository-wide secret availability. Give validation and recording no Unity credentials.

In a read-only job, use trusted workflow logic and GitHub API data to allow only this repository's main, develop or published stable release tags whose peeled commits belong to main history. Resolve exact namespaces, reject ambiguous refs, arbitrary SHAs, forks and PR refs, and pass input as data. Never run candidate scripts to validate trust. Check a versioned capability manifest and required files at the immutable SHA. The trial accepts a trial manifest only on explicitly selected develop. Production requires the complete director, storyboard, scripts and licensed music. Reject incompatible explicit requests with a supported-ref message and no fallback.

For blank input choose the newest compatible stable release by publication date, otherwise main. If main lacks production support, explain how to run the trial. Record the choice and SHA in the summary. Pin the build checkout to that SHA with LFS and disabled persisted credentials. Include full history for GameCI versioning. Check the player-reported version against the build output and include version and SHA in the package.

### 2. Build and prove the recording path

Follow the pinned builder, Unity version selection, license handling, LFS and versioning in the reusable Linux workflow. Omit the shared Library cache to prevent selected sources from populating the default branch cache. Extend `Cgs.Editor.BuildCgs.BuildWithOptions` with a dedicated demo switch that applies only `CGS_DEMO` through `BuildPlayerOptions.extraScriptingDefines`. Reject persistent demo defines in release paths, including profile builds. Constrain `CgsDemo.asmdef` to `CGS_DEMO || UNITY_EDITOR`, reference Cgs in one direction and ignore activation under CGS_SINGLEGAME. Check actual release player contents and behavior.

Archive the complete player directory with tar to preserve permissions. Package the recording tools, music, logo and font from the verified checkout before GameCI runs. Pass their archive digest through a job output. In a fresh record job verify the digest, unpack both archives, verify executable permissions and dependencies, and install FFmpeg, Xvfb and Mesa software drivers. Use separate displays, windowed players and background execution with graphics enabled. Compare GLCore and Vulkan. If Linux fails, rebuild for StandaloneWindows64 with a matching Editor module and verify D3D11 software rendering on Windows before selecting it.

**Trial acceptance.** Before the full director, record a populated table, actual pointer drag, flip and replicated guest play. Produce ten seconds of labeled side-by-side H.264 footage at 30 fps (300 frames per view). Inspect artwork, motion, UI and replication. Measure CPU, peak memory, disk use and throughput for both simultaneous 720p views and a representative solo 1080p sample. Project the full edit against available disk and a 45-minute recording target within a 120-minute job. Document measurements and runner choice. If neither backend passes, stop and revisit capture before expanding the storyboard.

### 3. Clean startup and input

Follow BenchmarkOptions parsing for `--cgs-demo`, output, storyboard and role. Launch each role with an independent temporary profile, player name, English locale, logs and output. Set HOME and XDG paths before Linux startup. Verify effective paths and preferences with sentinel data. For macOS, Windows and Editor runs where OS preferences may be shared, route storage and preferences through isolated providers before any reads, including bundled installation state, defaults, settings and identity. Audit direct PlayerPrefs and persistentDataPath access. If isolation cannot be proven, refuse capture before writing. Never clear personal preferences. Clean up temporary data on success and failure while retaining diagnostics.

CardStack's shuffle uses a thread-local System.Random seeded from clock and thread ID. Supply a scoped seeded source at the actual shuffle boundary for recording and tests, reset between runs, and retain the normal seed elsewhere. Preload only Standard Playing Cards, Mahjong and Dominoes. Disable developer overlays and remote content fetching.

Use a runtime bootstrap and a macOS Editor preview menu. Resolve live components and their screen rectangles by identity. Drive the Input System UI module with virtual mouse and keyboard events and an eased visible cursor. Assert each action's result. Do not bypass visible gestures with direct method calls. Keep setup outside recorded footage. Preview solo shots locally and use two standalone players for shared shots.

### 4. Capture and multiplayer

Set Time.captureFramerate to 30 for recorded gameplay. Capture after rendering, release textures promptly and stream frames through a bounded queue to lossless intermediate clips. Monitor disk and encoder health, fail on dropped frames or stalled writes, and retain selected stills for diagnostics. Skip loads until scene, deck and required textures are ready. Record per-role clip frame ranges, action IDs, card network identity, readiness and version in timeline files. Use wall-clock deadlines for waits. Fixed game time alone cannot synchronize transport or real-time input thresholds.

Run two real processes using LAN Host and manual loopback join at 127.0.0.1 off camera. A local coordinator exchanges asynchronous ready and resume messages at connection, table readiness, action start and confirmed replication. Keep Unity updating and pumping network events during waits. Pause both recordings during setup. Capture continuous pre-roll and post-roll around the move, then reconcile the guest drop and host observation by action and card identity. Never block the main thread at a frame barrier.

Align shot starts using shared markers and trim spare handles around continuous footage. Preserve causal order and require the same card on the host zero to five output frames after the guest drop. Reject mismatches, missing events and excessive drift. Retry the shot with fresh players if needed. Never substitute a bot or intermittent screenshots. Fit both 1280×720 recordings side by side on a 1920×1080 canvas with persistent player labels and one shared caption. Exclude addresses, lobby codes and sign-in screens.

### 5. Storyboard and edit

Keep `tools/demo-video/storyboard.json` outside Assets. Define named shots with role, target, expected result, frame timing, captions, capture pauses, timeouts and thumbnail marker. Support moves, clicks, drags, long presses, keys, waits and holds. Reject unknown steps. Separate capture order from edit order so the hook can use a different moment from the multiplayer pass.

| Final time | Shot | English caption |
|---|---|---|
| 0–4 s | Two players exchange cards at a populated table | Your games. Your rules. |
| 4–9 s | Standard Playing Cards, Mahjong, Dominoes | Choose a game or bring your own. |
| 9–19 s | Load a deck, deal, open a hand and drag | Play just like you would at a real table. |
| 19–30 s | Guest plays a card, host sees it and responds | Play together with friends. |
| 30–39 s | Search, add cards and save a deck | Build your own decks. |
| 39–47 s | Explore cards, show Create New and sharing controls without sending anything | Create and share your own games. |
| 47–55 s | Gameplay montage, logo and subtle version | Play free at cgs.gg |

Check claims against current controls, including GamesManagementMenu.CreateNew and Share. Aim for a visual change every 3–6 seconds. Cut major actions to the beat. Review muted at phone size for legibility and unobstructed cards. Use the app's logo and fonts for overlays. Omit chapters for this short cut.

### 6. Composition and failure handling

Use Python standard library wrappers around FFmpeg and ffprobe. Keep the instrumental track in LFS under `tools/demo-video/music/`. Prefer CC0, otherwise CC BY 4.0. Verify commercial synchronization and redistribution rights, provenance and known Content ID claims. Store title, author, source, license, license URL and attribution requirements in music.json. Credit the artist and disclose edits for CC BY. Reject missing or unsupported licenses and tracks shorter than the finished edit. Prefer at least 80 seconds and 90–130 BPM.

Build one final timeline after trims and transition overlaps. Derive duration, thumbnail selection and any timestamps from it. Trim music, fade in and out, normalize in two passes and measure decoded AAC using FFmpeg loudnorm or ebur128. Require −14 LUFS ±1 LU. Verify with ffprobe a 50–80 second 1920×1080 constant 30 fps H.264 High yuv420p fast-start MP4 with stereo AAC at a target 192 kb/s. Check decoded audio covers video within one frame. Use blackdetect and freezedetect on expected motion intervals, excluding intentional holds and fades. Reject black or frozen intervals of one second or more there. Check texture readiness and placeholder status separately. Inspect a contact sheet every three seconds.

Use a parent watchdog with bounded step and process deadlines. On failure stop both roles, report the role, segment, target, last checkpoint and reason in failure.json, save failure.png or the last available frame, log CGS_DEMO_FAILED and exit nonzero. Always upload sanitized diagnostics including player logs and media checks, even when startup fails before any screenshot. Only after all checks pass upload `cgs-demo-v<version>` for 30 days with MP4, 1280×720 thumbnail.png, contact-sheet.png, youtube-description.txt (title, summary, version, link and credits), provenance, demo-poster.webp and demo-video.yml.

### 7. Website and rollback

Generate a Jekyll data template with title, description, final ISO 8601 duration, poster path and placeholders for YouTube ID and actual upload date. After manual upload, complete and validate the template as `docs/_data/demo-video.yml` and copy the matching WebP under `docs/assets/img/`. Use a versioned poster path to avoid stale caches. Keep the current video and poster together until replacement.

Render both watch links and poster dimensions from the data in `docs/index.md`. Read the ID from the validated watch URL before replacing the anchor in `docs/assets/js/site.js`. Construct the privacy-enhanced embed with a fixed YouTube host. Preserve keyboard activation and the no-script link. Render matching VideoObject data with absolute URLs in `docs/_layouts/home.html`. Test with two IDs and reject placeholders. Publish and revert data and poster as one unit.

## Risks / Trade-offs

Software throughput and network timing remain empirical until the trial passes. Separate build and recording jobs cost an artifact transfer but keep credentials away from capture. Event alignment preserves full-motion views without promising identical simulation ticks. Automated checks cannot judge pacing or readability, so retain manual review.

## Migration Plan

Register the workflow first, prove the trial, then enable production generation on develop. Test main before the first compatible release and verify automatic release selection afterward. Review and upload manually. Publish the website update through a separate release PR after preview checks. Registration, merging, upload and deployment remain separate maintainer actions.
