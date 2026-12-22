# Steam Deck validation (issue #581)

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
Steam's floating keyboard is open also preserve controller prompts.
On a detected Steam Deck, reserved F9/F10 navigation events restore controller
prompts as well. Other keyboard keys and mouse clicks retain the behavior above.

The floating keyboard watches the currently focused uGUI or TMP input field,
including dynamically created fields. Read-only and disabled fields are ignored.
The field rectangle is converted to Steam's top-left client pixel coordinates.
Single-line and multiline editing use their corresponding Steam modes. Dismissal
is handled through the Steam callback; a dismissed keyboard stays closed until
another field is focused or the player activates the field again.

## Steam release setup

In Steamworks for App ID 1742850, publish a default Steam Input configuration
based on the **Gamepad** template. CGS uses Unity's gamepad bindings; a legacy
configuration that emulates only keyboard/mouse events cannot supply controller
identity to Unity. Keep trackpad mouse movement if desired. This partner-site
configuration is separate from the repository and must be checked before release.

Enable the back grip buttons in that layout and configure **Regular Press**, with
no repeat/turbo or modifiers:

| Deck button | Keyboard output | Existing CGS action |
| --- | --- | --- |
| R4 | F9 | `SubMenu/FocusNext` |
| L4 | F10 | `SubMenu/FocusPrevious` |

Use these standard function keys rather than F13/F14: Unity supports extended
function keys, but Steam Input has an [open extended-key binding issue](https://github.com/ValveSoftware/steam-for-linux/issues/11542).

Export the tested layout and publish it as the official default configuration in
Steamworks. These bindings must be applied in Steam Input; changing the Unity
asset does not configure the physical rear buttons. Keep Tab/Shift+Tab for normal
keyboard navigation. Do not map the grips to Tab: it also triggers commands in
other contexts. The reserved bindings reuse the existing menu focus handlers and
are grouped separately so desktop tooltips do not advertise F9/F10. They do not
add focus navigation to screens that lack it already.

## Diagnosing missing controller input

Launch a native Linux build through Steam with no extra launch options. Wait at least
five seconds at the main menu, try the sticks and buttons, then touch the screen and
try the buttons again. If available, connect and disconnect an external gamepad.
Quit and save the diagnostic lines before restarting CGS.

```bash
grep -F '[DeckInput]' "$HOME/.config/unity3d/Finol Digital LLC/Card Game Simulator/Player.log" > ~/deck-baseline.txt
```

Repeat with `-cgsSteamInputProbe` in Steam launch options and save the output as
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

Run `unity command run_tests --mode playmode --filter SteamDeckTests --async_tests`
and poll `unity command test_status`. These tests mock the floating keyboard and
exercise real Unity input events and both input field implementations. They do
not verify the Steam overlay or actual Deck hardware.

On a Steam-launched build on physical Deck hardware (native Linux and the Windows
build under Proton if both are distributed):

1. Start with the built-in controls. Confirm controller button labels on the Main
   Menu, other menus, card/deck actions, and play help. Move the trackpad and gyro;
   prompts must remain controller prompts. Connect a keyboard/mouse, press a key
   or click, then use the controller again; prompts should follow the active device.
2. Focus Player Name, Deck Name, Id, Set Code, Rank, and card search using both
   controller navigation and the trackpad. Confirm the keyboard opens without
   Steam+X, the field remains visible, and typing edits the correct field.
3. Dismiss with Enter and with the keyboard close button. Confirm it stays closed,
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
