## 1. Drop previews (situations 2–4)

- [ ] 1.1 Add a failing PlayMode test that drops a table card on the shown hand's tab and on another hand's tab, before and after hosting, and expects it in that hand once and off the table
- [ ] 1.2 Let `StackViewer` give its drop areas a row and slot policy, and add `CardModel.ResolveDropRow`, used on each drag update and on release
- [ ] 1.3 Handle tabs per Decision 5, online and offline, and consume the dragged card once
- [ ] 1.4 Release a row's movements before its hand is switched or removed, or its viewer closes
- [ ] 1.5 Tests: empty space, corner grab, each drawer button, handle, viewer frame, moving between areas, release on the frame of entry, leaving without dropping, hand switched or viewer closed while held and while landing; keep `DrawerButtonDropTests` passing

## 2. Flights for the local player (1, 3, 5–7)

- [ ] 2.1 Add `CardFlight` with tracked endpoints, fixed duration, stagger and cap, face change at the midpoint, press-to-finish and cleanup
- [ ] 2.2 Deal and draw offline and online, with the source pose captured before the deck changes and sent in `DealClientRpc`
- [ ] 2.3 Move menu offline: play, hand, zone, stack
- [ ] 2.4 Starting cards, created directly in the row they land on
- [ ] 2.5 Fly to the tab when the slot is not visible
- [ ] 2.6 Tests: 30-card deal, overdraw, one movement when landing on a row, hand contents mid-flight, hosting mid-flight, last card, destroyed destination, press mid-flight, no leftover flights or translucent cards

## 3. Stacking, snapping and rotation (8–12, 15)

- [ ] 3.1 Expose the landing pose from `CardPlaceHolder` and move to it in a fixed time, including rotation and scale
- [ ] 3.2 Share the stack landing calculation with `CardPlaceHolder` and fly consumed cards and stacks
- [ ] 3.3 Add `ApplyPosition` to `CgsNetPlayable` and move settled-position readers to the logical target
- [ ] 3.4 Tests: still card entering a rotated zone, hosting during a capture, stacking, merging, stack on stack, snapping then acting mid-tween, capture into a rotated zone

## 4. Rows, hands and viewers (13, 14)

- [ ] 4.1 Add `CardRowSlide` and use final positions when choosing slots
- [ ] 4.2 Reconcile `CardDrawer.RebuildHand` and `StackViewer.Sync`, holding list changes while a move is pending
- [ ] 4.3 Tests: sliding, rebuilds during a slide, stable slot choice, duplicates, accepted and rejected moves with the result and list in both orders, an unrelated change in between, an unchanged id sequence, placeholder kept during an update

## 5. Multiplayer (16–19)

- [ ] 5.1 Add the operation id to spawned cards and the registry that pairs it with motions and stand-ins
- [ ] 5.2 Keep a stand-in for dropped cards until the replacement is ready, with a timeout and cleanup
- [ ] 5.3 Add `CardMotion` and announce it from every path in the design's table, including `MoveTableCardServerRpc`, `PlayStackCardsServerRpc` and `AnnounceMotionServerRpc`
- [ ] 5.4 Keep provenance across drag clones and announce cards taken from the table into a hand
- [ ] 5.5 Add each player's side of the table as an endpoint
- [ ] 5.6 Smooth other players' position updates
- [ ] 5.7 Tests: each path in the table for a second player, a remote client playing several starting cards from one stack, payload secrecy, both arrival orders and the host, timeout, disconnect, restart, late arrival, rejected moves, invalid announcements, fast and overlapping drags, hand to hand, four seats with a turned view, no replay on join

## 6. Verification

- [ ] 6.1 Run the full PlayMode and EditMode suites and scan the Editor log
- [ ] 6.2 Play a solo game and a two-player LAN game, checking each situation in the design's table
- [ ] 6.3 Check the demo storyboard still finds the dealt card, and adjust its timing if needed
- [ ] 6.4 Run `openspec validate card-spatial-persistence --strict`
