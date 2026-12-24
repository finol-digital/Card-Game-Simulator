# Steam Deck validation (issue #581)

## Compatibility rating

The goal is Valve's top rating, **Verified**. As of December 24, 2026 CGS is **Playable**. That
result is for build 22206856, tested in April 2026, before v1.168 shipped the first Deck fixes.
It lists three failures; the default controls, text size, and performance passed.

| Failure in Valve's report | Fix in CGS |
| --- | --- |
| Controller icons do not match the Deck | Deck button names in tooltips and help; trackpad and touchscreen clicks keep them |
| Text entry does not open the keyboard | Steam's floating keyboard opens for each focused text field |
| Native resolution not supported | 1280 × 800 is selected before the first frame |

Ratings do not update with new builds. To have CGS tested again:

1. Finish the hardware checks under [Validation](#validation) on the prerelease branch.
2. Release that build to Steam's public branch, including the `SteamInput` directory.
3. In Steamworks, open **Technical Tools → Steam Hardware Compatibility Review** on the app's
   landing page. If it is not offered, submit a Steamworks support ticket asking for a new review.
   Name the build, and say which of the three failures it fixes.
4. Read the results on the partner site. They publish automatically after about a week, so reply
   there or upload a fix and ask for another review before then if something fails.

Valve's [checklist](https://partner.steamgames.com/doc/steamhardware/compat) has the criteria.
Check the published result, including the tested build and date, with:

```bash
curl -s https://api.steamcmd.net/v1/info/1742850 | python3 -c "import json,sys; print(json.dumps(json.load(sys.stdin)['data']['1742850']['common']['steam_deck_compatibility'], indent=1))"
```

## Integration

`Cgs.Steam` is a desktop-only assembly using the pinned Steamworks.NET package.
It initializes Steam without requiring Steam for other distributions, pumps
callbacks, and shuts down its owned API session. In the Editor it does not
initialize Steam automatically. `steam_appid.txt` identifies CGS (1742850) for
local development; do not copy this development file into Steam depots. Builds
launched by Steam obtain their App ID from the client.

Steam starts only when Steam launched CGS (the `SteamAppId` or `SteamGameId`
environment variable is set) or `steam_appid.txt` is in the working directory.
Other builds never load the Steam API and log nothing about it. Steam starts once
the Main Menu is interactive (or after the first frame, if a launch link opened
another screen), so it never delays the menu. It then logs `Steam initialized at
<ms> ms`. Because Steam sets `SteamDeck=1` on a Deck, the 1280 × 800 display and
controller prompts are still chosen before the first frame.

On a Steam Deck, the integration selects a 1280 × 800 fullscreen framebuffer,
including when Unity previously saved a 4:3 display mode. The Settings resolution
selector remains a UI scaling preference, independent of the framebuffer.

Prompts default to a connected controller (or the detected Deck). Keyboard keys
and mouse clicks switch to desktop prompts; controller buttons and deliberate
stick movement restore controller prompts. Mouse motion, including trackpad or
gyro input, does not change the prompt device. Keyboard events generated while
Steam's floating keyboard is open, or within half a second of its dismissal, also
preserve controller prompts.
On a detected Steam Deck, mouse clicks never select desktop prompts: the trackpads
and touchscreen click as a mouse, and Valve's review fails a game that then shows
keyboard labels. Typing on a physical keyboard still does.
On a detected Steam Deck, reserved F9/F10 navigation events restore controller
prompts as well.

The floating keyboard watches the currently focused uGUI or TMP input field,
including dynamically created fields. Read-only and disabled fields are ignored.
The field rectangle is converted to Steam's top-left client pixel coordinates.
Single-line and multiline editing use their corresponding Steam modes. Dismissal
is handled through the Steam callback; a dismissed keyboard stays closed until
another field is focused or the player activates the field again.

## Native Steam Input fallback

On native Linux and Windows under Proton, CGS starts Steam Input after Steam
confirms Deck hardware and only if Unity has no enabled gamepad. Only the built-in Steam Deck
controller supplies the Tabletop actions. Active actions feed a virtual Unity
gamepad so existing bindings and prompts keep working. Connecting any enabled
Unity gamepad suspends the fallback, including when the external controller is
unrelated to the built-in controls. Disconnect it to resume. Losing focus or
losing the Steam controller removes the virtual device. If Steam Input initialization
fails or a native library call becomes unavailable, CGS disconnects the virtual
device and retries every five seconds while focused and without another gamepad.
If SteamAPI.Init itself returns false, CGS retries startup every five seconds
without requiring a relaunch. The first failure in each outage is logged. A missing or incompatible library
may still require a corrected installation.

## Steam release setup

In Steamworks for App ID 1742850, go to **Application → Steam Input**. Under
**Steam Input Template**, select **Custom Configuration (Bundled with Game)**.
Enter the same install-relative path on all platforms:

```text
SteamInput/actions.vdf
```

The manifest references `deck.vdf` in the same directory. Check both files
in the install root on the prerelease branch before publishing the setting.
Confirm the public builds also contain them before changing the live default.

During the Steam deployment job, after each artifact identity check,
`tools/ci/steam_depot.py` copies both files from the verified player's
StreamingAssets into the depot's top-level `SteamInput` directory. This leaves
the signed Mac app intact. The fallback looks at the install root
first and uses StreamingAssets for local Unity builds. Restart Steam between
tests because the runtime manifest override can persist for the Steam session.
See [Valve's action manifest guide](https://partner.steamgames.com/doc/features/steam_controller/action_manifest_file).

The manifest only defines a Deck configuration. Keep existing gamepad defaults
for other controllers and platforms. Before publishing, test both the bundled
layout and the legacy Gamepad layout under Proton. Verify menu navigation and
tabletop actions, including one press per action. When Unity already reports
a gamepad, CGS gives it priority. If that device is idle with the bundled
layout, switch back to Gamepad in Steam and hold publication until resolved.
When rolling back to a build without the Tabletop reader, restore the compatible
Steam default too. Do not force a reset of players' custom layouts.

On Deck, check that **CGS Steam Deck** is selected. An existing custom or legacy
Gamepad layout may need manual switching for native actions to work. The layout
maps both sticks, stick clicks, triggers, bumpers, face buttons, D-pad, View,
Menu, right trackpad mouse and click, and the upper back grips:

| Deck button | Keyboard output | Existing CGS action |
| --- | --- | --- |
| R4 | F9 | `SubMenu/FocusNext` |
| L4 | F10 | `SubMenu/FocusPrevious` |

Use these standard function keys rather than F13/F14: Unity supports extended
function keys, but Steam Input has an [open extended-key binding issue](https://github.com/ValveSoftware/steam-for-linux/issues/11542).

These bindings must be applied in Steam Input. Changing the Unity asset does
not configure the physical rear buttons. Keep Tab/Shift+Tab for normal
keyboard navigation. Do not map the grips to Tab: it also triggers commands in
other contexts. The reserved bindings reuse the existing menu focus handlers and
are grouped separately so desktop tooltips do not advertise F9/F10. They do not
add focus navigation to screens that lack it already.

## Existing layouts

Both files declare revision 0.1. The major revision stays at zero and the
XInput and mouse/keyboard replacement flags are off. Keep these settings
unless a deliberate breaking migration has been approved. See
[Valve's binding revision guidance](https://partner.steamgames.com/doc/api/isteaminput#GetDeviceBindingRevision).

Quit and restart CGS for each independent case below. The migration check
stops for the session after a prompt or a mapped layout. If you previously
chose **No**, launch once with `-cgsResetSteamDeckLayoutPrompt` to clear only
`SteamDeckLayoutDeclinedV1`. Remove the option after that launch. Leave the
probe and fallback-disable options off.

Test with a saved legacy Gamepad layout on native Linux. After five seconds
with a Deck controller, CGS checks for physical bindings to the Tabletop actions.
Two unbound readings two seconds apart trigger a touchscreen-friendly prompt.
Choose **Yes** to open Steam's controller settings, then select **CGS Steam Deck**
and apply it. Confirm that input works without relaunching. If Steam cannot
open the panel, verify that CGS displays manual instructions. Test this by
disconnecting the controller while the question is open, then choosing **Yes**.
Use **Steam → Controller Settings** manually if needed. Choosing **No**
remembers the decision locally (`SteamDeckLayoutDeclinedV1`). The layout
remains available through Steam at any time.

Use a fresh launch for each negative case with the decline preference clear.
Wait at least ten seconds after the controller connects without pressing a
button. None of these cases should show the prompt:

- The working CGS Steam Deck layout.
- A custom layout with only one Tabletop action bound.
- A connected, enabled Unity gamepad.

Test **No** last on native Linux:

1. Quit CGS, disconnect external gamepads, and restore the legacy Gamepad
   layout with no Tabletop bindings.
2. Launch with `-cgsResetSteamDeckLayoutPrompt`. Wait for the prompt and
   choose **No**. If it never appears, check the initial log for `gamepads=0`
   and the selected layout before continuing. A missing prompt at this step
   invalidates the test.
3. Quit normally, remove the reset option, and relaunch with the same unbound
   layout and no external gamepad. Wait at least ten seconds after the Deck
   controller connects and confirm the prompt stays closed.
4. Launch once more with the reset option to confirm the prompt returns.
   Remove the option and restore the working **CGS Steam Deck** layout.

CGS does not overwrite layouts or infer missing bindings from player inactivity.

## Diagnosing missing controller input

First launch with no arguments. When Unity starts with zero gamepads, look for
`Tabletop Steam Input actions loaded` and `Steam Input virtual gamepad connected`.
After pressing a button, check for `Received Steam Deck action input`. This
one-time message confirms Steam supplied a non-neutral value without logging
which control was used. Check that one button press moves focus once, that both sticks and triggers
release, and that the controls resume after a touchscreen tap, sleep/wake and
an external gamepad connection cycle. The log messages establish availability.
Verify actual button input in the game.

For a baseline, restart Steam and launch the native Linux build with
`-cgsDisableSteamInputFallback`. Wait at least
five seconds at the main menu, try the sticks and buttons, then touch the screen and
try the buttons again. If available, connect and disconnect an external gamepad.
Quit and save the diagnostic lines before restarting CGS.

```bash
grep -F '[DeckInput]' "$HOME/.config/unity3d/Finol Digital LLC/Card Game Simulator/Player.log" > ~/deck-baseline.txt
```

Replace the baseline option with `-cgsSteamInputProbe` (probe only, no virtual device) and save the output as
`~/deck-probe.txt`. Remove the option afterward. The probe initializes Steam Input,
which can change controller routing. It reports only Steam Input-enabled controllers.
A zero count alone cannot establish that SteamOS failed to detect the hardware.

Compare the initial Unity device list with the one after Steam startup. Look for
a joystick or unsupported device with matching vendor and product IDs when
`gamepads=0`. A Steam Deck controller in the probe with no matching Unity device
suggests investigating how Steam exposes the controller to the Linux player.
The logs include device descriptions and selected numeric capabilities, omitting
serial fields and button or key events.

## Validation

Run `unity command "test run" --mode playmode --filter SteamDeckTests --async-tests`
and poll `unity command "test status"`. These tests mock the floating keyboard and
exercise real Unity input events and both input field implementations. They do
not verify the Steam overlay or actual Deck hardware.

On a Steam-launched build on physical Deck hardware (native Linux and the Windows
build under Proton if both are distributed):

1. Start with the built-in controls. Confirm controller button labels on the Main
   Menu, other menus, card/deck actions, and play help. Move and click the trackpad,
   tap the touchscreen, and move the gyro; prompts must remain controller prompts.
   Connect a keyboard, press a key, then use the controller again; prompts should
   follow the active device.
2. Focus Player Name, Deck Name, Id, Set Code, Rank, and card search using both
   controller navigation and the trackpad. Confirm the keyboard opens without
   Steam+X, the field remains visible, and typing edits the correct field.
3. Dismiss with Enter and with the keyboard close button. Confirm prompts remain
   controller prompts, and that the keyboard stays closed,
   can reopen on reactivation, and does not reopen during navigation away. Switch
   directly between fields and close their containing menu. Also check multiline
   text, validation, selection replacement, and non-ASCII text entry.
4. Verify the framebuffer is 1280 × 800, with no letterboxing/pillarboxing, from
   first launch and after previously using a different display mode. Check the Main Menu,
   settings, deck/card editors, gameplay, and modal dialogs for clipped controls.
5. Launch the same build without Steam and confirm ordinary desktop input still
   works. Confirm mobile/WebGL builds contain no Steam integration assembly.
6. With the published rear-button layout, press R4/L4 in card search and the lobby.
   Confirm next/previous field navigation and wrapping match Tab/Shift+Tab, and
   the floating keyboard follows the newly focused field. Try with the keyboard
   open and dismissed. After using a physical keyboard, either grip must restore
   controller prompts. Outside text-entry menus, the grips must not trigger Tab's
   card-move, settings, games-management, or dialog-No shortcuts. Verify ordinary
   Tab/Shift+Tab still work with a physical keyboard.

Reference: [Valve's Steam Deck recommendations](https://partner.steamgames.com/doc/steamhardware/recommendations)
and [ISteamUtils floating keyboard API](https://partner.steamgames.com/doc/api/ISteamUtils#ShowFloatingGamepadTextInput).
