# Proposal

## Why

The home page demo shows an older CGS interface and takes too long to explain the app. A repeatable recording can show new visitors how to start playing together within seconds and keep footage current across releases.

## What Changes

- Target a 55-second, 1080p30 video that opens with two people sharing a table and ends with an invitation to play free at cgs.gg.
- Drive the current interface through an editable storyboard. Show Standard Playing Cards, Mahjong and Dominoes, dealing and moving cards, deck editing and game creation. Use English captions, a visible pointer and openly licensed instrumental music.
- Capture two real LAN players side by side. Synchronize at gameplay checkpoints, trim loading time and verify replicated moves. Prove ten seconds on a hosted runner before building the full director.
- Add a manual GitHub Actions workflow. Validate the selected revision, build and record from one commit, and check the finished video and audio before offering a download.
- Include a thumbnail, contact sheet, YouTube description with credits, source revision, WebP poster and website metadata template. Keep YouTube upload and site publication manual. Publish and roll back the embedded player, links, metadata and poster together.

## Capabilities

### New Capabilities

- `demo-recording` covers isolated, repeatable capture through the real interface and synchronized multiplayer footage.
- `demo-video-production` covers trusted version selection, composition, diagnostics, quality checks and the downloadable package.
- `homepage-demo-video` covers consistent playback, poster, fallback links and structured data.

### Modified Capabilities

None.

## Impact

- Add an Editor and demo-only director under `Assets/Scripts/Cgs/Demo/`. Extend BuildCgs for dedicated builds and isolate preferences, file storage and shuffle state while preserving ordinary gameplay.
- Add only the approved `.github/workflows/demo_video.yml`. Follow the existing Linux GameCI build pattern and isolate demo concurrency from release jobs.
- Keep capture tools, storyboard and licensed music under `tools/demo-video/`. Document operation in `developer-docs/demo-video.md`.
- Update the Jekyll home page, layout and site JavaScript to use one data record and matching poster. Apply the repository website release checks.
