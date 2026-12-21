# Tasks

## 1. Register the manual workflow and validate sources

- [x] 1.1 Add the approved demo_video.yml with manual dispatch only, one optional ref, read-only permissions and independent concurrency. Run actionlint and verify there are no push, PR, release or scheduled triggers.
- [x] 1.2 Implement trusted resolution and capability checks from design section 1. Test main fallback, newest compatible stable release, explicit develop trial, old tags, ambiguous names, arbitrary commits, foreign refs and missing files with fixtures. Confirm rejection precedes any candidate execution or Unity credentials.
- [x] 1.3 Document registration, workflow branch versus source input and protected environment setup in developer-docs/demo-video.md. Verify the registration-only workflow contains no Unity credentials and the documented dispatch appears once registered.
- [x] 1.4 After normal registration on main, verify manual validation from reviewed develop, an incompatible release rejection and a moving-branch fixture that preserves one SHA. Confirm environment restrictions exclude unreviewed workflow branches before enabling builds.

Registration verified after PR #678. Hosted runs [develop](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50746978247) and [v1.174](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50746982269) both rejected unsupported sources as expected. The moving-branch fixture passed. Verified the demo-build environment through the GitHub API. Only main and develop branches are allowed, davidmfinol must approve and administrators cannot bypass review. No environment secrets were created.

## 2. Prove ten seconds of real multiplayer on a hosted runner

- [ ] 2.1 Read the Unity style guide. Add the dedicated build option, release guards, constrained assembly and minimal bootstrap. Test option parsing and guards in EditMode. Build both variants and confirm release players exclude the assembly and ignore demo flags.
- [x] 2.2 Implement isolated per-role profiles before startup, deterministic shuffle injection, fixed names, English and bundled-only preload. Test existing settings, saved decks and concurrent roles with sentinels on success and failure. Repeat a deal and compare card identities.
- [x] 2.3 Add the trial manifest and GameCI build using the reusable Linux workflow as reference. Verify both jobs check out the validated SHA with LFS, the archived player runs after extraction and its version matches the build output.
- [x] 2.4 Implement minimal live target lookup, virtual pointer gestures, fixed-rate capture and bounded intermediate encoding. Verify a real drag and flip on a populated table, correct textures and 300 consecutive frames per ten-second stream.
- [x] 2.5 Implement two LAN players, asynchronous checkpoints and per-role event logs. Test delayed loading, join timeout, lost peer and mismatched card identity. Verify network updates continue during waits and both players terminate on failure.
- [x] 2.6 Produce a labeled side-by-side ten-second trial on develop under Xvfb with Mesa. Compare GLCore and Vulkan. Check 300 frames per view, actual replication within five aligned frames, responsive input, artwork and MP4 playback. If Linux fails, build and test a native Windows player with software rendering.
- [x] 2.7 Record CPU, memory, disk, throughput, solo 1080p sample and projected full-run cost in the developer guide. Verify a backend meets the quality, storage and time targets in design section 2 before proceeding. Scan Unity logs and resolve new warnings.

Local trial progress — The desktop build switch, persistent define guards and Linux profile bootstrap are in place. Six EditMode tests passed. macOS player script compilation included CgsDemo only in the demo variant. [Trial 1](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50753182751) built and launched the extracted Linux demo on GLCore. The solo version check passed and both LAN roles reported the same 1.174.12 version. Vulkan rejected the software device. GLCore showed the same played card in both screenshots but the target identity differed, so the trial correctly failed. [Trial 2](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50833516002) confirmed the same network object, drag and flip on both clients. Both reached finish, but timing drift prevented a continuous trim. Measurements are in the developer guide. Process tests cover delayed readiness, join timeout, lost peer and cleanup. Event fixtures cover wrong identities and the observed drift. Linux CI built without CgsDemo in player assemblies and passed ten startup runs. Release launch with demo flags remains unverified. Linux profile isolation has a process environment fixture. [Trial 3](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50838761270) verified the paired Linux profiles with exactly three bundled games, the same guest card as trial 2, a simultaneous drop and a two-frame flip delay. The MP4 decoded as 300 frames at 1080p30. GLCore fits the time and storage targets documented in the guide. The optional desktop relay is excluded from demo builds after its port warning.

## 3. Complete the director and storyboard

- [ ] 3.1 Implement demo options, storyboard parser, named control registry, gestures, expected results and timeouts. Test invalid options and steps, moved controls, missing targets and single-game exclusion.
- [ ] 3.2 Implement loading pauses, timeline markers, overlay cursor, labels, captions and thumbnail selection. Test slow scene and image loads, frame ranges, repeated deals and a changed caption without recompiling.
- [ ] 3.3 Add the macOS Editor solo preview and local two-player launcher. Document commands and run both with pre-existing personal data. Check isolation after interruption and scan Logs/Editor.log with tools/unity-log-scan/scan_unity_log.py.
- [ ] 3.4 Author the seven shots from design section 5, using only bundled assets. Verify each caption against current source in the guide, including Create New and Share. Confirm no external sharing, addresses or downloads appear.
- [ ] 3.5 Add a PlayMode smoke test covering game selection and table actions without writing footage. Run the DemoStoryboard filter through Unity CLI and verify a missing control fails with the step name.

## 4. Produce the first cut

- [x] 4.1 Select upbeat CC0 music or documented CC BY 4.0 fallback, store it via LFS with music.json and document replacement. Check source rights, duration, Content ID risk and attribution against the original license.
- [x] 4.2 Compose continuous multiplayer shots using shared markers and spare footage. Test delayed events and wrong identities. Verify the host shows the guest's card zero to five frames after the drop with one shared caption and both labels visible.
- [ ] 4.3 Assemble the 55-second edit with beat-aligned cuts, transitions, fades, end card and two-pass normalization. Test overlap arithmetic, short tracks, license failures and CC BY credits with synthetic fixtures. Verify timing against the encoded MP4.
- [ ] 4.4 Review a complete local cut at desktop and phone size with sound on and muted. Check shared play within four seconds, visual changes every 3–6 seconds, readable captions, subtle version and final browser invitation. Record review criteria in the guide.

Local verification — The seven-shot director and production job are implemented. The Unity CLI compiled both player script variants and inspected control callbacks in the source scenes and prefabs. The mixed test edit used synthetic inputs, not a complete live capture. Its 1,650 frames and stereo AAC both lasted 55 seconds and measured −14.14 LUFS. Inspected the end card, 1,280×720 poster and thumbnail, 19-sample contact sheet, description, version, SHA and publication placeholders. Verify live shots and the host response in the production run.

## 5. Validate and package the recording

- [ ] 5.1 Add ffprobe format, frame rate, duration and audio coverage checks plus FFmpeg loudness measurement. Test passing media and fixtures outside 50–80 seconds or −14 ±1 LU, wrong dimensions, frame rate, codec, channel count and truncated audio.
- [ ] 5.2 Check texture readiness, expected motion, black frames and freezes. Test missing artwork, frozen action, black footage and deliberate holds or fades. Verify only defective fixtures fail.
- [ ] 5.3 Add watchdogs, cleanup and sanitized diagnostics. Exercise a broken target using a local fixture, then test a controlled failure on trusted develop without relaxing ref restrictions. Verify both processes exit, logs and available screenshots survive and no video package is published.
- [x] 5.4 Generate the thumbnail, contact sheet, chapter-free description, provenance, WebP poster and Jekyll template. Test dimensions, three-second samples, title, credits, version, SHA, final duration, poster reference and publication placeholders.
- [ ] 5.5 Enable the production manifest and jobs with a 120-minute recording timeout and 30-day package retention. Run actionlint and python3 -m unittest discover -s tools/demo-video -p 'test_*.py'. Dispatch develop, download and inspect all outputs. Verify release jobs are unaffected.
- [ ] 5.6 Document dispatch, troubleshooting, review, music and storyboard edits, manual upload and release selection. Verify the documented main fallback and, once available, a compatible stable release against the downloaded provenance and displayed version.

## 6. Integrate the home page

- [ ] 6.1 Use one Jekyll data record for both anchors, the poster with explicit dimensions, the enhanced player in site.js and VideoObject in the home layout. Preserve the existing publication until replacement. Test two IDs, invalid placeholders and matching server-rendered URLs, dates and duration.
- [ ] 6.2 Document updating and reverting metadata and versioned poster together. Rehearse both directions with a local Jekyll preview. Check actual iframe playback, keyboard activation, disabled-JavaScript navigation, poster freshness and structured data validation.
- [ ] 6.3 Run npm --prefix edge-worker test and Chrome Lighthouse mobile and desktop against main under identical settings. Inspect accessibility findings, investigate regressions, preserve scores of at least 90 where the baseline qualifies and keep reports in Temp or Logs. Check the public agent scan date and request a rescan if stale.

## Workflow follow-up

- Register the manual workflow through a separately authorized develop-to-main merge before the first hosted trial.
- Obtain maintainer review of the finished release recording. Upload to YouTube manually, fill in the ID and actual upload date, and include the matching poster and data in the website release PR.
- After authorized deployment, verify live playback, links, poster, structured data and the public agent scan. Archive after review.
