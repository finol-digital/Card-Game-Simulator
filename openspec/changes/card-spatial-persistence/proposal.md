# Keep Cards Visually Continuous When They Move

## Why

Cards often "teleport": they vanish from one place and appear in another with no movement in between. Dealing from the deck makes cards pop into the hand, and dropping a card on the hand's handle, buttons or empty space makes it jump to the far left. Players lose track of which card went where, and in multiplayer they often cannot tell that another player moved a card at all. Issue #184 asks for this animation.

## What Changes

- Dropping a card anywhere on a hand or an open stack viewer shows a placeholder in the slot that will take it, and the card moves there.
  - Over the card row, including its empty space, the slot is the one nearest the pointer. Over the handle, buttons and frame, it stays the leftmost slot.
- Cards that are dealt, drawn, moved with the Move menu, or played at the start of a game fly from their source to their destination.
- Cards that join a stack, are captured by a zone, or snap to the grid move and turn into place instead of jumping.
- The other cards in a hand, row or stack viewer slide to their new slots. Hands and stack viewers keep their existing cards when their contents change, rather than recreating all of them.
- In multiplayer, a dropped card stays visible until the server's copy replaces it, and all players see where moved cards came from and went. Cards going to or from another player's hand fly to or from that player's side of the table.
- The new movement data keeps cards secret: unless a card is face up in public at both ends, only its back is shown and the movement does not identify it.
- Movement takes a fixed, short time at any distance, replacing the fixed speed that is slow on large screens.
- Fix dropping a table card on a hand tab before the table is hosted, which fails with an error and does not add the card to the hand.

## Capabilities

### New Capabilities
- `card-movement-animation`: How cards visibly move between containers, including timing, interruption, stacking, snapping, sliding neighbors, multiplayer visibility and secrecy.
- `card-drop-preview`: Where a card dropped on a hand, hand tab or stack viewer lands, and the placeholder that shows it.

### Modified Capabilities
- `card-zone-capture`: The capture movement also turns the card and has a fixed duration. Cards that are created over a zone, rather than dropped, start inside it and are shown moving there from their source.

## Impact

- `Assets/Scripts/Cgs/CardGameView/Multiplayer/` — new `CardFlight`; changes to `CardModel`, `CardPlaceHolder`, `CardStack`, `CardZone` and `CgsNetPlayable`.
- `Assets/Scripts/Cgs/CardGameView/` — `CardDropArea`, `Viewer/StackViewer`.
- `Assets/Scripts/Cgs/Play/` — `PlayController`, `MoveMenu`, `Drawer/CardDrawer`, `Drawer/DrawerViewer`, `Multiplayer/CgsNetPlayer`.
- Multiplayer: new and changed RPC signatures, so all players at a table need the same CGS version. Spawned cards gain one network variable that pairs them with the move that created them, and players gain one that counts processed hand operations. No saved-data changes.
- The demo video's timing may need adjusting, since it waits for dealt cards.
