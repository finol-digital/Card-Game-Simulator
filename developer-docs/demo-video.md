# Card Game Simulator Demo

## Manual dispatch

The workflow validates the source before requesting approval to build a Linux demo player. Until the production workflow reaches main, choose develop for both the workflow and Source. A successful production run creates a downloadable 55-second cut. YouTube upload and website publication are manual.

The maintainer approved changes to `.github/workflows/demo_video.yml` for this project. The repository restriction still applies to other files under `.github`. PR #678 registered the workflow on main. Open **Actions → Card Game Simulator Demo → Run workflow** or check registration with the following command.

```sh
gh workflow view demo_video.yml
```

The **Use workflow from** branch supplies the validation code. Choose reviewed main or develop. The optional **Source** input selects the app revision independently. Choosing develop in the branch selector leaves the default source unchanged.

- Leave Source blank to choose the most recently published compatible stable release, falling back to main.
- Enter main or develop to request that branch explicitly. Only explicit develop can select trial mode.
- Enter an exact published stable version tag such as v1.174 to check that release. This particular tag predates demo support and must fail. Explicit requests never fall back.

Run both checks. If validation fails, open the **validate** job and read the **Validate source without running its code** step log for the rejection reason. Only successful validation writes the selected commit and mode to the run summary.

```sh
gh workflow run demo_video.yml --ref develop -f ref=develop
gh workflow run demo_video.yml --ref develop -f ref=v1.174
```

The first run should identify the develop commit and production mode. The second must reject the old tag. A green validation job identifies a commit and mode only.

## Source contract

The workflow reads all release pages and a full Git ref snapshot. It accepts version tags of the form v1.174 or v1.174.0 with two to four numeric components. Tags must resolve to commits in main history. Branch/tag collisions, drafts, prereleases, raw SHAs and arbitrary refs cannot select a build. Validation inspects committed files without executing code from the selected tree.

A candidate needs tools/demo-video/manifest.json containing exactly `{"schema":1,"mode":"trial"}` or `{"schema":1,"mode":"production"}`. The resolver lists the required regular files in COMMON and PRODUCTION. Add a manifest only alongside working tools. Presence checks establish compatibility, not license validity or media quality. The build checks out the validated commit with LFS. Before Unity runs, the build job packages the recording tools and required media from that checkout. The recording job verifies the archive digest before extracting it. It has no source checkout of its own.

## Approving a build

The `demo-build` environment accepts only workflow runs from the branches `main` and `develop`. It has no tag rules. A stable release tag can still be selected as the source. GitHub requires approval from `davidmfinol`, including for runs they start themselves. Admin bypass is disabled.

1. Check the run's workflow commit and inspect the source SHA in the validation summary. They may differ. Review both revisions, including changes to the workflow, packages and Unity Editor scripts, before granting access.
2. In the Actions run, choose **Review deployments**, select **demo-build**, then approve or reject. Reject unexpected revisions. If the source changes, start a fresh run to validate the new SHA.
3. The approved job verifies its checkout against that SHA before building. The `demo-player` artifact retains both tar archives for one day. Each manual build starts without a shared Unity Library cache so that a selected revision cannot populate the default branch cache.

Only the GameCI step in this workflow receives the existing repository secrets `UNITY_EMAIL_PERSONAL`, `UNITY_PASSWORD_PERSONAL` and `UNITY_SERIAL_PERSONAL`. The environment gates this job. Repository secrets remain available to other eligible workflows, and the environment cannot prevent changes that remove the gate. Neither branch currently requires PR review. Keep the approval rule and inspect workflow edits carefully.

## Check the downloaded recording

Within seven days download the package and its short-lived diagnostics from the **same run**. Use the full source SHA printed by **Validate source without running its code**. The workflow branch may point to another commit, and branches can move while the recording runs. Run this from a trusted checkout with Python, FFmpeg, ffprobe and the GitHub CLI.

```sh
run=YOUR_RUN_ID
sha=APPROVED_SOURCE_SHA
out="Temp/demo-validation/$run"
mkdir -p Temp/demo-validation
mkdir "$out" && gh run download "$run" -D "$out" -p 'demo-diagnostics' -p 'cgs-demo-v*' &&
  python3 -B tools/demo-video/review_demo.py "$out" "$sha"
```

The check compares the SHA, artifact name, description and every recorded player version. It reports the three replication delays after alignment, decodes the MP4 and measures integrated loudness and true peak. The video itself ends without a version number, so rely on this check. Discard a mismatched download and investigate before uploading. The MP4 alone cannot prove which source was approved.

### Verify default release selection

After the production workflow reaches main, choose **main** under **Use workflow from** and leave **Source** empty. While all published releases predate demo support, check that the summary says **production source main** and that its SHA matches main at validation. Approve only after reviewing the selected commit. Download the result and perform the comparison above.

Once a compatible stable version is published, repeat with Source empty. Confirm that the summary names the newest compatible stable release by publication date. Compare the validated SHA to the release tag's commit using `git rev-parse 'TAG^{commit}'` after fetching tags. Compare the recorded version with the release. Use the same download check for an explicit version. A trial or unsupported release cannot satisfy a default request.

## Review and publish

Download `cgs-demo-v<version>` from the run summary within 30 days. Check the version and source SHA in `provenance.json`. Review `contact-sheet.png` and watch `card-game-simulator-demo.mp4` at desktop and phone size, with sound and muted. Confirm the first four seconds show both players, both directions of play are clear, no addresses or loading screens appear, captions leave cards readable, and the last invitation points to cgs.gg. Reject a cut with missing artwork or confusing pacing even if the automated checks pass.

Upload the MP4 manually with `thumbnail.png` and the copy in `youtube-description.txt`. Review YouTube's copyright checks and verify playback before making it public. Use the title on the first line. Keep the credits, version and link in the description. Verify the actual upload time and that embedding is allowed before changing the site.

If a recording fails, open **Record production (GLCore)** and download `demo-diagnostics` within seven days. Look in `failure.json` and the named segment directory for the failing role's step, event files, log and latest screenshot. A failed shot prevents packaging. Independent shots still run to collect all failures in one review cycle. The multiplayer capture retries timing drift once.

Review the cut muted first. At phone width the labels and captions should carry the story even if small controls are hard to read. Look for a new gesture or visual change every 3–6 seconds. At desktop size check the guest drop and flip and the return play on both tables. Check that the final URL stays readable. Listen again for beat timing, abrupt changes, clipping or silence before the end fade.

[First successful production cut](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50874036635) used develop at a683f0b2 and CGS 1.174.17. Recording began at 19:08 UTC and the job finished before 19:16. The 55-second MP4 had 1,650 frames and measured −14.09 LUFS. The guest's two of diamonds landed in both views on the same edited frame. The flip and the host's ace of clubs arrived two frames later on the other table.

### Publish or roll back the website

1. Keep the previous publication commit. The poster is the CGS logo in `docs/assets/img/demo-poster.webp`, so a new recording does not need a new one. To change the picture, replace `tools/demo-video/thumbnail.png`, convert it to WebP under a new name and update `POSTER` in `package_demo.py`.
2. Copy the matching template to `docs/_data/demo-video.yml`. Replace both placeholders with the 11-character YouTube ID and the actual ISO 8601 upload timestamp including the timezone. Keep the quoted strings, measured duration and numeric poster dimensions. For an older package missing dimensions, verify the image and add `poster_width: 1280` and `poster_height: 720`.
3. Run `npm --prefix edge-worker test` and build a local Jekyll preview. Confirm the poster loads, the poster and fallback links reach the correct watch page with JavaScript off, and Space and Enter open the privacy-enhanced iframe with JavaScript on. Play the video and check the title, date, duration, thumbnail, watch URL and embed URL in the rendered VideoObject. Recheck with the previous record, then restore the intended publication.
4. Include the data, and the image if it changed, in the same website release PR. After authorized deployment, check both links, the embedded video and the live structured data. To roll back, restore the previous record in one change. Keep published poster URLs available for cached pages. Repeat the checks.

### Preview in Unity on macOS

For a solo rehearsal, open the project with `unity open . --args "-automated"`. In the Editor choose **CGS → Demo** and a preview shot. Keep the Game view visible. The preview starts in MainMenu and exits Play mode automatically. Stop Play mode early to interrupt. A disposable directory and in-memory preferences keep preview saves separate. The preview writes no footage.

For the paired rehearsal select the macOS build target, then **CGS → Demo → Build macOS preview**. Use the dedicated app, with both windows visible and the pointer out of the way. Give each invocation a new output directory.

```sh
python3 -B tools/demo-video/preview.py Builds/DemoLocal/Preview.app "Temp/demo-validation/pair-$(date +%s)"
```

The launcher checks the demo assembly, runs a host and guest on loopback, and checks both players' events and bundled games. Add `--batch` for an unattended check without visible windows. Metal can stall waiting for window presentation on a locked screen. A 12-second clip takes about two minutes at capture speed. Ctrl-C stops the pair and removes the temporary profiles. Inspect the output's diagnostics directory for logs and markers. Successful macOS previews omit PNGs. Only Linux produces the complete publication package.

Run the smoke tests from the project root with the Editor open.

```sh
unity command test run --mode playmode --async-tests --filter DemoStoryboard --timeout 160
unity command test status --detail failures
unity command test run --mode editor --async-tests --filter DemoBuild
unity command test status --detail failures
python3 tools/unity-log-scan/scan_unity_log.py Logs/Editor.log
```

Wait for each test run to complete before starting the next. The missing-control test expects one error naming `games move MissingControl`. Investigate any other demo errors.

## Editing the demo

Edit `tools/demo-video/storyboard.json` outside Unity. Each capture step gives the action, target, duration in 30 fps frames and expected result. The capture order is independent of the edit. Each clip gives a source, zero-based starting frame and frame count. The seven shots total 1,650 frames. Run the Python tests before dispatching. A new interaction needs a target and result in the director and the matching allowlist in `storyboard.py`.

| Caption | Control or evidence |
| --- | --- |
| Your games. Your rules. | Two real LAN players move and flip a Standard Playing Card |
| Choose a game or bring your own. | MainMenu.SelectPrevious cycles through Standard Playing Cards, Mahjong, Dominoes and Arcmage. GamesManagementMenu.Import supports additional games |
| Play just like you would at a real table. | MainMenu.StartGame, HandDealer.Confirm, CardDrawer.ViewMore and a pointer drag |
| Play together with friends. | Guest drop, flip and host response checked against both network object IDs |
| Build your own decks. | SearchResults filters for 2s, DeckEditor adds two and DeckSaveMenu names the deck Deuces and saves it to the disposable profile |
| Create and share your own games. | CardsExplorer shows Arcmage, a community game. GamesManagementMenu.Show exposes CreateNew with Developer Mode on. The director only points to CreateNew and Share. It sends nothing |
| Play free at cgs.gg | Logo and browser invitation |

The director turns on "always load" for the default deck before each capture, so the table opens without the load prompt.

### Arcmage

The three captures with a `game` add Arcmage to the disposable profile from `tools/demo-video/games`, so they need no download. `browse` leaves the default game selected, so the menu can scroll to Arcmage. It is not in CGS releases. The folder holds 36 cards by one artist, under CC BY-SA 4.0. See its [credits](../tools/demo-video/games/CREDITS.md) before changing the cards, and keep the Arcmage credit in the YouTube description.

### Music

The [OpenGameArt page](https://opengameart.org/content/5-chiptunes-action) and the composer's INFO.txt in the original ZIP both specify CC0. The source is Juhani Junkala's Level 3 WAV, 81.90 seconds, converted with FFmpeg libvorbis quality 7. No claim was reported on the source page when checked. Content ID can still match reused material. Preserve the source and license links for review.

To replace the music, commit the full `music/track.ogg` via LFS with `music/music.json`. Verify commercial use, synchronization and redistribution rights at the source. Supply the measured BPM and enough music for 55 seconds after tempo adjustment to 120 BPM. The renderer accepts CC0 or CC BY 4.0 and generates credits including edits for both. It fades and normalizes in two passes, then checks decoded AAC loudness and true peak. A peak above −1 dBTP triggers one retry with the alternate AAC coder. The final MP4 must also pass. The first hosted cut had a brief +4.38 dBTP transient at 35.88 seconds despite passing integrated loudness. [The next hosted run](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50880517342) produced version 1.174.18 with the peak check enabled. Independent measurements of that download matched the workflow at −14.15 LUFS and −4.10 dBTP.

## Reviewing the hosted trial

After approval, GameCI builds one Linux desktop player with the temporary `-cgsDemo` option. The recording job uses GLCore with Mesa. It extracts the archive, checks the player version, captures a 30-frame 1080p sample, then starts two 720p players under separate Xvfb displays. The host and guest connect over loopback. They use temporary Linux profiles that are removed on exit.

Download `trial-glcore` from a successful run. Watch the guest drag a card to the shared table and flip it. Check that the same card appears in the host view, that both hands and the board are visible and that neither view shows a dialog or missing artwork. The trial records 330 frames per player and trims to 300 frames, leaving one second of spare footage to align the two views. FFmpeg copies each stream into a lossless Matroska file. The recorder checks sequential frame numbers and dimensions, stops if the queue exceeds 32 frames and retains the last still per player.

The recorder saves a diagnostics archive for seven days. Check the role logs, last frames, step names, version, drop and flip events. Check metrics.json for elapsed time, CPU, peak child memory and intermediate storage. Solo FPS excludes startup. Paired FPS counts simultaneous frames, one from each view. Confirm visual quality and projected time and disk use before choosing a renderer. A failed trial should have diagnostics and no published video.

For the historical trial runs, download both artifacts into a new directory and check the encoded frame count, versions, aligned event timing and recording budget.

```sh
run=YOUR_RUN_ID
out="Temp/demo-validation/$run"
gh run download "$run" -p 'trial-*' -D "$out"
python3 tools/demo-video/review_trial.py "$out/trial-diagnostics-glcore" "$out/trial-glcore/trial.mp4"
```

The estimate uses 40 seconds of solo shots and 15 seconds of paired shots, plus one extra second per shot for trimming. Paired FPS and bytes already include both players. Compare projected PNG payload with available temporary space. Allow additional time and space for setup, scene changes, container overhead, encoding, retries and verification. The 45-minute target applies to recording. The full job must fit in 120 minutes.

### Hosted observations

[First trial](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50753182751) ran on Ubuntu 26.04 with four cores and 15,983 MB RAM. Unity detected Mesa llvmpipe on Vulkan but rejected the forced renderer before loading the menu. GLCore completed the 1080p sample and connected two 720p players at version 1.174.12. The capture step took 72 seconds including setup and shutdown. Both final screenshots show the two of hearts on the table. The guest had targeted the seven of diamonds underneath it, so the identity check correctly withheld the video. This run does not establish flip timing or full recording throughput.

Subsequent trials use GLCore and raycast the dealt cards before the drag. The player starts in its temporary profile so the checkout's development Steam app ID cannot activate Steam.

[Second trial](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50833516002) ran version 1.174.14. Both views recorded 330 frames and confirmed the same two of diamonds, network object 4. Guest drop and flip appeared at frames 102 and 190, host at 101 and 197. No continuous trim could keep both host events zero to five frames after the guest. The recorder rejected the edit.

| GLCore measurement | Result |
| --- | --- |
| 30 solo frames at 1080p | 3.12 fps, 14.10 s including startup |
| 330 paired frames at 720p per player | 4.60 pairs/s, 71.69 s |
| CPU time through capture | 303.61 CPU seconds |
| Largest child peak RSS | 685,520 KiB |
| Lossless intermediates | 775,995,295 bytes |
| Estimated full capture with handles at those rates | 543 s, 3,802,960,493 PNG bytes |

The next trial caps both players at three wall-clock frames per second and slows a leading player to two until its peer catches up. Playback remains 30 fps. No player waits for a frame acknowledgment. Only an alignment failure retries once with fresh players. Inspect `first-attempt` inside the diagnostics archive when a retry occurs. Check the updated measurements before accepting this renderer.

[Third trial](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50838761270) passed on the first attempt at 1.174.15. GLCore produced 300 consecutive frames per view. The two of diamonds repeated from the second run, both views showed the drop at frame 100 and the guest and host flips appeared at frames 189 and 191. Review confirmed the actual drag, artwork, face change, labels and caption. GLCore is the selected backend.

The 1080p solo sample ran at 3.01 fps. Paired 720p capture ran at 2.99 pairs/s over 110.39 seconds. Capture used 328.74 CPU seconds, a largest child RSS of 686,116 KiB and 775,793,755 intermediate bytes. The projected 620 seconds and 3.80 GB of frames fit the 45-minute capture goal. The full job allows 120 minutes for setup, retries, editing and verification. The guest logged a desktop link relay port collision. Demo builds now skip that optional desktop integration.

## Local verification

Run from a full clone with current origin branches and tags, Python 3.9 or newer, actionlint and an authenticated GitHub CLI. The unit tests use disposable repositories and require no network.

```sh
actionlint .github/workflows/demo_video.yml
python3 -B -m unittest discover -s tools/demo-video -p 'test_*.py'
mkdir -p Temp/demo-validation
gh api --paginate --slurp 'repos/finol-digital/Card-Game-Simulator/releases?per_page=100' > Temp/demo-validation/releases.json
DEMO_REF=v1.174 python3 tools/demo-video/resolve.py < Temp/demo-validation/releases.json
```

The final command should exit nonzero with an unsupported-source message. If GitHub cannot find the workflow, check that it has reached main. If validation rejects a newer source, check its committed manifest and required files, release status and ancestry before attempting a build.
