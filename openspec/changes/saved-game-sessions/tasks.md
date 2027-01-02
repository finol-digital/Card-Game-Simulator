# Tasks

## 1. Session model and storage

- [x] 1.1 Add the `GameSession` model and version 1 JSON (design D1); verify with tests for round trip, unknown fields, and a newer version
- [x] 1.2 Add `GameSessionStore` with two alternating files per session, last session, list, and a limit of 10 per game; verify with tests for an interrupted write at every step including the first after recovery, one and both files damaged, one file of a newer version, pruning, and an unwritable folder
- [x] 1.3 Add the single ordered writer and synchronous flush (design D3); verify with a test that blocks the worker on an older save, flushes a newer one, and reloads the newer
- [x] 1.4 Delete sessions with their game and move them when a game's ID changes; verify with tests for both, and that an exported game contains no session
- [x] 1.5 Document the format and folder in `developer-docs/saved-sessions.md` and link it from `AGENTS.md` if needed; verify the example in it loads in a test
- [x] 1.6 Compile the store into a non-Editor player build; verify the build succeeds and uses the persistent data folder

## 2. Capture and automatic saving

- [x] 2.1 Deal on the server in one step, track cards that guests hold, and reset all hands, points and decks on the server when restarting (design D3); verify with host-and-client tests for disconnecting right after a deal and during a drag, and for a guest restart with several filled hands
- [x] 2.2 Add `GameSessionCapture` for an offline table: boards, stacks, cards, zones, dice, counters, hands, points, and order across piece types; verify with a test that checks each field and interleaved overlapping pieces
- [x] 2.3 Capture a hosted table, including every guest's seat, hands and piece ownership; verify with a host-and-client test
- [x] 2.4 Add a test that fails when a networked variable of a piece or player is neither captured nor listed as excluded; verify it fails for a deliberately added variable
- [x] 2.5 Add `GameSessionRecorder` with the 2-second compare, waiting while pieces move, and worker-thread writes; verify with tests that changes are saved within 5 seconds, no change writes nothing, an empty table creates nothing, a drag by the host or a guest never saves a card twice or not at all, and a flush while a dropped card is landing keeps the last complete save, and an earlier guest hand edit does not stop later saves
- [x] 2.6 Flush on background and focus loss and keep recording; flush and close on quit, leaving and network shutdown; verify with a test for each that the saved table is the latest one, and that a change after returning from the background is saved
- [x] 2.7 Begin a new session on a new game and on restart, as a boundary on the server whoever asks; verify that both the old and new saves are correct and late hand edits are ignored
- [x] 2.8 Report a failed save once and retry after later changes; verify with a test
- [x] 2.9 Measure capture with 500 cards on a phone and record it in `developer-docs/saved-sessions.md` (about 1.8 ms on a Pixel 11 Pro XL, too close to 2 ms to say that the target is met; accepted without the fallback in design D3)

## 3. Restore

- [x] 3.1 Add `GameSessionRestore` for an offline table, without merging stacks or showing start prompts; verify that capture, restore, capture gives an equal session, including zones, layering, hand names, and current deck
- [x] 3.2 Handle missing cards, boards and zones, and continue those under a new session; verify with tests for the count shown and the unchanged original, including when the original is the oldest of 10
- [x] 3.3 Fall back to a new game when restoring fails part-way; verify with a test that injects a failure
- [x] 3.4 Keep hand names, held seats and piece order when hosting adopts the table; verify by restoring, hosting on the LAN, capturing, and comparing
- [x] 3.5 Rebuild the offline table when the network shuts down after adoption; verify with a test that fails lobby creation after a successful host start and compares hands, pieces and the save

## 4. Single-player

- [x] 4.1 Add the per-game Load Last Session choice and ask before start decks; verify with tests for Yes, No, Always, Never, dismissal, no session, and hosting waiting for the answer
- [x] 4.2 Add the Always, Ask and Never dropdown to the play settings menu and prefab; verify with tests that it shows, changes and applies per game
- [x] 4.3 Make the startup benchmark and demo recording always start a new game and save nothing; verify with their existing tests and a session present
- [x] 4.4 Add the prompt, setting and error messages to every shipped language and the inventory; verify with `python tools/localization/validate.py` and the localization tests
- [x] 4.5 Explain the setting in its tooltip, since the in-app play help only lists controls, and update the `docs/how-to-play` text for single-player per `developer-docs/player-documentation.md`; verify with `npm --prefix edge-worker test`

## 5. Seats

- [x] 5.1 Add the held-seat registry, fed by loaded sessions and leaving guests and cleared by restart; verify with host-and-client tests, including that stopping the host does not add seats, that a guest with only points keeps their index while someone else joins, and that an unused seat is freed
- [x] 5.2 Add the installation secret and per-table key, sent only to the server; verify with tests that keys differ between tables, survive a restart and a copied session, and are not replicated to other guests
- [x] 5.3 Decide the seat before rotation, decks and hands, and restore a recognized guest; verify with tests for a dropped connection, a reloaded session, a restart before disconnecting, and seats rejoined out of order
- [x] 5.4 Ask the host about unrecognized guests and show the guest a waiting message; verify with tests for accept, decline, dismissal, a guest leaving while waiting, and two waiting guests
- [x] 5.5 Transfer the seat's pieces that are still host-owned; verify with ownership tests, including a piece that someone else took
- [x] 5.6 Localize the seat messages and describe the join order in `developer-docs/multiplayer-debugging.md`; verify with the localization validator

## 6. Lobby

- [ ] 6.1 Add `SessionLoadMenu` and its prefab, with dates, players, and mouse, touch, keyboard and gamepad use; verify with tests and by using it with only a gamepad
- [x] 6.2 Add Load Session to the Lobby menu, hosting the chosen session with the current connection type and password; verify with tests for LAN, no sessions, closing the list, an invalid password, and failed hosting
- [x] 6.3 Localize the new text and update the `docs/how-to-play` text for multiplayer; verify with the localization validator and `npm --prefix edge-worker test`
- [x] 6.4 Check the lobby and play settings layouts in the longest shipped language on phone and desktop sizes; verify from screenshots that no text is cut off

## 7. Integration checks

- [ ] 7.1 Run all PlayMode tests, the Editor log scan, and `python3 tools/ci/rider_inspections.py`; verify that all pass
- [ ] 7.2 On an iOS or Android device, change the table, switch apps, end CGS, and reopen it; verify the table is restored
- [ ] 7.3 In a web build, change the table, wait 5 seconds, close the tab, and reopen; verify the table is restored, or add the sync from design D4
- [ ] 7.4 With two devices, play over the Internet, end the host's app, load the session from the Lobby menu, and rejoin; verify the guest's seat, hand and pieces return
- [x] 7.5 Run the startup benchmark with and without a saved session; verify there is no regression without one, and record both results
