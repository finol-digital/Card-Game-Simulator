# AGENTS.md

This file contains guidelines and commands for agentic coding agents working on the Card Game Simulator (CGS) repository.

## Project Overview

Card Game Simulator (CGS) is a Unity-based digital platform for playing card games on a virtual tabletop. The project uses C# with Unity Engine and follows specific coding conventions.

**Tech Stack:**
- Unity 6.7
- C# (.NET Standard)
- Unity UI System (uGUI)
- Unity Netcode for GameObjects (multiplayer)
- Newtonsoft.Json for JSON handling
- NUnit for testing

**Key Directories:**
- `Assets/Scripts/Cgs/` - Main logic for CGS
- `Assets/Scripts/UnityExtensionMethods/` - Unity utilities
- `Assets/Scripts/FinolDigital.Cgs.Json.Unity/` - Implementation of `FinolDigital.Cgs.Json` for Unity
- `Assets/Tests/PlayMode/` - Unit tests
- `docs/` - Public GitHub Pages website for `www.cardgamesimulator.com`
- `developer-docs/` - Internal development, debugging, and reproduction guides
- `edge-worker/` - Cloudflare Worker source and tests for optional website HTTP behavior

## Website and Developer Documentation

- `.github/workflows/pages.yml` publishes the `docs/` directory from `main` to GitHub Pages at `https://www.cardgamesimulator.com/`. Treat changes anywhere under `docs/` as public website changes, including Markdown files, game definitions, layouts, and assets. See [the website hosting guide](developer-docs/website-hosting.md) for Cloudflare, certificates, and the daily health check.
- Keep internal debugging guides, investigation notes, test reports, and contributor instructions outside `docs/`. Use `developer-docs/` for development guides, retain existing design records under `openspec/`, and keep generated test output in ignored `Logs/` or `Temp/` directories.
- Put repository instructions in this root `AGENTS.md`; do not add agent instruction files to the public website directory. `docs/llms.txt` is intentionally public guidance about using CGS, not internal repository instructions.
- `docs/CNAME` defines the custom domain, `docs/_config.yml` configures Jekyll, and `docs/_layouts/` contains website templates. Preserve the domain and existing public routes unless the user requests a change; account for existing links when changing page URLs.
- Keep website URLs and Jekyll asset links relative to the published site, not to the repository root. Do not link public pages to internal development guides.
- Validate website and Worker changes with `npm --prefix edge-worker test`. These source and HTTP-behavior tests do not replace a Jekyll build or a browser check of changed pages. For website layout changes, inspect the rendered pages in a local Jekyll preview before publishing.
- For website release PRs, run Google Chrome Lighthouse on the local Jekyll preview in mobile and desktop modes. Compare performance, accessibility, best practices, and SEO with `main` under the same settings; investigate meaningful regressions and keep scores of 90 or higher where the baseline meets that threshold. Review individual accessibility findings even when the category scores 100. Keep reports in ignored `Temp/` or `Logs/` directories.
- Check the public report at `https://is-agentic.com/scan/www.cardgamesimulator.com` and its scan date; request a rescan when it is stale. Preserve crawler access, server-rendered content, structured data, `llms.txt`, Markdown responses, recoverable 404s, and HTTP redirects. A public scan evaluates the deployed site, so it cannot verify an unmerged local redesign; recheck after an authorized deployment and do not deploy just to obtain a score.
- GitHub Pages and the Worker are separate deployment concerns. Do not assume the Worker in `edge-worker/` is deployed merely because its source or route configuration exists. Follow `edge-worker/README.md` for an explicitly requested deployment; run `npm --prefix edge-worker run verify:deployed` afterward to check the live behavior.

## Build/Test Commands

Builds and tests run through the [Unity CLI](https://docs.unity.com/en-us/unity-cli) (experimental) with the [Unity Pipeline package](https://docs.unity.com/en-us/unity-production-pipeline/local-tools-cli/unity-pipeline-package), which lets the CLI control a running Unity Editor.

**One-time setup:**
```bash
# Install the Unity CLI (macOS/Linux), then verify with `unity --version`
curl -fsSL https://public-cdn.cloud.unity3d.com/hub/prod/cli/install.sh | UNITY_CLI_CHANNEL=beta bash
```
```powershell
# Install the Unity CLI (Windows PowerShell), then verify with `unity --version`
$env:UNITY_CLI_CHANNEL = "beta"; irm https://public-cdn.cloud.unity3d.com/hub/prod/cli/install.ps1 | iex
```
```bash
unity install <version>     # Install the Editor version this project uses (see ProjectSettings/ProjectVersion.txt)
```

### Unity Editor Commands
 - `unity open . --args "-automated"` - Open this project in the correct Editor version (the Editor must be running for `unity command` to work)
 - `unity command <name>` - Send a command to the running Editor; auto-discovers the project from the current directory (or pass `--project-path=<path>`)
 - `unity command "build.target list"` - List known build targets
 - `unity command "build run" --target StandaloneWindows64 --output-path Builds/Windows --confirm` - Start an async Windows Player build
 - `unity command "build status"` - Poll the status/report of the current build
 - `unity command "script recompile"` - Force a script recompile (poll with `unity command "script recompile_status"`)

### Testing Commands
 - `unity command "test list" --mode playmode` - List available tests without running them (`--mode all|editor|playmode`)
 - `unity command "test run" --mode playmode --async-tests` - Start tests without blocking; poll with `unity command "test status"`
 - `unity command "test run" --mode playmode --async-tests --filter <pattern>` - Run tests matching a case-insensitive partial name match (`--filter-type testName|assembly|category`)
 - `unity command "test cancel"` - Cancel running tests
 - Default test timeout is 600 seconds; override with `--timeout <seconds>`

### Website Checks
 - `python3 tools/site-health/site_health.py check-site` - Check the live website over HTTPS
 - `python3 -m unittest discover -s tools/site-health -p 'test_*.py'` - Test the website health check

### Editor Log Checks
 - `python3 tools/unity-log-scan/scan_unity_log.py Logs/Editor.log` - Report Editor warnings and errors not on `tools/unity-log-scan/allowlist.txt` (exits 1 if any)
 - `python3 -m unittest discover -s tools/unity-log-scan -p 'test_*.py'` - Test the log scanner

## Code Style Guidelines

Read [the Unity C# style guide](developer-docs/unity-csharp-style-guide.md) before changing `Assets/Scripts`. It documents the existing patterns and the migration rules for humans and AI agents.

- For new or deliberately migrated Inspector-only fields, use `[SerializeField] Type camelCaseName;` (implicitly private), preserving serialized names, types, and attributes. Check callers before reducing access.
- Use `protected` Unity lifecycle methods on inheritable components. Preserve framework-required access and override/base-call contracts; use private callbacks in sealed classes unless overriding a base member. Do not make every callback virtual automatically.
- Migrate existing code in focused batches; do not include unrelated repository-wide style rewrites in behavior fixes.

### File Headers
All C# files must start with the MPL 2.0 license header:
```csharp
/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */
```

### Error Handling
- Use descriptive constant strings for error messages (see `CardGameManager.cs`)
- Log errors with `Debug.LogError()` for critical issues
- Use try-catch blocks for file operations and network requests
- Validate inputs at method entry points

### Unity-Specific Guidelines
- Use `using` statements for disposable Unity objects (UnityWebRequest, etc.)
- Keep the Editor log free of warnings. After changing assets, settings, packages, or the Unity version, scan the log with `python3 tools/unity-log-scan/scan_unity_log.py Logs/Editor.log` and fix what it reports. Follow [the Unity upgrade guide](developer-docs/unity-upgrades.md) for Editor and package upgrades.
- `Assets/Default.ruleset` makes obsolete-API use (CS0618, CS0612) and unserializable fields (UAC1001) compile errors in project code. Replace the obsolete API rather than suppressing the error. Do not use `Assets/csc.rsp` for this: it also applies to package code, and packages that use obsolete APIs then break player builds.
- Do not import whole package samples into `Assets/`; copy only the files the project uses, so later package versions cannot cause GUID conflicts.

### Performance Guidelines
- Avoid expensive operations in Update() methods
- Optimize UI updates with dirty flags
- Use Unity's Profiler for performance analysis

### Multiplayer Guidelines
- Use Unity Netcode for GameObjects
- Test multiplayer functionality thoroughly

### Testing Guidelines
- Tests are in `Assets/Tests/PlayMode/` namespace `Tests.PlayMode`
- Mock Unity services when needed
- CI measures code coverage of the first-party assemblies in `COVERAGE_OPTIONS` (`.github/workflows/main.yml`). Add new assemblies there if the patterns don't match them. The `Unit Tests` job uploads a `code-coverage` artifact (open `Report/index.html`), and `Quality Check` sends the results to SonarQube.
- `Quality Check` fails on any Rider warning in `Assets/Scripts` or `Assets/Tests`. Run the same check locally with `python3 tools/ci/rider_inspections.py` (needs the .NET 10 SDK and the solution generated by Unity). Fix warnings instead of suppressing them. For a false positive, use `// ReSharper disable once` with a reason, or `.editorconfig` when a rule doesn't suit a whole folder. Rider only sees code for the current Editor platform, so before removing an "unused" import or member, check the other platforms' `#if` blocks.

## Pull Request Policy

All pull requests must follow these rules exactly:

1. **Branch and merge method**: Open all PRs from this repository's `develop` branch to `main`. Integrate feature work into `develop` before opening a PR; keep `develop` current with `main` and all integrated feature history. Merge PRs with a merge commit, never squash or rebase, so Git-based build versions retain their history. Creating a PR does not authorize merging or deploying it.
2. **Description length**: The PR description must be under 500 characters.
3. **Audience**: Descriptions are used as release notes for end users. Write in simple, plain language — not developer jargon.
4. **Format**: Use exactly this format, replacing the placeholder bullets with meaningful, user-facing changes. Remove any placeholder text before submitting and do not include "Generated with Claude Code":

```markdown
## What's Changed
- First user-facing change
- Second user-facing change
```

5. **Monitor**: After creating a pull request, monitor its status checks (e.g. `gh pr checks <number> --watch`) until they all pass. Also check review comments, verify each finding against the current code, and address valid issues. If any check fails (unit tests, SonarQube Quality Gate, security checks, etc.), investigate the failure, fix the underlying issues, and push the fixes to the PR branch. Repeat until all checks pass and no valid review findings remain unaddressed.
6. **Protected files**: Never modify files in the `.github` folder. If fixing a failing check would require changing anything in `.github` (workflows, actions configuration, etc.), stop and notify the maintainer instead of making the change.

## Resources
- Unity Documentation: https://docs.unity3d.com/
- Unity CLI: https://docs.unity.com/en-us/unity-cli
- Unity Pipeline package: https://docs.unity.com/en-us/unity-production-pipeline/local-tools-cli/unity-pipeline-package
- Unity Netcode: https://docs-multiplayer.unity3d.com/
- NUnit Documentation: https://nunit.org/
- Project Wiki: https://github.com/finol-digital/Card-Game-Simulator/wiki
