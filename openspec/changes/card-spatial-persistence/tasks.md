## 1. Drop previews (situations 2–4)

- [ ] 1.1 Add a failing PlayMode test that drops a table card on the shown hand's tab and on another hand's tab, before and after hosting, and expects it in that hand once and off the table
- [ ] 1.2 Let `StackViewer` expose its row to `CardDropArea`, with each area either following the pointer or pinned to the leftmost slot; set `PlaceHolderCardZone` from it on enter and clear it on leaving the viewer
- [ ] 1.3 Handle tabs per Decision 5, online and offline, and consume the dragged card once
- [ ] 1.4 Tests: empty space, each drawer button, handle, viewer frame, leaving without dropping, viewer closed mid-drag; keep `DrawerButtonDropTests` passing

## 2. Flights for the local player (1, 3, 5–7)

- [ ] 2.1 Add `CardFlight` with tracked endpoints, fixed duration, stagger and cap, face change at the midpoint, press-to-finish and cleanup
- [ ] 2.2 Deal and draw offline and online, with the source pose captured before the deck changes and sent in `DealClientRpc`
- [ ] 2.3 Move menu offline: play, hand, zone, stack
- [ ] 2.4 Starting cards
- [ ] 2.5 Fly to the tab when the slot is not visible
- [ ] 2.6 Tests: hand contents mid-flight, hosting mid-flight, last card, destroyed destination, press mid-flight, no leftover flights or translucent cards

## 3. Stacking, snapping and rotation (8–12, 15)

- [ ] 3.1 Move to placeholders in a fixed time, including rotation and scale
- [ ] 3.2 Share the stack landing calculation with `CardPlaceHolder` and fly consumed cards and stacks
- [ ] 3.3 Add `ApplyPosition` to `CgsNetPlayable` and move settled-position readers to the logical target
- [ ] 3.4 Tests: stacking, merging, stack on stack, snapping then acting mid-tween, capture into a rotated zone

## 4. Rows, hands and viewers (13, 14)

- [ ] 4.1 Add `CardRowSlide` and use final positions when choosing slots
- [ ] 4.2 Reconcile `CardDrawer.RebuildHand` and `StackViewer.Sync`
- [ ] 4.3 Tests: sliding, stable slot choice, duplicates, pending and rejected moves, placeholder kept during an update

## 5. Multiplayer (16–19)

- [ ] 5.1 Keep a stand-in for dropped cards until the replacement spawns, with a timeout
- [ ] 5.2 Add `CardMotion` and announce deals, moves and stacking from the server; use recorded sources for the acting player
- [ ] 5.3 Report cards taken from the table into a hand
- [ ] 5.4 Add each player's side of the table as an endpoint
- [ ] 5.5 Smooth other players' position updates
- [ ] 5.6 Tests: payload secrecy, stand-in replaced once and timed out, motions for a second player, rejected moves, no replay on join

## 6. Verification

- [ ] 6.1 Run the full PlayMode and EditMode suites and scan the Editor log
- [ ] 6.2 Play a solo game and a two-player LAN game, checking each situation in the design's table
- [ ] 6.3 Check the demo storyboard still finds the dealt card, and adjust its timing if needed
- [ ] 6.4 Run `openspec validate card-spatial-persistence --strict`
