# Card Game Simulator Demo

## Registration stage

The manual workflow currently validates a source revision only. It cannot build a player, record footage, upload to YouTube or change the website. It needs no Unity credentials. Until a compatible source exists, an unsupported-source failure is expected.

The maintainer approved adding `.github/workflows/demo_video.yml` for this change. The repository restriction still applies to other files under `.github`. Keep the approved workflow, resolver and tests together in the develop-to-main registration PR.

GitHub registers a manually dispatched workflow when its file reaches the default branch. After an authorized merge, check **Actions → Card Game Simulator Demo → Run workflow**. Confirm the workflow is registered with the following command.

```sh
gh workflow view demo_video.yml
```

The **Use workflow from** branch supplies the validation code. Choose reviewed main or develop. The optional **Source** input selects the app revision independently. Choosing develop in the branch selector leaves the default source unchanged.

- Leave Source blank to choose the most recently published compatible stable release, falling back to main.
- Enter main or develop to request that branch explicitly. Only explicit develop can select trial mode.
- Enter an exact published stable version tag such as v1.174 to check that release. This particular tag predates demo support and must fail. Explicit requests never fall back.

After registration, run both checks. If validation fails, open the **validate** job and read the **Validate source without running its code** step log for the rejection reason. Only successful validation writes the selected commit and mode to the run summary.

```sh
gh workflow run demo_video.yml --ref develop -f ref=develop
gh workflow run demo_video.yml --ref develop -f ref=v1.174
```

Before the trial lands, both runs should reject the source. After the trial lands, the first should identify the develop commit and trial mode. The second must still reject the old tag. A green validation job identifies a commit and mode only.

## Source contract

The workflow reads all release pages and a full Git ref snapshot. It accepts version tags of the form v1.174 or v1.174.0 with two to four numeric components. Tags must resolve to commits in main history. Branch/tag collisions, drafts, prereleases, raw SHAs and arbitrary refs cannot select a build. Validation inspects committed files without executing code from the selected tree.

A candidate needs tools/demo-video/manifest.json containing exactly `{"schema":1,"mode":"trial"}` or `{"schema":1,"mode":"production"}`. The resolver lists the required regular files in COMMON and PRODUCTION. Add a manifest only alongside working tools. Presence checks establish compatibility, not license validity or media quality. Future build and record jobs must both consume the SHA output of validate and fetch LFS content at that revision.

## Before enabling builds

Create a dedicated demo build environment under repository settings. Restrict deployments to selected **branches** main and develop, with no tag rules. Verify both branches have review protections, restrict environment administration and require a reviewer if available. Use environment-scoped credentials with dedicated names for the future build step. Do not expose Unity credentials to validation, tests or recording. Leave existing release credentials and workflows alone.

Verify the branch rules in the environment settings before connecting credentials. Check that only reviewed main and develop workflow revisions can enter the environment. Source selection and deployment restrictions are independent. Never relax the environment rules to test a feature branch.

## Local verification

Run from a full clone with current origin branches and tags, Python 3.9 or newer, actionlint and an authenticated GitHub CLI. The unit tests use disposable repositories and require no network.

```sh
actionlint .github/workflows/demo_video.yml
python3 -B -m unittest discover -s tools/demo-video -p test_resolve.py
mkdir -p Temp/demo-validation
gh api --paginate --slurp 'repos/finol-digital/Card-Game-Simulator/releases?per_page=100' > Temp/demo-validation/releases.json
DEMO_REF=v1.174 python3 tools/demo-video/resolve.py < Temp/demo-validation/releases.json
```

The final command should exit nonzero with an unsupported-source message. If GitHub cannot find the workflow, check that it has reached main. If validation rejects a newer source, check its committed manifest and required files, release status and ancestry before attempting a build.
