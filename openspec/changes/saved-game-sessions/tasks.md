# Tasks

## 1. Session model and storage

- [ ] 1.1 Add the `GameSession` model and version 1 JSON (design D1); verify with tests for round trip, unknown fields, and a newer version
- [ ] 1.2 Add `GameSessionStore` with replace-and-backup writes, last session, list, and a limit of 10 per game; verify with tests for a damaged file, a damaged file with a good backup, both damaged, pruning, and an unwritable folder
- [ ] 1.3 Delete sessions with their game and move them when a game's ID changes; verify with tests for both, and that an exported game contains no session
- [ ] 1.4 Document the format and folder in `developer-docs/saved-sessions.md` and link it from `AGENTS.md` if needed; verify the example in it loads in a test

## 2. Capture and automatic saving

- [ ] 2.1 Add `GameSessionCapture` for an offline table: boards, stacks, cards, zones, dice, counters, hands, points; verify with a test that checks each field
- [ ] 2.2 Capture a hosted table, including every guest's seat, hands and piece ownership; verify with a host-and-client test
- [ ] 2.3 Add a test that fails when a networked variable of a piece or player is neither captured nor listed as excluded; verify it fails for a deliberately added variable
- [ ] 2.4 Add `GameSessionRecorder` with the 2-second compare, waiting while pieces move, and worker-thread writes; verify with tests that changes are saved within 5 seconds, no change writes nothing, an empty table creates nothing, and a drag never saves a card twice or not at all
- [ ] 2.5 Save on background, quit, leaving, stopping hosting, and before restart, then close the recorder; verify with a test for each that the saved table is not empty
- [ ] 2.6 Begin a new session on restart and new game, and report a failed save once; verify with tests
- [ ] 2.7 Measure capture with 500 cards on the reference phone and record it in `developer-docs/saved-sessions.md`; verify it is under 2 ms of main-thread time, or apply the fallback in design D3 and measure again

## 3. Restore

- [ ] 3.1 Add `GameSessionRestore` for an offline table, without merging stacks or showing start prompts; verify that capture, restore, capture gives an equal session, including zones, layering, hand names, and current deck
- [ ] 3.2 Handle missing cards, boards and zones, and continue those under a new session; verify with tests for the count shown and the unchanged original
- [ ] 3.3 Fall back to a new game when restoring fails part-way; verify with a test that injects a failure
- [ ] 3.4 Keep hand names and held seats when hosting adopts the table; verify by restoring, hosting on the LAN, capturing, and comparing

## 4. Single-player

- [ ] 4.1 Add the per-game Always Load Last Session choice and ask before start decks; verify with tests for Yes, No, Always, dismissal, no session, and hosting waiting for the answer
- [ ] 4.2 Add the toggle to the play settings menu and prefab; verify with tests that it shows, changes and applies per game
- [ ] 4.3 Make the startup benchmark and demo recording always start a new game and save nothing; verify with their existing tests and a session present
- [ ] 4.4 Add the prompt, setting and error messages to every shipped language and the inventory; verify with `python tools/localization/validate.py` and the localization tests
- [ ] 4.5 Update the in-app play help and `docs/how-to-play` text for single-player per `developer-docs/player-documentation.md`; verify with `npm --prefix edge-worker test`

## 5. Seats

- [ ] 5.1 Add the held-seat registry, fed by loaded sessions and leaving guests and cleared by restart; verify with host-and-client tests, including that stopping the host does not add seats
- [ ] 5.2 Add the installation secret and per-session key, sent only to the server; verify with tests that keys differ between sessions and are not replicated to other guests
- [ ] 5.3 Decide the seat before rotation, decks and hands, and restore a recognized guest; verify with tests for a dropped connection, a reloaded session, and seats rejoined out of order
- [ ] 5.4 Ask the host about unrecognized guests and show the guest a waiting message; verify with tests for accept, decline, dismissal, a guest leaving while waiting, and two waiting guests
- [ ] 5.5 Transfer the seat's pieces that are still host-owned; verify with ownership tests, including a piece that someone else took
- [ ] 5.6 Localize the seat messages and describe the join order in `developer-docs/multiplayer-debugging.md`; verify with the localization validator

## 6. Lobby

- [ ] 6.1 Add `SessionLoadMenu` and its prefab, with dates, players, and mouse, touch, keyboard and gamepad use; verify with tests and by using it with only a gamepad
- [ ] 6.2 Add Load Session to the Lobby menu, hosting the chosen session with the current connection type and password; verify with tests for LAN, no sessions, closing the list, an invalid password, and failed hosting
- [ ] 6.3 Localize the new text and update the multiplayer help and `docs/how-to-play` text; verify with the localization validator and `npm --prefix edge-worker test`
- [ ] 6.4 Check the lobby and play settings layouts in the longest shipped language on phone and desktop sizes; verify from screenshots that no text is cut off

## 7. Integration checks

- [ ] 7.1 Run all PlayMode tests, the Editor log scan, and `python3 tools/ci/rider_inspections.py`; verify that all pass
- [ ] 7.2 On an iOS or Android device, change the table, switch apps, end CGS, and reopen it; verify the table is restored
- [ ] 7.3 In a web build, change the table, wait 5 seconds, close the tab, and reopen; verify the table is restored, or add the sync from design D4
- [ ] 7.4 With two devices, play over the Internet, end the host's app, load the session from the Lobby menu, and rejoin; verify the guest's seat, hand and pieces return
- [ ] 7.5 Run the startup benchmark with and without a saved session; verify there is no regression without one, and record both results
