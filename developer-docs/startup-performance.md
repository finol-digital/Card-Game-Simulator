# Startup Performance

How to measure CGS startup against its budgets. The plan and requirements are in
`openspec/changes/optimize-startup-performance/` (design D1 and D1a; the `startup-benchmarking` spec).

## Budgets

Judged at the 95th percentile over at least 30 runs, on launches with existing saved data, with Start Game chosen as
soon as the Main Menu is interactive (benchmark delay 0):

| Interval | Budget |
|---|---|
| Launch action → Main Menu interactive | 500 ms |
| Start Game → first successful card action | 500 ms |
| Launch action → first successful card action | 1000 ms |
| Single frame between Start Game and the first card action | 100 ms |

First install, resume from background, web first visit, and web repeat visit are reported separately against their
own budgets (to be set from the baselines below). A device whose minimal reference build alone misses a budget gets
an explicit maintainer-approved exception, stated relative to the reference build.

## Reference devices and builds

All measurements use the builds produced by the develop → main PR run of `main.yml`. PR builds run when that PR is
opened, and on later pushes to `develop` that touch `Assets`, `Packages`, or `ProjectSettings` while it is open.

| Device | Build | Where to get it | Harness |
|---|---|---|---|
| Lenovo IdeaPad Y510P (Ubuntu) | `cgs-StandaloneLinux64` | Artifacts of the PR's "Test, Build, and Deploy with GameCI" run | `desktop_benchmark.py --player` |
| Samsung Galaxy Z Flip 3 | Google Play beta track | Play Store (beta tester) | `android_benchmark.py` |
| iPhone 11 | TestFlight | TestFlight | `ios_video_benchmark.py` (video) |
| Steam Deck | Steam `prerelease` branch | Steam > Properties > Betas | `desktop_benchmark.py --steam` and `--player` |
| Google Pixel 10 Pro Fold | Google Play beta track | Play Store (beta tester) | `android_benchmark.py` (record the posture) |
| iPad (6th generation) | TestFlight | TestFlight | `ios_video_benchmark.py` (video) |
| Mac mini (M1) | `cgs-StandaloneOSX` (`Card Game Simulator.app`); optionally Steam `prerelease` | Artifacts of the PR's run; Steam > Properties > Betas | `desktop_benchmark.py --player` (optionally `--steam`) |
| Microsoft Surface Laptop Studio | `cgs-StandaloneWindows64`; optionally Steam `prerelease` | Artifacts of the PR's run; Steam > Properties > Betas | `desktop_benchmark.py --player` (optionally `--steam`) |
| Web (laptop and Z Flip 3 browsers) | Firebase `preview` channel | URL in the PR's Firebase deploy step | `web_benchmark.mjs` |

Record each device's details here before using its results:

| Device | OS | CPU | GPU | RAM | Disk | Meets Unity 6.6 player requirements? |
|---|---|---|---|---|---|---|
| Lenovo IdeaPad Y510P | Ubuntu 26.04.1 LTS, GNOME on Wayland | Intel Core i7-4700MQ (4 cores, 8 threads, 2.4–3.4 GHz) | NVIDIA GeForce GT 750M with the open-source nouveau driver (OpenGL 4.3, Mesa 26.0.8) | 8 GB (7.2 GB usable) | SSD (Kingston A400, 240 GB) | Partly. The CPU and OpenGL 4.3 meet the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements); Ubuntu 26.04 (supported: 22.04 and 24.04) and the nouveau driver (supported: NVIDIA's proprietary driver) are outside them |
| Galaxy Z Flip 3 (SM-F711U1) | Android 15, One UI 7.0 (AP3A.240905.015.A2.F711U1UESIKZH2) | Snapdragon 888 | Adreno 660 (OpenGL ES 3.2, Vulkan); 120 Hz display | 8 GB | UFS, 256 GB | Yes. Android 15 on ARM64 with OpenGL ES 3.2 and Vulkan meets the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements) |
| iPhone 11 (iPhone12,1) | iOS 27.2.1 (24B156) | Apple A13 Bionic (2 performance and 4 efficiency cores) | Apple 4-core GPU (Metal); 828 × 1792 display at 60 Hz | 4 GB | NAND flash, 64 GB | Yes. iOS on ARM64 with Metal meets the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements) |
| Steam Deck (LCD, "Jupiter") | SteamOS 3.8.28; Desktop Mode (KDE Plasma on Wayland) for these measurements | AMD Custom APU 0405 (Zen 2, 4 cores, 8 threads) | AMD Custom GPU 0405 (RDNA 2) with Mesa radeonsi; the player used OpenGL 4.6 | 16 GB (14 GiB usable) | SSD (NVMe, Transcend TS256GMTE352T, 256 GB) | Partly. The CPU, GPU, and AMD Mesa driver meet the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements); SteamOS and KDE Plasma are not listed (supported: Ubuntu 22.04 and 24.04 with GNOME) |
| Pixel 10 Pro Fold ("rango") | Android 17 (CP3A.261005.005, security patch 2026-10-05) | Google Tensor G5 | PowerVR D-Series DXT-48-1536 (OpenGL ES 3.2, Vulkan); inner display 2076 × 2152 at 120 Hz | 16 GB | UFS, 256 GB | Yes. Android on ARM64 with OpenGL ES 3.2 and Vulkan meets the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements) |
| iPad (6th generation) (iPad7,5) | iPadOS 17.7.11 (21H461) | Apple A10 Fusion (2 performance and 2 efficiency cores) | Apple A10 GPU (Metal); 1536 × 2048 display at 60 Hz | 2 GB | NAND flash, 32 GB | Yes. iPadOS on ARM64 with Metal meets the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements) |
| Mac mini (M1, Macmini9,1) | macOS 27.0 (26A428) | Apple M1 (4 performance and 4 efficiency cores) | Apple M1, 8 GPU cores (Metal 4); 1920 × 1080 display at 100 Hz | 8 GB | SSD (Apple AP0256Q, 256 GB) | Yes. Apple silicon with Metal meets the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements) |
| Surface Laptop Studio | Windows 11 Home (10.0.26300) | Intel Core i7-11370H (4 cores, 8 threads, 3.3–4.8 GHz) | Intel Iris Xe and NVIDIA GeForce RTX 3050 Ti Laptop GPU (switchable; the player used the NVIDIA GPU, per the `Renderer` line in its `Player.log`) | 16 GB | SSD (Samsung MZ9LQ512HALU, 512 GB) | Yes. Windows 11 x64 and DirectX 12-capable GPUs meet the [Unity 6.6 system requirements](https://docs.unity.com/en-us/engine/6000.6/manual/get-started/install-and-upgrade/getting-started-installing-unity/system-requirements) |

## What the app records

Every build records these in-app milestones, in milliseconds from the first managed startup callback ("elapsed
zero"): `engineReady`, `firstSceneLoaded`, `firstFrameDrawn`, `localizationReady`, `mainMenuInteractive`,
`startGameChosen`, `playSceneLoaded`, `tablePlayable`, `firstCardAction`.

The app writes two log lines prefixed `[CgsStartup]`:

- **Launch summary**: when the Main Menu becomes interactive, or after 30 s.
- **Play summary**: after the session's first card action succeeds or fails, or 60 s after Start Game.
  `tablePlayable` counts only when that action succeeded; otherwise it appears as `diagnostics.tableReadyMs`.
  Its `frames` field times every frame from Start Game until the summary is written: `count`, `longestMs`, and
  `over100Ms` (the frames longer than the 100 ms budget). Frames before Start Game do not count.

Each summary carries the clock anchors that are exact on that platform:

- `zeroMonotonicNs`: elapsed zero on the OS monotonic clock, used by the desktop harness.
- `processStartOffsetMs`: process start (Android) or navigation start (web) to elapsed zero.
- `launchRequestOffsetMs`: harness launch request to elapsed zero, from a valid run file.

Anything that cannot be converted exactly is `null`. Android also calls `reportFullyDrawn()` when the Main Menu
becomes interactive. Resuming from the background logs a `resume` line with its monotonic time.

The launch summary's `localization` field says whether the startup language was `ready`, had `failed`, or was still
`pending` when the summary was written. Because the language can arrive after that, a separate `localization`
line records its outcome and `elapsedMs` when it does. `localizationReady` is `null` when the language failed or was
still loading.

## Startup language

The first Main Menu after launch shows the startup language (from `-language=`, the saved choice, or the device
language) without showing English first:

- If the startup language is English, the menu shows at once, because it is authored in English.
- Otherwise the menu stays hidden, and ignores input, until the language's text and fonts are ready, then shows on
  the next frame.
- The wait is at most 500 ms from the menu's first frame (`MainMenu.DefaultStartupLanguageWaitSeconds`). After
  that, the menu shows in readable English and is usable, logs the warning `MainMenu: the startup language was not
  ready after 500 ms`, and switches to the language in place when it arrives.
- If localization fails, the menu shows in English straight away, and CGS logs `CGS localization initialization
  failed`.

Measured on the Lenovo IdeaPad Y510P (2026-11-23, local Mono build, `-batchmode` because the screen was locked, 5
launches per language), the language was ready this long after the menu's first frame:

| Language | Median | Range |
|---|---|---|
| English | 272 ms | 269–357 ms |
| Japanese | 243 ms | 242–260 ms |
| Korean | 308 ms | 308–323 ms |
| Simplified Chinese | 310 ms | 298–323 ms |

The bound is about 1.5 times the slowest of these, so a normal non-English launch on the slowest reference desktop
waits for its language rather than flashing English. With the wait in place (same laptop and method), the menu
became interactive a median of 281 ms (Japanese) to 374 ms (Korean, Simplified Chinese) after its first frame,
shown in the startup language, and no launch reached the bound. English launches do not wait. Most of the wait is
localization starting up rather than the CJK fonts, since English takes nearly as long to load. Re-check the
bound against the reference devices when their baselines are next measured.

## Benchmark mode

Benchmark mode waits for the Main Menu, which CGS opens directly, and declines a first-launch welcome
prompt. It then chooses Start Game for Standard Playing Cards, accepts its start decks, and
confirms the starting-hand dealer, which is the first card action. Finally it delivers a JSON result.

**Saved data:**
- It never saves the game selection or the welcome flag.
- It ignores deep-link game URLs.
- If the saved game is not Standard Playing Cards, the run selects it without saving and is flagged `gameSwitched`; such runs are not budget results.

**Starting it:**
- Desktop or Steam: `-cgsBenchmark`, plus `-cgsRunFile=`, `-cgsResultFile=`, `-cgsRun=`, `-cgsStartDelayMs=`, and `-cgsBenchmarkGame=` as needed.
- Mobile or web: a launch link or URL query such as `cardgamesim://main?benchmark=1&run=7&delay=0`, or `?benchmark=1` on the web page.
- A benchmark link that arrives while CGS is already running is ignored.
- Single-game web builds (`CGS_SINGLEGAME`) do not support benchmark mode.

**Markers:** benchmark mode draws markers for video, each labelled with the run number:

| Marker | Corner | Colour |
|---|---|---|
| Menu interactive | Top-left | Green |
| Start Game dispatched | Top-right | Blue |
| First card action succeeded | Bottom-left | Yellow |
| Failed | Bottom-right | Red |

Start Game is dispatched only after the frame with the menu marker has been presented.

**Results:**

| Platform | Where the result goes | Who ends the run |
|---|---|---|
| Desktop | Result file and log | The player exits with status 0 (ok) or 1 (failed) |
| Android | Logcat line `[CgsBenchmark] {...}` and `files/benchmark/run-<id>.json` | The harness |
| iOS | `os_log` line (Console or `log stream` on a Mac), `Documents/benchmark/run-<id>.json` in the app's container, and an on-screen panel: tap it to share the JSON | The tester or the harness closes the app |
| Web | `window.cgsBenchmarkResult` and a console line | The harness |

## Frame times

Task 9.3 checks the frame budget with cold caches, because first-use rendering (shader compilation and pipeline
creation) is slowest then. Each benchmark result names its graphics backend in `graphics`. Run one 30-run set per
backend the reference devices use, with Start Game chosen at once (the default delay of 0):

| Backend | Device | Cold caches |
|---|---|---|
| OpenGL | Lenovo IdeaPad Y510P, Steam Deck | `first_install.py` |
| Direct3D 11 or 12 | Surface Laptop Studio | `first_install.py` |
| Metal | Mac mini, iPhone 11, iPad | `first_install.py` on the Mac mini; on iOS, the first launch after installing |
| Vulkan or OpenGL ES | Galaxy Z Flip 3, Pixel 10 Pro Fold | `android_benchmark.py --clear-data` |
| WebGL | Web | `web_benchmark.mjs --mode first` |

A first install clears CGS's own data, but the GPU driver may keep its own shader cache elsewhere, so a later set can
be warmer than the first; report the first set on a device. If a run's `longestFrameMs` is over 100 ms, the play summary's `frames.over100Ms` says how many
frames missed; a CPU profile of a local build shows whether first-use rendering caused them, which design D11's
warmup would address.

## Harnesses

The scripts are in `tools/startup-benchmark/` and need Python 3.9 or later (3.10 or later on Windows). Each prints
the median, p95, failure count, and pass/fail per interval. `longestFrameMs` is each run's longest frame between
Start Game and the first card action, from the play summary's `frames`, judged against the 100 ms frame budget; it is
empty for builds from before it was recorded (1.171.154 and earlier). Runs flagged `gameSwitched`, with a start delay, or with
a run-file error are excluded from budget statistics.

Keep the screen on and unlocked for the whole set. When a screen blanks or locks, the compositor slows hidden
windows to about one frame per second, so on GNOME a set run unattended shows frames of about 1000 ms from Start Game
on. Turn off screen blanking for the set, for example on GNOME by running the harness under
`gnome-session-inhibit --inhibit idle`, and check that `longestFrameMs` is not about 1000 ms.

### Desktop (Lenovo IdeaPad Y510P, Linux, Steam Deck direct)

```bash
python3 tools/startup-benchmark/desktop_benchmark.py --player "/path/to/Card Game Simulator.x86_64" \
  --build <Application.version> --runs 30 --csv lenovo-direct.csv
```

On Windows, use `py` and the `.exe`. The harness writes `~/cgs-bench/run.json` with the monotonic time taken just
before launching. `launchToMenuMs` is `launchRequestOffsetMs + mainMenuInteractive` on one clock.

For the first-install condition, run `first_install.py` with the same arguments (Windows and Linux):

```bash
python3 tools/startup-benchmark/first_install.py --player "/path/to/Card Game Simulator.x86_64" \
  --build <Application.version> --runs 30 --csv lenovo-first-install.csv
```

Every run starts with no CGS data or settings. On Linux each run gets an empty `XDG_CONFIG_HOME`, so your own data
is not touched. On Windows your CGS data folder (`AppData\LocalLow`), cache folder (`%TEMP%`), and registry settings
are set aside before the first run and put back when the runs end, even after a failure or Ctrl+C; the settings are
also exported to `~/cgs-bench/cgs-settings-backup.reg`. If the script is stopped before it can put them back (for
example, by a power loss), run it again with `--restore`.

### Mac mini (M1)

Unzip the `cgs-StandaloneOSX` artifact, clear its quarantine so Gatekeeper checks are not timed, then run the
desktop harness against the executable inside the app bundle:

```bash
xattr -dr com.apple.quarantine "Card Game Simulator.app"
C=~/Library/Containers/com.finoldigital.CardGameSimulator/Data
python3 tools/startup-benchmark/desktop_benchmark.py \
  --player "Card Game Simulator.app/Contents/MacOS/Card Game Simulator" \
  --build <Application.version> --runs 30 --work-dir "$C/cgs-bench" --csv macmini-direct.csv
```

This build is sandboxed and signed for the Mac App Store, so it can only read and write inside its container: pass
a `--work-dir` there, as above. It also shares that container, including the saved game and settings, with an
installed App Store copy of CGS. Before changing the saved game, back up the settings with
`defaults export "$C/Library/Preferences/com.finoldigital.CardGameSimulator.plist" <file>`, and `defaults import`
them afterwards. `first_install.py` takes the same `--work-dir` and sets the container's data and settings aside
for its runs.

### Surface Laptop Studio

Same as the Lenovo IdeaPad, with the Windows artifact. Run it plugged in, in the Best performance power mode, after
the laptop has cooled, because it throttles otherwise. Record which GPU the player used (the `Renderer` line in
`%USERPROFILE%\AppData\LocalLow\Finol Digital LLC\Card Game Simulator\Player.log`).

### Steam Deck through Steam

Set the launch options once in Steam > Card Game Simulator > Properties > Launch Options:

```
-cgsBenchmark -cgsRunFile=/home/deck/cgs-bench/run.json -cgsResultFile=/home/deck/cgs-bench/result.json
```

Then, from desktop mode:

```bash
python3 tools/startup-benchmark/desktop_benchmark.py --steam --build <Application.version> --runs 30 \
  --work-dir /home/deck/cgs-bench --csv deck-steam.csv
```

Clear the launch options afterwards. Report Steam-launched and direct (`--player`) results separately.

### Android (Galaxy Z Flip 3, Pixel 10 Pro Fold)

Enable USB debugging, connect over USB, install the Play beta build, and set the saved game to Standard Playing
Cards. Then run:

```bash
python3 tools/startup-benchmark/android_benchmark.py --runs 30 --csv zflip3.csv
```

For the first-install condition, add `--clear-data`: it clears CGS's app data (`pm clear`) before every run. Play
builds cannot be backed up first, so this permanently deletes CGS's games, decks, and settings on that device; run it
last, and only on a device whose CGS data can be lost.

With both phones connected, pick one with `--serial <id>` (from `adb devices`). For the Pixel 10 Pro Fold, keep it in
one posture for a whole run set and record it (for example `--csv pixel10fold-unfolded.csv`).

`launchToMenuMs` is the system's "Fully drawn" time, from the launch intent to `reportFullyDrawn()` at the
interactive Main Menu. Later intervals add the app's own milestones, which use the same `elapsedRealtime` clock.

### iOS and iPadOS (iPhone 11, iPad 6th generation, TestFlight)

1. Save `cardgamesim://main?benchmark=1&run=1` (one run number per launch) as links in Notes.
2. Film the screen with an external camera at 240 fps or faster. Tap a link, wait for the results panel, close CGS
   from the app switcher, and wait about 2 s. Repeat for 30 runs.
3. In the video, record the frame numbers of the tap and of each marker in `frames.csv`, with columns
   `run,tap,menu,start,action,failed`.
4. Share each run's JSON from the results panel into one folder.
5. Run:

   ```bash
   python3 tools/startup-benchmark/ios_video_benchmark.py frames.csv --fps 240 --display-hz 60 \
     --results-dir shared-json --csv iphone11.csv
   ```

Each interval adds one capture frame and one display refresh (about 20.8 ms at 240 fps and 60 Hz), so pass/fail is
conservative. Runs whose video and JSON disagree are discarded and re-run. On a local development build, an
`XCTOSSignpostMetric` test is an optional cross-check.

The iPhone 11 and iPad baselines were recorded without touching the device, from a Mac with Xcode:

- **Launch:** with the device trusted and in Developer Mode, close CGS and wait 3 s on the Home Screen. Then run
  `xcrun devicectl device process launch --device <udid> --payload-url "cardgamesim://main?benchmark=1&run=<id>"
  com.finoldigital.CardGameSim`.
  - Find the pid to close with `xcrun devicectl device info processes`, then close it with
    `xcrun devicectl device process terminate --pid <pid>`.
  - After the set, copy the results with `xcrun devicectl device copy from --domain-type appDataContainer
    --domain-identifier com.finoldigital.CardGameSim --source Documents/benchmark`.
- **Filming:** a Pixel 10 Pro Fold filmed the screen in Slow Motion at 1/8× (240 frames per second), started and
  stopped over `adb` with the volume key.
  - Fix the exposure at about 30% with the iPhone at 30% brightness, or yellow overexposes to white.
  - Turn on Auto-Lock Never and Do Not Disturb.
  - Use a Home Screen page without animated widgets.
  - Power the camera phone from a fast charger: 240 fps drains it faster than a 500 mA port charges it.
- **Reading the video:** the marker frames come from colour tracking.
  - Launch is the first frame where the screen starts to change, which is the start of the app-opening animation.
    This stands in for the player's tap, which iOS answers with that animation within a display refresh or two. The
    time of the `devicectl` request is not used, because it adds USB and CoreDevice delays that a tap does not have.
    The measured times can therefore be shorter than tap-to-menu times by those one or two refreshes (about
    17–33 ms at 60 Hz).
  - Compare each frame with the one two frames earlier. This cancels the 120 Hz flicker of mains lighting.
  - The launch threshold comes from a quiet stretch of the Home Screen after the previous run closes. On the iPad the
    app-closing animation lasts longer, so start that stretch 2 s after the previous run's markers disappear rather
    than 1 s.
  - Locate the blue and yellow markers from the green one's position. Tracked on their own, they can slide onto other
    yellow or blue content on screen.
- **The reference build:** launch it by bundle ID (`com.finoldigital.CgsStartupReference`). Unity on iOS does not pass
  launch arguments to the app, so it always writes `run-0.json`: copy that file after each run.
- **Xcode's debugger:** while Xcode's debugger is attached after a Run, `devicectl` cannot close the app. Press Stop
  in Xcode first.
- **First install:** `devicectl` cannot clear an app's data, so first install needs deleting and reinstalling from
  TestFlight by hand.

### Web

```bash
npm install --no-save --prefix tools/startup-benchmark playwright
tools/startup-benchmark/node_modules/.bin/playwright install chromium
node tools/startup-benchmark/web_benchmark.mjs --url <preview-url> --runs 30 --mode first --headless false
node tools/startup-benchmark/web_benchmark.mjs --url <preview-url> --runs 30 --mode repeat --headless false
```

The preview URL is in the log of the PR run's "Deploy to the Web via Firebase Test" job, and the channel expires 7
days after that deploy. Record the network type and browser version with the results.

- `--headless false` opens a visible browser window, which uses the GPU; headless Chromium renders WebGL in software.
- `--mode repeat` keeps its warm-up page open for `--warmup-ms` (default 60000) so that the first visit's game
  downloads finish and are saved before the measured reloads.
- `--angle vulkan` switches Chromium to its Vulkan backend, for GPUs whose OpenGL driver loses the WebGL context.
- `--console-log <file>` appends each run's browser console to a file, for diagnosing failed runs.
- `--pause-ms <ms>` leaves a blank page between runs so that a phone can cool down.
- `--cdp <url>` drives a phone's Chrome instead of a local browser. Turn on wireless or USB debugging, then run
  `adb forward tcp:9333 localabstract:chrome_devtools_remote` and pass `--cdp http://127.0.0.1:9333`. Each first
  visit uses a new incognito context; a repeat-visit set uses one incognito context for all its runs and closes it at
  the end, so the phone's normal profile is never changed. The Z Flip 3 web baselines below predate this: their repeat
  visits used a normal tab, and the harness then cleared the site's data from the phone's profile.

On a first visit the Main Menu accepts input while the default games are still downloading. Builds up to 1.171.204
chose Start Game before Standard Playing Cards had downloaded and reported the play phase as failed
(`benchmarkGameUnavailable`); use only `launchToMenuMs` from those runs. Later builds wait, up to 60 s, until the
game has downloaded before choosing Start Game (`StartupBenchmark.IsBenchmarkGameDownloading`), so on a first visit
`startToActionMs` excludes the download and `launchToActionMs` includes it.

#### Compression and caching

The web build is not compressed by Unity (`webGLCompressionFormat` is Disabled), because Firebase Hosting compresses
it on the fly: it serves the build with `Content-Encoding: br` to browsers that accept Brotli, and gzip otherwise.
Checked on 2026-11-26 against `https://card-game-simulator.web.app` (the 2026-11-11 deploy):

| File | Uncompressed | Brotli (served) | gzip |
|---|---|---|---|
| `WebGL.wasm` | 66.7 MB | 11.2 MB | 17.4 MB |
| `WebGL.data` | 26.8 MB | 13.6 MB | 15.9 MB |
| `WebGL.framework.js` | 526 KB | 86 KB | 104 KB |
| `WebGL.loader.js` | 27 KB | 8 KB | 9 KB |

Unity's own Brotli compression would make the files smaller to store but not to send, and Firebase does not add
`Content-Encoding` to `.br` files by itself, so it would also need headers in `firebase/firebase.json`; it is not used.
Data caching (`webGLDataCaching`) stays on. Responses carry `Cache-Control: max-age=3600` and an `ETag`.

A first and a repeat visit in headless Chromium with one browser profile, recording each finished request and its
transferred size with Playwright, showed:

- **First visit:** the build (about 25 MB transferred), the Addressables bundles (about 4.7 MB), and the three
  default games' definitions, images, and cards through `cgs.games/api/proxy` (about 0.7 MB).
- **Repeat visit:** the build files came from the browser cache (nothing transferred), the bundles were revalidated
  with `304 Not Modified`, and no game data was requested: the games load from the browser's saved files.

On a first visit with an English browser, the `localization-assets-japanese(ja)` bundle (3.6 MB) is also
downloaded. It holds the Japanese font, Noto Sans JP, which the English interface does not use; why an English
session loads it is not known yet, so check it when the web first-visit budgets are set (task 10.3).

## Minimal reference build

`tools/startup-reference/` is a one-scene, one-button Unity 6.6.8f1 project with CGS's startup-relevant player
settings:
- URP
- IL2CPP
- low managed stripping
- engine code stripping
- the splash screen off
- the same built-in modules

It records the time until the button handles a submit, using the same clocks, run file, marker, and result format, so
the same harnesses measure it. It is not built by `main.yml`; adding it to CI requires a maintainer change to
`.github`. To build it locally:

```bash
~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity -batchmode -quit -projectPath tools/startup-reference \
  -executeMethod ReferenceBuild.Build -referenceTarget StandaloneLinux64 \
  -referenceOutput "$PWD/tools/startup-reference/Builds/StandaloneLinux64/Reference.x86_64"
```

On Ubuntu 26.04 and later, Unity 6.6's IL2CPP linker looks for `libxml2.so.2`, which those releases no longer ship.
Link it to the installed version in a private folder and put that folder on `LD_LIBRARY_PATH` for the Unity process:

```bash
mkdir -p /tmp/cgs-libxml2-shim
ln -sf /usr/lib/x86_64-linux-gnu/libxml2.so.16 /tmp/cgs-libxml2-shim/libxml2.so.2
LD_LIBRARY_PATH=/tmp/cgs-libxml2-shim ~/Unity/Hub/Editor/6000.6.8f1/Editor/Unity ...
```

Linking the full CGS IL2CPP player needs about 3.5 GB on top of the editor. On a machine with 8 GB of RAM,
`systemd-oomd` can stop the build and everything in the same session; run it in its own scope (for example
`systemd-run --user --scope -p MemoryHigh=5G Unity ...`) or use the PR build artifacts instead.

Windows reference builds must be built on Windows. Install Unity 6000.6.8f1 with the "Windows Build Support
(IL2CPP)" module (open `unityhub://6000.6.8f1/237b6593792b` with Unity Hub, signed in with an activated license)
and the Visual Studio C++ build tools (`winget install Microsoft.VisualStudio.2022.BuildTools --override "--quiet
--wait --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"`), then build from PowerShell:

```powershell
$reference = "$PWD\tools\startup-reference"
$unity = Start-Process -PassThru "C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe" `
  -ArgumentList "-batchmode -quit -projectPath `"$reference`" -executeMethod ReferenceBuild.Build",
  "-referenceTarget StandaloneWindows64 -referenceOutput `"$reference\Builds\StandaloneWindows64\Reference.exe`"",
  "-logFile `"$reference\Logs\build.log`""
$null = $unity.Handle  # keeps the exit code readable
$unity.WaitForExit()
$unity.ExitCode  # 0 when the build worked; otherwise see Logs\build.log
```

Run it from the repository root. The first build takes several minutes while Unity imports the project.

Other targets are `StandaloneWindows64`, `Android` (`.apk` output), `iOS` (an Xcode project), and `WebGL`. For
Android, install the APK and run `android_benchmark.py --package com.finoldigital.cgsstartupreference`.
On desktop, pass `--build 6000.6.8` (the reference build's version). On iOS, launch it from its icon, record only
the tap and menu frames, and run `ios_video_benchmark.py --reference`.

## Reporting

For every result, report:
- device, OS, build version, and channel;
- condition: first install, repeat launch with saved data, resume, web first visit, or web repeat visit;
- run count, median, p95, and failures for each interval;
- the reference build's result for the same device and condition.

Never report a single best run.

## Optional services

Services the Main Menu does not need start on first use:

- **Unity Services** (authentication, lobby, relay) start through `CgsNetManager.EnsureServicesAsync()`, the first
  time the player hosts or joins online or views the Internet game list. Concurrent requests share one sign-in, and
  a failed start is retried by the next online action (the Internet list retries on each refresh but shows the error
  once). Opening Join signs in only if the Internet list is selected; with LAN selected, searching for LAN games
  never starts them.
- **LAN discovery** starts only when the Join menu opens or a LAN game is hosted.
- **Steam** starts only when Steam launched CGS (or `steam_appid.txt` is present), after the Main Menu is
  interactive. See [Steam Deck validation](steam-deck-validation.md).

Measured on the Lenovo IdeaPad Y510P (2026-11-24, local Mono builds, `-batchmode`, 20 alternating launches per
build with saved data), the Main Menu became interactive this long after the first managed callback:

| Build | Median | Range |
|---|---|---|
| Before deferring optional services | 996 ms | 984–1023 ms |
| After | 940 ms | 927–958 ms |

The first scene loaded at the same time in both (823 and 826 ms), so the 56 ms saving is in the Main Menu's first
frames, where the Unity Services start used to run. A non-Steam build no longer loads the Steam API, so its log has
no Steam lines. When Steam signals are present, `Steam initialized at <ms> ms`, or the warning `Steam Deck features
unavailable`, appears after the launch summary. The network components have since moved out of the
`CardGameManager` prefab as well; see [Network manager](#network-manager).

## Startup visuals

Anything shown before CGS draws its first frame uses the Main Menu's background. That is either the wood table
(`Assets/Sprites and Textures/Background/Table.png`), centred and cropped to fill the screen as the menu shows it, or
the table's median colour, dark brown `#291409` (41, 20, 9). The Unity splash screen stays off.

| Platform | Before the first frame | Where it is set |
|---|---|---|
| Android | Android 12+ system splash in `#291409`, then the table | Player Settings > Splash Image: Background Color; Static Splash Image `Table.png`, Scale to Fill |
| iOS, iPadOS | `#291409` | Launch screen type Image and background (relative), iPhone and iPad, no image, background `#291409` |
| Web | `#291409`, then the table with the CGS logo and progress bar | `firebase/public/index.html`, `TemplateData/style.css`, `manifest.webmanifest` |
| Windows Store | CGS logo on `#291409` (Windows requires an image) | Windows Store splash background colour |
| Windows, macOS, Linux | No startup image; the window before the first frame is drawn by the OS and Unity | None |

- The iOS launch screen fits its image inside the screen rather than cropping it, so it uses the colour alone.
- The web loader's table is `Build/WebGL.jpg`, which Unity makes from the splash background image. Blur Background
  Image is off so that it matches the menu.
- Android now packs the 2.2 MB `Table.png` as its startup image instead of the 68 KB logo. Check the APK size and the
  Android launch time against the previous build.

To verify, record from before the launch until the Main Menu is interactive, then step through the recording frame
by frame. Between the launch animation and the menu, no frame may show white, grey, Unity's blue-black, or the old
Android logo screen; the Windows Store's CGS logo on `#291409` is expected. On desktop, note what the window shows
before the first frame.

- **Android:** with CGS closed, start `adb shell screenrecord /sdcard/cgs-launch.mp4`, launch CGS from the home
  screen, stop the recording with Ctrl+C once the menu appears, and `adb pull /sdcard/cgs-launch.mp4`.
- **iOS and iPadOS:** connect the device to a Mac and record it with QuickTime Player (File > New Movie Recording,
  with the device as the camera), or film it as in the iOS harness.
- **Desktop:** record the screen with OBS, or Cmd+Shift+5 on macOS, then launch the player.
- **Web:** in Chrome's DevTools Performance panel, turn on Screenshots and record a reload of the page.

## First-launch installation

On a first launch (no `games` folder, or one with no games), CGS installs the bundled games from StreamingAssets, or
on Android from the APK, without making the Main Menu wait for all of them:

- **Before the menu:** the default game (the saved game if it is bundled, otherwise Standard Playing Cards) is copied
  first, so the first Main Menu shows it and Start Game can use it at once.
- **In the background:** the other bundled games are copied on a background thread. Each appears in game selection
  (the Main Menu carousel and Games Management) as soon as it is installed, without a restart.
- **Interrupted installs:** each game is copied into `games-install/staging/<id>` and then renamed into `games/<id>`,
  so a game in the `games` folder is always complete. The games still to install are listed in
  `games-install/pending.txt`, so a launch that is closed early finishes them on the next launch.
- **Player changes:** bundled games are installed only on a first launch, as before. Updates, edits, and deletions
  persist, and a deleted bundled game is not reinstalled.
- **Web:** the web build downloads its default games instead and is unchanged.

The log shows `BundledGameInstaller: installed <id> in <ms> ms` for the default game, then
`BundledGameInstaller: installed <n> more in <ms> ms` when the rest finish.

Measured on the Lenovo IdeaPad Y510P (2026-11-24, local Mono builds, `-batchmode`, 15 launches each), the Main Menu
became interactive this long after the first managed callback:

| Build | First install (median) | Saved data (median) |
|---|---|---|
| Copying all bundled games before the menu | 1006 ms | 950 ms |
| Default game first, others in the background | 973 ms | 949 ms |

Standard Playing Cards took 69 ms to copy before the menu, and Dominoes and Mahjong 95 ms in the background.

## Opening the play screen

Start Game loads the play screen with `SceneManager.LoadSceneAsync`, so the Main Menu keeps drawing frames while it
loads, and the selected game's cards keep loading at the same time. From Start Game until the play screen replaces it,
the menu ignores input (`MainMenu.IsOpeningPlayScreen`), so a second press cannot load another screen. Raising
`Application.backgroundLoadingPriority` during the load made it slower here, so it stays at its default.

The play screen no longer creates the card viewer and the playable viewer as it opens. They are created half a
second after the table starts (`PlayController.ViewerPrepareDelaySeconds`), or sooner by the first use of
`CardViewer.Instance` or `PlayableViewer.Instance`. Code that only asks whether a viewer is shown uses
`CardViewer.IsShown`, `WasShown`, `IsZoomed`, `PlayableViewer.IsShown`, `WasShown`, or `Existing`, which do not create
one. Creating both cost about 25 ms of the play screen's opening on this laptop.

Measured on the Lenovo IdeaPad Y510P (2026-11-25, local Mono builds, `-batchmode` benchmark mode, saved data, 20 runs
each), medians from Start Game:

| Start Game | Build | Play screen loaded | Table playable | First card action |
|---|---|---|---|---|
| As soon as the menu is interactive | Before | 146 ms | 393 ms | 431 ms |
| As soon as the menu is interactive | After | 140 ms | 238 ms | 282 ms |
| After 1 s on the menu | Before | 144 ms | 243 ms | 278 ms |
| After 1 s on the menu | After | 146 ms | 231 ms | 270 ms |

Started at once, the table used to wait for the game's cards, which were still loading after the synchronous scene
load; now they load during it. With the asynchronous load alone, the play screen finished loading later (169 ms) and
started 1 s later took 303 ms to the first card action; creating the viewers later made up for that.

Start Game never waits for the selected game to finish loading. The play screen calls
`CardGameManager.RequireContentForScene` as it starts, as the Deck Editor and Cards Explorer do. It then shows the
cards' loading progress until they have loaded (`CardGameManager.WaitForCurrentContent`), and offers the start decks
after that. The cards are not loaded again: the scene load waits for the load that is already running. Showing the
progress did not change the time to the first card action with Start Game chosen at once (283 ms without it, 282 ms
with it; median of two alternating rounds of 10 runs each). `StartupLoadingTests` covers this with a slow-loading
fixture game.

## Loading card files

`CardGameManager` loads a game's card files with `UnityCardGame.LoadCardsRoutine`. Each file is read and parsed on a
worker thread (on the main thread in web builds, which have no threads), and its cards are then created on the main
thread for at most `UnityCardGame.CardCreationBudgetMs` (8 ms) per frame. Loading a whole file in one call, as
`UnityCardGame.LoadCards` still does for callers that need it at once, froze a frame for 1.8 s or more with a
30,000-card file on the Lenovo IdeaPad Y510P. Spread over frames, the same file loads in about 1.9 s over about 670
frames, and no frame spends more than about 90 ms on it. Bundled games load in about 100–135 ms and are not on the Start
Game critical path, so a saved snapshot of parsed cards was not built; see design D8 for the data and decision.
`CardFileLoadingTests` checks that both ways give the same cards, that a large file does not stall a frame, and that a
corrupt file reports its error.

## Default games on the web

When the web app has no games, as on a first visit, it downloads the default games itself instead of installing them
from the build. `CardGameManager.GetDefaultCardGames` downloads the player's saved game first (Standard Playing Cards
on a first visit), with progress, and selects it. The Main Menu can then start it while Dominoes and Mahjong download
in the background, without progress, without changing the selection, and without blocking the menu
(`CardGameManager.IsDownloadingDefaultGames`). Each background game's banner and card back are decoded when it
finishes downloading, so game selection shows them before the game is ever selected. A download the player starts waits for a background download to finish,
because a game downloads into a folder named for it only once its definition has been read. Before, the web app
downloaded all three in a row, each behind the progress bar, and selected each in turn.
`DefaultGameDownloadTests` covers this with games served from local files.

## Remembered start-deck choice

The start-deck prompt offers a third answer, **Always**, through `Dialog.Ask` with an `alwaysAction`; other questions
do not show that button. Choosing it saves `PlaySettings.SetAlwaysLoadStartDecks` for that game only (PlayerPrefs key
`AlwaysLoadStartDecks:<game id>`), and later starts of that game load the start decks without asking. The play
settings menu shows **Always Load Start Decks** for the game being played, when it has start decks, and turning it off
deletes the key. The benchmark answers the prompt with Yes, never Always, so it does not change the saved choice.
`StartDeckChoiceTests` covers remembering, auto-loading, and turning the choice off. The two button labels and two
tooltips are in every shipped language's catalog as machine drafts.

## Solo hosting

A solo table is still hosted on the local network, so other players can join it as before, but hosting no longer
delays play:

- **When:** `PlayController` starts hosting (`CgsNetManager.StartLanHost`) once the start decks have been asked about
  and dealt (or declined) and no prompt or menu is open, at least one frame after the table is drawn. Until then the
  table is local, like the web build's.
- **Keeping the table:** as hosting starts, the host spawns everything already on the table with its current state:
  zones, boards, card stacks (name, cards, face-up top card), cards (face, position, rotation, zone), dice, and
  counters. It also keeps the current deck, every hand in the drawer, and the points. A player who joins later sees
  the same table. Each table object copies its local state into its network variables in
  `CgsNetPlayable.SeedNetworkStateFromLocal`.
- **Failure:** if hosting fails (for example, the port is in use), the table stays playable and the log shows
  `Could not host this table on the local network, so other players cannot join it.` without a dialog.
- **Web:** the web build does not host, as before.

Measured on the Lenovo IdeaPad Y510P (2026-11-25, local Mono builds, `-batchmode` benchmark mode, saved data, 15
runs each), from Start Game:

| Build | Table playable (median) | First card action (median) |
|---|---|---|
| Hosting before the start decks | 619 ms | 698 ms |
| Not hosting at all (measurement only) | 374 ms | 416 ms |
| Hosting once the table is set up | 377 ms | 418 ms |

In the first build, `StartHost` took about 165 ms and starting LAN discovery about 63 ms, and the start decks then
loaded through network requests. Mono runs this code more slowly than the IL2CPP release builds, so the saving on the
reference devices is smaller; their numbers come from task 8.7.

## Network manager

The network components (`CgsNetManager`, both Unity transports, `Transports`, and `CgsNetDiscovery`) are in their own
prefab, `Assets/Resources/CgsNetManager.prefab`, instead of the `CardGameManager` prefab that every scene loads.
`CgsNetManager.GetOrCreate()` creates the network manager:

- **Main Menu:** half a second after the menu becomes interactive (`MainMenu.NetworkPrepareDelaySeconds`), while the
  player looks at it. It does not host, join, or start LAN discovery then.
- **Play screen:** if Start Game, Join Game, or a link opens the play screen sooner, `PlayController` creates it on
  entry.

Once created, it lasts as long as the `CardGameManager`. Before then `CgsNetManager.Instance` is null, so code outside
the play screen must check for null.

Measured on the Lenovo IdeaPad Y510P (2026-11-25, local Mono builds, `-batchmode`, saved data; 20 alternating launches,
then 15 benchmark-mode runs per row), medians:

| Measure | Network components in `CardGameManager` | In their own prefab |
|---|---|---|
| First managed callback → Main Menu interactive | 948 ms | 934 ms |
| Start Game at once → table playable / first card action | 370 / 413 ms | 387 / 425 ms |
| Start Game after 1 s on the menu → table playable / first card action | 268 / 303 ms | 241 / 276 ms |

Choosing Start Game at once is the benchmark's fastest case. Then the play screen creates the network manager, which
costs about 12–17 ms. A player who spends at least half a second on the menu has it already, and the play screen
opens sooner.

## Engine modules

CGS removes these built-in engine modules from `Packages/manifest.json`, because neither CGS nor its packages use
them: AI (navigation), Cloth, Director (Timeline), Particle System, Terrain, Terrain Physics, Tilemap, Umbra (occlusion
culling), Unity Analytics, Vector Graphics, Vehicles, Video, Wind, and XR. 3D Physics stays, because uGUI and UI
Toolkit depend on it; CGS's own table uses 2D Physics.

Before removing a module, check that no package lists it as a dependency in `Packages/packages-lock.json` and that no
code or asset uses it. If a later feature needs one, add it back in the Package Manager.

Measured on the Lenovo IdeaPad Y510P (2026-11-25, local Mono builds, `-batchmode`, saved data, 20 alternating
launches each):

| Build | Process start to launch summary (median) | Main Menu interactive (median) | Size |
|---|---|---|---|
| All modules | 1558 ms | 952 ms | 182.0 MB |
| Unused modules removed | 1557 ms | 958 ms | 181.8 MB |

A Mono build ships every engine module and launches no faster. The difference is expected in IL2CPP builds (desktop,
Android, iOS, and WSA) and web builds, where Strip Engine Code removes unused native engine code; there, packages such
as URP no longer compile in their Terrain, Particle System, and XR code paths. This laptop does not have the memory
for a local IL2CPP build, so these sizes come from the Unity build reports of the CI builds before (`acd2dfd4`) and
after (`7b47ddfc`) the change:

| Platform | Shaders | Complete build (uncompressed) |
|---|---|---|
| Android | 2.3 MB → 2.2 MB | 1.6 GB, unchanged at this precision |
| iOS | 1.1 MB → 1.0 MB | 1.6 GB, unchanged at this precision |
| Linux (IL2CPP) | 2.2 MB → 2.0 MB | 2.1 GB, unchanged at this precision |
| Web | 985 KB → 915 KB | 128.7 MB → 128.0 MB |

The Android native build also had 18 fewer compile and link steps (825 → 807). The saving is small, so its effect on
device launch time is checked with the Android measurements of task 7.2 rather than on its own.

## Local development check

A local Mono Linux player is enough to check that benchmark mode works end to end, but its times are not baselines
(shipped builds use IL2CPP). Results from the development laptop (Lenovo IdeaPad Y510P, Ubuntu 26.04, 8 GB, 2026-11-12;
30 runs each, no failures):

| Build | Launch → menu (median / p95) | Start → action | Launch → action |
|---|---|---|---|
| CGS, Mono, before any optimization | 2272 / 2352 ms | 525 / 560 ms | 2867 / 2936 ms |
| CGS, Mono, opens directly on the Main Menu (2026-11-14) | 1757 / 1824 ms | 569 / 592 ms | 2720 / 2807 ms |
| Reference build, IL2CPP | 500 / 533 ms | – | – |

Opening directly on the Main Menu removed the title screen's scene load and the Main Menu's 100 ms input delay:
launch → menu fell by about 515 ms at the median, and the first managed callback → menu interval fell from about
1608 ms to 1104 ms. Start → action is unaffected by this change.

## Regression check

`tools/startup-benchmark/regression_check.py` runs a standalone Linux player in benchmark mode, in `-batchmode` and
with a new data folder, and fails if any run fails or the median of an interval is above its threshold in
`tools/startup-benchmark/regression_thresholds.json`:

```bash
python3 tools/startup-benchmark/regression_check.py --player Builds/Linux/CardGameSimulator.x86_64 --runs 10
```

Two uncounted warm-up runs install the bundled games first, so the counted runs use saved data. The player can be a
local Mono build or the `cgs-StandaloneLinux64` artifact from CI. The thresholds are loose on purpose (median launch
→ menu 3000 ms, start → action 1500 ms, launch → action 4500 ms), well above this laptop's Mono times, so that a slower
or shared CI machine still passes and only a large regression fails. Tighten them once there are CI timings to base
them on. `test_regression_check.py` covers the pass and fail rules.

Checked on the Lenovo IdeaPad Y510P (2026-11-26, local Mono builds, 10 runs each). The current build passed with medians
of 1541 ms launch → menu, 353 ms start → action, and 2107 ms launch → action, also with no display (`DISPLAY` unset).
A build with an extra 2.5 s sleep in `MainMenu.Start` failed with 4070 ms launch → menu and 4635 ms launch → action,
and the script exited with status 1.

CI runs it in the **Startup Regression Check** step of `.github/workflows/main.yml`, right after the
`StandaloneLinux64` build, with 10 runs; a failure fails that build job. CI runners have no GPU or display, so the
step passes `--nographics`, which starts the player with `-nographics` as well as `-batchmode`; benchmark mode works
the same without a graphics device (median launch → menu 1411 ms and start → action 369 ms over 5 runs here). When a
run fails, the script prints the end of that run's player log. The script needs only the runner's Python (3.10 or
newer, no packages).

## Baselines

| Device | Condition | Build | Launch → menu (median / p95) | Start → action | Launch → action | Reference launch → button | Failures |
|---|---|---|---|---|---|---|---|
| Lenovo IdeaPad Y510P | Repeat launch, saved data | 1.171.24 (`cgs-StandaloneLinux64`, commit `37fc9fe6`) | 1119 / 1176 ms | 188 / 202 ms | 1371 / 1444 ms | 498 / 560 ms | 0 of 30 |
| Lenovo IdeaPad Y510P | First install | 1.171.24 (`cgs-StandaloneLinux64`, commit `37fc9fe6`) | 5905 / 5955 ms | 3014 / 3017 ms | 10919 / 10967 ms | 498 / 560 ms | 0 of 30 |
| Surface Laptop Studio | Repeat launch, saved data | 1.171.24 (`cgs-StandaloneWindows64`, commit `37fc9fe6`) | 1428 / 3395 ms | 123 / 211 ms | 1626 / 5342 ms | 785 / 826 ms | 0 of 30 |
| Surface Laptop Studio | First install | 1.171.24 (`cgs-StandaloneWindows64`, commit `37fc9fe6`) | 3932 / 4313 ms | 261 / 320 ms | 4396 / 4725 ms | 785 / 826 ms | 0 of 30 |
| Steam Deck (LCD) | Repeat launch, saved data, direct | 1.171.24 (Steam `prerelease`, Steam build 26661549) | 1782 / 1903 ms | 212 / 235 ms | 2103 / 2273 ms | 1146 / 1199 ms | 0 of 30 |
| Steam Deck (LCD) | First install, direct | 1.171.24 (Steam `prerelease`, Steam build 26661549) | 1841 / 1924 ms | 214 / 232 ms | 2160 / 2237 ms | 1146 / 1199 ms | 0 of 30 |
| Steam Deck (LCD) | Repeat launch, saved data, through Steam | 1.171.24 (Steam `prerelease`, Steam build 26661549) | 6515 / 8071 ms | 224 / 259 ms | 6794 / 8351 ms | 1146 / 1199 ms (direct) | 0 of 30 |
| Galaxy Z Flip 3 | Repeat launch, saved data (process stopped) | 1.171.24 (Google Play beta, version code 1171024) | 1655 / 2315 ms | 229 / 249 ms | 1951 / 2625 ms | 619 / 678 ms | 0 of 30 |
| Galaxy Z Flip 3 | First install (app data cleared) | 1.171.24 (Google Play beta, version code 1171024) | 1832 / 2045 ms | 225 / 239 ms | 2129 / 2403 ms | 619 / 678 ms | 0 of 30 |
| Pixel 10 Pro Fold | Repeat launch, saved data (process stopped), unfolded | 1.171.24 (Google Play beta, version code 1171024) | 1327 / 1462 ms | 194 / 218 ms | 1590 / 1759 ms | 836 / 950 ms | 0 of 30 |
| Pixel 10 Pro Fold | First install (app data cleared), unfolded | 1.171.24 (Google Play beta, version code 1171024) | 1380 / 1415 ms | 202 / 219 ms | 1651 / 1686 ms | 836 / 950 ms | 0 of 30 |
| iPhone 11 | Repeat launch, saved data (app closed) | 1.171.24 (TestFlight) | 1296 / 1379 ms | 200 / 204 ms | 1506 / 1604 ms | 421 / 646 ms | 0 of 30 |
| iPhone 11 | First install | 1.171.24 (TestFlight) | Not measured | Not measured | Not measured | 421 / 646 ms | – |
| iPad (6th generation) | Repeat launch, saved data (app closed) | 1.171.24 (TestFlight) | 2075 / 3125 ms | 298 / 321 ms | 2396 / 3546 ms | 623 / 1333 ms | 0 of 30 |
| iPad (6th generation) | First install | 1.171.24 (TestFlight) | Not measured | Not measured | Not measured | 623 / 1333 ms | – |
| Mac mini (M1) | Repeat launch, saved data | 1.171.24 (`cgs-StandaloneOSX`, commit `37fc9fe6`) | 1007 / 1275 ms | 93 / 122 ms | 1542 / 1857 ms | 543 / 625 ms | 0 of 30 |
| Mac mini (M1) | First install | 1.171.24 (`cgs-StandaloneOSX`, commit `37fc9fe6`) | 1213 / 1379 ms | 103 / 120 ms | 1778 / 1953 ms | 543 / 625 ms | 0 of 30 |
| Web, Lenovo IdeaPad Y510P (Chromium 159) | Repeat visit, cached | 1.171.24 (Firebase `preview` channel, commit `37fc9fe6`) | 2180 / 2308 ms | 207 / 229 ms | 2428 / 2530 ms | Not built | 0 of 30 |
| Web, Lenovo IdeaPad Y510P (Chromium 159) | First visit, empty caches | 1.171.24 (Firebase `preview` channel, commit `37fc9fe6`) | 6953 / 7249 ms (20 runs) | Not measurable in this build | Not measurable in this build | Not built | 10 of 30 (WebGL context lost) |
| Web, Galaxy Z Flip 3 (Chrome 157) | Repeat visit, cached | 1.171.24 (Firebase `preview` channel, commit `37fc9fe6`) | 2990 / 3692 ms | 308 / 381 ms | 3355 / 4166 ms | Not built | 0 of 30 |
| Web, Galaxy Z Flip 3 (Chrome 157) | First visit, empty caches (incognito) | 1.171.24 (Firebase `preview` channel, commit `37fc9fe6`) | 4682 / 5000 ms | Not measurable in this build | Not measurable in this build | Not built | 0 of 30 (launch) |

Notes:
- **Lenovo IdeaPad Y510P** (2026-11-14, direct launch, 30 runs per row). The reference build alone misses the 500 ms
  launch budget at p95 on this laptop (560 ms), so its launch budget needs an exception stated relative to the
  reference build. First-install runs used `first_install.py`'s method (an empty `XDG_CONFIG_HOME` per run), so CGS
  had no saved data. On first install, the Main Menu becomes interactive about 5.5 s after the first managed
  callback, because the bundled games are copied before it accepts input; after Start Game, the Play screen takes
  about 2.1 s to load and the first card action follows about 0.9 s after the table is ready. These steps of whole
  seconds match a blanked screen (see [Harnesses](#harnesses)), so this row's start → action and launch → action are
  probably not CGS's own times.
- **Surface Laptop Studio** (2026-11-15, direct launch, 30 runs, plugged in, Best performance power mode, NVIDIA
  GPU). 28 of the 30 runs reached the Main Menu in 1327–1510 ms; the p95 values come from two slow runs: the first
  launch (3395 ms to the menu) and run 29 (8804 ms, almost all of it before the Main Menu's first frame), which looks
  like a background Windows task. An earlier 30-run attempt on the default power mode slowed by about 1 s per phase
  after its sixth run (launch → menu median 2738 ms), so run this laptop plugged in, in Best performance, after it
  has cooled. The reference build alone misses the 500 ms launch budget here too (826 ms at p95; most of it before
  the first managed callback), so this laptop also needs a launch-budget exception relative to the reference build.
  First-install runs used `first_install.py`; the Main Menu becomes interactive about 2.5 s after the first managed
  callback while the bundled games are copied. Unlike the Lenovo IdeaPad, start → action on first install matched
  repeat launches (about 260 ms). The first run of each set was a cold outlier (first install 10431 ms to the menu,
  reference 4964 ms, right after the build); the nearest-rank p95 of 30 runs excludes one such run.
- **Steam Deck (LCD)** (2026-11-15, Desktop Mode, 30 runs per row, on battery at 98%). Launched directly from the
  Steam installation, over SSH with `DISPLAY=:0 WAYLAND_DISPLAY=wayland-0 XDG_RUNTIME_DIR=/run/user/1000`. The
  reference build alone misses the 500 ms launch budget (1199 ms at p95), so the Deck also needs a launch-budget
  exception relative to the reference build. First install added only about 60 ms here: the fresh data folder was
  confirmed to receive the bundled games (13 MB), which this device copies quickly, unlike the Lenovo IdeaPad (about
  5.5 s). Direct launches change Unity's `Screenmanager Resolution Use Native` preference, so back up
  `~/.config/unity3d/Finol Digital LLC/Card Game Simulator/prefs` before them and restore it afterwards.
  Through Steam (plugged in), launch → menu was 5367–8560 ms, about 4.7 s more than direct at the median, while the
  first managed callback → menu interval matched direct launches (933 ms median). Steam's `console-linux.txt` shows
  where the extra time goes, to 1 s resolution: about 3–4 s in the Steam client before it starts the game (session
  start, the Steam Cloud check, and Steam Input setup), then about 2 s for the Steam Linux Runtime container
  (`_v2-entry-point`, `capsule-capture-libs`) before Unity starts. Steam Cloud's launch scan itself took under 1 s,
  although it watches 1183 files (110 MB) in the legacy `~/.config/unity3d/FinolDigital/CardGameSimulator` folder
  rather than the current `Finol Digital LLC/Card Game Simulator` folder.
- **Galaxy Z Flip 3** (2026-11-16, unfolded, 120 Hz, on battery, over wireless debugging, 30 runs per row). Launch →
  menu is Android's "Fully drawn" time. An earlier repeat set on a wireless charger reached thermal status 3
  (severe; skin 44 °C) and slowed by about 170 ms halfway through; it was discarded. Even off the charger, 30
  back-to-back launches kept the phone at thermal status 1–3, but launch times stayed flat, so let it cool to status
  0 or 1 (`adb shell dumpsys thermalservice`) before each set and run it off the charger. In the repeat row, the p95
  comes from the first two launches (3335 and 2315 ms); the other 28 took 1601–1738 ms. First install (`--clear-data`)
  added about 180 ms at the median. The reference build (installed from the Surface, built with Unity 6000.6.8f1)
  took 582–687 ms to draw, so this phone also needs a launch-budget exception relative to the reference build. CGS
  adds about 1040 ms to it at the median, more than the 620–640 ms it adds on the desktops.
- **Pixel 10 Pro Fold** (2026-11-16, unfolded on the inner display at 120 Hz, on battery at 22–19%, over wireless
  debugging, 30 runs per row). The phone stayed at thermal status 0 throughout. Battery Saver turns on by itself at 20%
  and slowed launches by about 300 ms from that run on, so an earlier first-install set was discarded and re-run with
  Battery Saver turned off (`adb shell cmd power set-mode 0`, and `1` afterwards to put it back). Check
  `adb shell settings get global low_power` before each set, or charge the phone first and let it cool. In the
  repeat row the p95 comes from the first two launches (1533 and 1462 ms); the other 28 took 1295–1410 ms. First
  install added only about 50 ms at the median. The reference build (installed from the Surface) took 718–965 ms to
  draw, slower than on the Z Flip 3 even though CGS is faster here, so CGS adds only about 490 ms to it at the median.
  The reference set also stepped down after its 19th run (824–965 ms before, 718–789 ms after), which may be
  background optimization of the newly installed APK; wait a few minutes after installing before measuring.
- **iPhone 11** (2026-11-18, plugged into the Mac, 30% brightness, 30 runs per row, filmed at 240 fps; see
  [iOS and iPadOS](#ios-and-ipados-iphone-11-ipad-6th-generation-testflight)).
  - **Video times:** the times come from the video and include the 20.8 ms uncertainty margin. Every run's JSON
    reported `ok`, and none switched games.
  - **CGS on iOS draws at 30 fps,** so the screen lags the app's own timestamps by up to a few frames:
    - Start → action is about 180 ms on video, against about 112 ms in the JSON.
    - The Start button's marker appears 30–50 ms after the menu's on video, against 100–110 ms in the JSON.
    - Launch → menu agrees with the JSON: the menu appears 850–920 ms after the engine starts, and the rest is the
      system's app launch.
  - **Reference build:** it took 400–571 ms in 28 runs. The two slow runs were the first launches after a pause:
    646 ms on the first launch after installing, and 1229 ms after an hour without launching it, almost all of it
    before Unity started.

    Like every other native device, the iPhone 11 needs a launch-budget exception relative to the reference build.
    CGS adds about 875 ms to it at the median.
  - **First install was not measured.** It needs the app deleted and reinstalled from TestFlight before each run,
    because `devicectl` cannot clear app data. It is deferred to task 6.3, which sets the first-install budgets.
- **iPad (6th generation)** (2026-11-19, plugged into the Mac, 30% brightness, landscape, 30 runs per row, filmed at
  240 fps like the iPhone 11). The iPad (9th generation) originally listed was not available, so this older iPad,
  with an A10 Fusion and 2 GB of RAM, is the iPad reference device.
  - **CGS:** every run's JSON reported `ok`, and none switched games. 28 runs reached the menu in 1967–2504 ms. The
    two slow ones were the first launch of the set (3575 ms) and the first launch after a 6-minute pause (3125 ms).
    Each run was given 8 s before it was closed, rather than 6 s, because the first launch reached the card action
    about 4.2 s after launch.
  - **Reference build:** 24 runs took 592–688 ms. The first launch after installing took 2317 ms, and launches
    after a pause of a few minutes took 850–1333 ms.

    The iPad needs a launch-budget exception relative to the reference build. CGS adds about 1450 ms to it at the
    median, the most of any native device.
  - **First install was not measured,** for the same reason as on the iPhone 11.
- **Mac mini (M1)** (2026-11-16, on mains power, 30 runs per row, driven over SSH while the user stayed logged
  in). The `cgs-StandaloneOSX` build is sandboxed and shares its container with the installed App Store CGS, so the
  saved game was switched to Standard Playing Cards for these runs and the container's settings were restored
  afterwards. First install added about 200 ms. The reference build took 516–625 ms after its first launch (2404 ms),
  so this Mac also needs a launch-budget exception relative to it, by a small margin. CGS adds about 460 ms to it
  at the median, the least of any device. Wait for Spotlight and other background indexing to finish after copying
  or building an app: right after the reference build, the load average reached 24.
- **Web on the Lenovo IdeaPad Y510P** (2026-11-16, Playwright's Chromium 159.0.8154.6 in a visible window,
  Wi-Fi at 2.4 GHz, 30 runs per row). Chromium drew WebGL on the GeForce GT 750M through ANGLE on OpenGL (Mesa
  nouveau). Times run from navigation start, so they include downloading the build. Launch → menu is about 1 s
  longer than the native Linux player for repeat visits; a first visit spends about 6 s downloading and starting the
  build before the first managed callback. On a first visit the menu accepts input while the three default games
  are still downloading (about 6 s more), so build 1.171.24 cannot start the benchmark game and reports
  `benchmarkGameUnavailable`; start → action needs the benchmark to wait for that download. The nouveau driver
  rejects some of CGS's GPU commands (kernel `ZETA_STORAGE_TYPE_MISMATCH` traps), and in about a third of first
  visits Chromium lost the WebGL context before the menu. In one earlier first-visit attempt the driver shut down
  Chromium's GPU channel and every later run hung, so first-visit mode now starts a new browser for each run.
  Earlier repeat-visit attempts also lost the context or hung, including on `--angle vulkan`, before this clean set.
  The reference build has no WebGL build yet (this laptop's Unity 6.6.8 has no WebGL module and too little free disk
  space for it).
- **Web on the Galaxy Z Flip 3** (2026-11-16, Chrome 157.0.8103.78, unfolded, on battery at 63–54%, Wi-Fi, 30 runs
  per row, driven from the laptop with `--cdp` over wireless debugging). Each first visit used a new incognito
  context, so Chrome's GPU shader cache was not emptied between first visits. A CGS page keeps rendering, so
  back-to-back runs heated the phone to thermal status 3 within 2 minutes and slowed launches from about 2.1 s to
  7 s; those sets were discarded and re-run with `--pause-ms 15000`, which kept it at status 0 throughout. Repeat
  visits reach the menu about 1.3 s later than the installed Android app. The build ships DXT-compressed textures,
  which this phone's GPU cannot sample, so every load logs `decompressing texture` and pays to decompress them; an
  ASTC or ETC2 variant for mobile browsers would avoid that. In the discarded repeat set, the saved games vanished
  from browser storage after the 24th reload (`Could not find file …/Dominoes.json`), and CGS downloaded them again.
