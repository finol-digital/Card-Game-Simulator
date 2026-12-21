# Card Game Simulator Demo

## Manual dispatch

The workflow validates the source before requesting approval to build a Linux demo player. Select develop explicitly for the ten-second multiplayer trial. It produces test footage only. The full edit, YouTube upload and website publication are still pending.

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

The first run should identify the develop commit and trial mode. The second must reject the old tag. A green validation job identifies a commit and mode only.

## Source contract

The workflow reads all release pages and a full Git ref snapshot. It accepts version tags of the form v1.174 or v1.174.0 with two to four numeric components. Tags must resolve to commits in main history. Branch/tag collisions, drafts, prereleases, raw SHAs and arbitrary refs cannot select a build. Validation inspects committed files without executing code from the selected tree.

A candidate needs tools/demo-video/manifest.json containing exactly `{"schema":1,"mode":"trial"}` or `{"schema":1,"mode":"production"}`. The resolver lists the required regular files in COMMON and PRODUCTION. Add a manifest only alongside working tools. Presence checks establish compatibility, not license validity or media quality. The build checks out the validated commit with LFS. The recording job must use the same revision.

## Approving a build

The `demo-build` environment accepts only workflow runs from the branches `main` and `develop`. It has no tag rules. A stable release tag can still be selected as the source. GitHub requires approval from `davidmfinol`, including for runs they start themselves. Admin bypass is disabled.

1. Check the run's workflow commit and inspect the source SHA in the validation summary. They may differ. Review both revisions, including changes to the workflow, packages and Unity Editor scripts, before granting access.
2. In the Actions run, choose **Review deployments**, select **demo-build**, then approve or reject. Reject unexpected revisions. If the source changes, start a fresh run to validate the new SHA.
3. The approved job verifies its checkout against that SHA before building. The `demo-player` artifact retains the tar archive for one day.

Only the GameCI step in this workflow receives the existing repository secrets `UNITY_EMAIL_PERSONAL`, `UNITY_PASSWORD_PERSONAL` and `UNITY_SERIAL_PERSONAL`. The environment gates this job. Repository secrets remain available to other eligible workflows, and the environment cannot prevent changes that remove the gate. Neither branch currently requires PR review. Keep the approval rule and inspect workflow edits carefully.

## Reviewing the hosted trial

After approval, GameCI builds one Linux desktop player with the temporary `-cgsDemo` option. The recording job uses GLCore with Mesa. It extracts the archive, checks the player version, captures a 30-frame 1080p sample, then starts two 720p players under separate Xvfb displays. The host and guest connect over loopback. They use temporary Linux profiles that are removed on exit.

Download `trial-glcore` from a successful run. Watch the guest drag a card to the shared table and flip it. Check that the same card appears in the host view, that both hands and the board are visible and that neither view shows a dialog or missing artwork. The trial records 330 frames per player and trims to 300 frames, leaving one second of spare footage to align the two views. FFmpeg copies each stream into a lossless Matroska file. The recorder checks sequential frame numbers and dimensions, stops if the queue exceeds 32 frames and retains the last still per player.

The recorder saves a diagnostics archive for seven days. Check the role logs, last frames, step names, version, drop and flip events. Check metrics.json for elapsed time, CPU, peak child memory and intermediate storage. Solo FPS excludes startup. Paired FPS counts simultaneous frames, one from each view. Confirm visual quality and projected time and disk use before choosing a renderer. A failed trial should have diagnostics and no published video.

### Hosted observations

[First trial](https://github.com/finol-digital/Card-Game-Simulator/actions/runs/50753182751) ran on Ubuntu 26.04 with four cores and 15,983 MB RAM. Unity detected Mesa llvmpipe on Vulkan but rejected the forced renderer before loading the menu. GLCore completed the 1080p sample and connected two 720p players at version 1.174.12. The capture step took 72 seconds including setup and shutdown. Both final screenshots show the two of hearts on the table. The guest had targeted the seven of diamonds underneath it, so the identity check correctly withheld the video. This run does not establish flip timing or full recording throughput.

Subsequent trials use GLCore and raycast the dealt cards before the drag. The player starts in its temporary profile so the checkout's development Steam app ID cannot activate Steam.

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
