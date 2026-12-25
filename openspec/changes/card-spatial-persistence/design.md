# Design: Keep Cards Visually Continuous When They Move

## Context

There is one existing movement: a dragged or captured `CardModel` moves to its `PlaceHolder` at 600 px/s (`UpdateForMovingToPlaceHolder`), then `FinishMovingToPlaceHolder` reparents it and notifies the zones. Everything else that moves a card creates a new object at the destination and deletes the old one, in one step.

| # | Situation | Code | Today |
|---|---|---|---|
| 1 | Deal, draw, starting hand | `PlayController.AddCardsToHand`, `CgsNetPlayer.DealServerRpc` | Cards appear leftmost in the hand |
| 2 | Drop on the hand's handle, buttons or empty space | `CardDropArea.OnDrop` → `StackViewer.AddCard` | Vanishes, appears leftmost, no placeholder |
| 3 | Drop on a hand tab | `DrawerViewer.AddCard(card, handIndex)` | Vanishes; only the count changes |
| 4 | Drop on a stack viewer's frame | `StackViewer.OnDrop` | As 2 |
| 5 | Move menu → Play | `PlayController.AddCard`, `AddToDestination` | Appears at the table center |
| 6 | Move menu → hand, zone, stack | `CardZone.AddCard`, `AddToDestination` | Appears, or only the count changes |
| 7 | Starting cards | `PlayController.MoveToPlay` | Appear at their table position |
| 8 | Card dropped on, or snapping onto, a card or stack | `CardModel.OnDrop`/`SnapToGrid`, `CardStack.OnDrop` | Vanishes where it was let go |
| 9 | The new stack merges into an overlapping stack | `CreateCardStack` | Both cards jump to that stack |
| 10 | Stack dropped on a card or stack | `OnDrop(CardStack)` | The target's cards jump into the dropped stack |
| 11 | Snap to grid | `CgsNetPlayable.SnapToGrid` | Jumps up to half a cell |
| 12 | New stack created over a stack | `CreateCardStack` | Merges in at another place |
| 13 | A row gains, loses or reorders cards | Layout group | Neighbors jump |
| 14 | A hand or viewed stack changes | `CardDrawer.RebuildHand`, `StackViewer.Sync` | Every card is recreated |
| 15 | Landing in a rotated zone or a hand | `OnAddCardActions` | Rotation snaps |
| 16 | A client drops a card | `MoveCardToServer` | Invisible until the server respawns it |
| 17 | Another player deals, draws or uses the Move menu | — | No cue |
| 18 | Another player moves a card from table to hand | — | Card vanishes |
| 19 | Another player's piece moves in steps | `OnChangePosition` | Jumps between positions |

Constraints that shape the design:
- `GetLocalHandCardIds`, `HasCards`, `StackViewer` and hosting adoption (`SpawnLocalTable`, `AdoptLocalTable`) read hands and the table from the live `CardModel` children, so state must never wait for an animation.
- Sibling indices in rows are synced, so nothing extra may be inserted into a row.
- Online, the source may be gone before the destination exists: dealing the last card despawns the deck.

## Goals / Non-Goals

**Goals:** every situation above shows continuous movement, offline and online; state, network order and secrecy are unaffected by animations.

**Non-Goals:**
- Things that were not moved: loading decks, search results appearing on the table (except 12), deleting, restarting, joining a game in progress, switching hand tabs.
- A visible location for other players' hands.
- Changing which cards stack, or how the deal and move rules work.
- Sounds, a setting to turn animations off, or changes to the deck editor and card search screens.

## Decisions

### 1. State changes first; a display-only copy animates
`CardFlight` is an `Image` on the card canvas, not a `CardModel`, with raycasts off and no colliders or network object. It is created with a source pose, a destination, and the face to show. The real card already exists at the destination, drawn at `CardPlaceHolder.Opacity`, so it serves as the placeholder without adding a child to any row. When the flight ends, the card returns to full opacity.

*Alternative:* move the real card and update state on arrival. Rejected: hosting, the hand count, or a second action during the animation would see a card in neither place.

Two movements still move the real card and commit on arrival: a card the player dropped, and a dropped card captured by a row. There the card visibly belongs to the movement the player started, and the placeholder flow already keeps it in exactly one place. If the table starts hosting or the hand is switched during one, it lands first.

**One owner per movement.** Cards created by a deal, the Move menu or a start-of-game play never use the capture movement: `PlayController` finds the row at the target position *before* creating the card and creates it in that row, at the slot `FindInsertionIndex` gives, with the row's face and rotation. The flight is then the only animation. `CardModel.OnStartPlayable` keeps its capture check as a fallback for cards that arrive another way, and a card with a flight skips it.

### 2. Endpoints are resolved every frame
A destination is one of: a card, a pose local to the play area, or a UI rectangle (a hand tab). It is converted to a world pose each frame, so flights stay correct while the drawer opens, the hand scrolls, the table pans, or a layout settles. Sources are captured as poses *before* the source is changed. A play-area pose is stored in play area coordinates.

If the destination card is destroyed mid-flight, the flight ends at once. If a destination card in a hand is outside the hand's visible area, including when the drawer is closed, the flight ends at the hand's tab.

### 3. Timing and landing pose
`FlightDuration = 0.3s`, eased out, for any distance. When several cards move together they start `0.06s` apart, or closer so that the last starts within `0.6s`. Every card animates; there is no limit after which cards just appear. The count is the number of cards actually dealt, not the number requested.

`CardPlaceHolder` exposes the landing pose it already calculates for its artwork: position, rotation and world scale. Every movement ends at that pose, not at the placeholder's root, which has neither the rotation nor the snapped position. A move finishes at once only if position, rotation *and* scale already match, so a still card entering a rotated row turns.

Pressing a card whose flight is still going completes that flight and handles the press normally. Starting another move of the card also completes it.

### 4. Drop areas name the row they feed (2, 4)
`StackViewer` tells its drop areas which row they feed and their slot policy:
- **pointer**: the row's viewport, including empty space. The slot is found from the raw pointer position, not from the card's center, which can be far away when the card is held by a corner.
- **leftmost**: the handle, buttons and frame. The slot is always index 0.

Setting the row on pointer enter is not enough, because every drag update recalculates the slot, `CardZone`'s own exit handler clears the placeholder, and enter events reach nested areas child first. So one method, `CardModel.ResolveDropRow`, finds the *innermost* drop area under the pointer and applies its row and policy. It runs on each drag update and again on release, before `CardDropArea.OnDrop` decides anything. `CardZone.OnPointerExitPlayable` leaves the placeholder alone if the pointer is still over an area feeding the same row.

`CardDropArea.OnDrop` already ignores cards with a row placeholder, so the placeholder flow delivers the card exactly once through `CardZone.OnAdd`.

**Rows that go away.** Selecting another hand only deactivates the old row, so its placeholders stay valid and lost-placeholder recovery never runs. Before a hand is switched or removed, or a viewer closes, the row *releases its movements*: cards already landing in it finish landing while its callbacks still apply, and held cards lose their placeholder and resolve again on the next drag update.

### 5. Hand tabs (3)
The tab of the shown hand behaves as a pinned drop area. Another tab adds the card to the end of that hand, consumes the dragged card exactly once, and flies it into the tab. A test showed that hosted tables already do this once, but that before hosting `DrawerViewer.AddCard` throws because there is no `LocalPlayer`. Then, other tabs' hands exist only as local rows, so the card is added to that row.

### 6. Stacks (8–10, 12)
A card consumed by a stack flies from its last pose to the pose where it stacks, which is the one `CardPlaceHolder.LandOnStack` already previews; that calculation is shared. The stack's cards, count and top card update immediately, under the arriving flight. For 10, one flight showing the target's top card, or its back, stands for the whole target. For 12, a flight goes from the requested position to the merged stack.

### 7. Snapping and synced positions (11, 19)
`CgsNetPlayable` gets an `ApplyPosition` hook, matching `ApplyRotation`: the logical `Position` changes immediately while the transform tweens. It is instant before `Start`, while held locally, for the owner's echoed drag updates (for up to a second, the owner ignores positions that it has already moved on from), and for children of rows, which their layout positions. Remote drag updates retarget a short tween (`0.1s`).

Code that needs the settled place must not read a tweening transform. `SnapToGrid`, `MoveCardToServer`, `FindAutoStackTarget`, `SeedLocalState` and stack overlap checks use the logical target while a tween is active. Dropping and grabbing stop the tween.

### 8. Rows slide without changing layout (13)
A `CardRowSlide` component on rows implements `ILayoutGroup` and is ordered after the row's layout group, so uGUI's `LayoutRebuilder` runs it right after the group assigns final positions. The horizontal pass handles only x and the vertical pass only y, and a rebuild during a slide continues from where the cards are drawn. It records those final positions, moves each known child back to where it was drawn, and eases it to its final position. New children start at their final position. Anything choosing a slot (`FindInsertionIndex`, `CalculateLandingPosition`) reads the recorded final positions, so a mid-slide row never flips the chosen slot. Row resizing and scrolling must not trigger slides: positions are compared relative to the row's content.

### 9. Hands and viewers are reconciled, not rebuilt (14)
`RebuildHand` and `StackViewer.Sync` match existing `CardModel`s to the new list by `ViewerSourceId`, keep and reorder matches, remove extras and create missing ones. Duplicates match from the end, like `TryRebaseHandEdit`. Placeholders are not cards and are left alone, so an update during a drag no longer destroys the placeholder. `CardModel.Index` is refreshed for every viewer card.

**Pending moves.** Today an accepted move leaves the model locked because replication replaces it; reconciling removes that guarantee. A move's result and the replicated list can arrive in either order, and unrelated changes can come between them. So the result decides which *model* leaves, and the list decides the contents:
- While any move from the row is pending, list changes are recorded but not applied. Results are reliable, so this ends; on disconnect all pending moves are rejected.
- A hand also changes locally before the server knows, once per dealt card or drag. Applying the server's list after only some of those edits would remove and recreate cards. So the client counts the hand operations it sends, and the server counts those it has processed in a `NetworkVariable` on the same player object, which arrives together with the list. A hand reconciles only when the counts match, once per frame, and also when an operation was rejected without a list change.
- **Accepted:** that exact model is removed, whatever the list says. If list changes were recorded, the row then reconciles with the latest one. If none were, nothing more happens until the list changes, since the list is still stale.
- **Rejected:** the model unlocks, then the row reconciles with the latest recorded list, if any.
- An unchanged id sequence does not skip these steps; only an idle row may return early.

An unrelated change that arrives between an acceptance and its list update can briefly show the moved card again. The list update that follows removes it.

### 10. Multiplayer: every mutation path announces its motion (1, 5–10, 16–18)
A `CardMotion` describes one card: a source, a destination, what to show, a delay, and the id of the operation that created a card at the destination, if any. Endpoints are a play-area pose or the actor's hand. The server sends an array of them to every client, on the actor's player object, which identifies the actor.

The paths do not all pass through one server call, so each states who announces it:

| Path | Today's requests | Announced by |
|---|---|---|
| Deal, draw | `DealServerRpc` | Server, after dealing, with the actual cards dealt |
| Move menu from a hand, viewer or stack | `MoveHandCardServerRpc`, `MoveStackCardServerRpc` | Server, when accepted |
| Move menu from the table or a zone | Separate add and delete | New combined `MoveTableCardServerRpc`, like the two above, so that it is accepted or rejected as a whole |
| Starting cards | Separate create and remove | New `PlayStackCardsServerRpc`, one per source stack |
| Card stacked by dropping or snapping | `InsertServerRpc` or `CreateCardStackServerRpc`, plus delete | Actor, `AnnounceMotionServerRpc` |
| Stack dropped on a card or stack | One insert per card, plus delete | Actor, one `AnnounceMotionServerRpc` for the whole stack |
| Table card dropped into a hand | `EditHandServerRpc` | Actor, `AnnounceMotionServerRpc` |

`PlayStackCardsServerRpc` takes all of a stack's starting cards at once, each with its index, card id, position and rotation. One request per card would shift the indices of the others. If another player changed the stack in the meantime, the server finds each card again by its id, since copies of a card are interchangeable. It then creates the cards and removes them from the stack in descending index order. It plays none of them if one is no longer in the stack, and announces one motion with a source and destination per card.

`AnnounceMotionServerRpc` only describes a movement; it never changes cards. The client gives the source object and both poses. The server accepts only finite poses on the play area, and only the sender's own hand as a hand endpoint, and it chooses what to show (Decision 11). If the source object is already gone when the request arrives, the motion shows a card back.

Server-side source poses are read before the source changes, so a deck emptied by the move still has one. The actor does not play the announced motion for operations it already animated; it recorded its own source pose under the operation id. For the server-run paths it starts its flight when the result or `DealClientRpc` arrives. Dealt ids still arrive only in that owner-only call. Rejected moves announce nothing.

**Rendezvous.** No order is assumed between a player's RPC, a card's spawn, and its network variables, even though NGO's reliable delivery usually provides one. A created card carries the actor and operation id in a network variable set *before* `Spawn`, so the spawn message itself identifies it. A card is *ready* when it is spawned, its id resolves to a card, it is under its container, and it has started. A small registry pairs operations with ready cards:
- Either side may arrive first. The registry keeps the first for the second, and pairing twice does nothing.
- A motion whose card is not ready within 1 second plays to the pose instead, or is dropped if it has none.
- The operation id is only an actor's pairing key; it carries no meaning to other players and grants nothing.

**Stand-ins (16).** `MoveCardToServer` leaves a stand-in showing the card, moving to its landing pose. It is removed in the frame in which the card with its operation id is ready, which stays hidden until then for the actor. If that takes 5 seconds, the stand-in is removed; a late card then simply appears. Disconnecting, restarting and leaving the table remove all stand-ins, flights and registry entries. The host uses the same path, where the card may be ready before the request returns.

**Table to hand (18).** The original card is deleted when it is lifted, and the shared placeholder may never have existed, for example on a fast drag or while another card is being dragged. So each dragged card keeps its *provenance* across `CreateDrag`: where it was first lifted (table, row, stack or hand) and its table pose there. The motion starts at the last placeholder pose this card shared, or else at the pose where it was lifted. A card lifted from a hand, or from a viewer, announces nothing when dropped into a hand, even if it crossed the table.

*Alternative:* have the server infer motions from deletes and inserts. Rejected: it cannot group a merged stack or tell a move from an unrelated change.

### 11. Secrecy
The guarantee covers **the new motion data and what flights draw**. It does not cover data CGS already replicates: `CardModel` ids and `CardStack` card lists are sent to every client today, whichever way up the cards are. Changing that is a separate, larger change.

A motion carries an art id only if the server finds the card face up at **both** endpoints. If either endpoint is a hand or a facedown stack, the card is facedown, or the server cannot tell, it carries only a custom card back id, using the whitelist of `CardPlaceHolderState`: ids in `CardBackFaceImageSprites`, never the other face of a double-faced card. The server derives this from its own state: the source card's face, the stack's top face, the destination's face rule, and for a merged stack its top card only. A stack card other than the visible top one counts as facedown. Clients never send a face or art id in a motion.

The acting player sees the source face, then the destination face from the midpoint, so cards dealt from a facedown deck turn over on the way to the hand.

### 12. Other players' hands
A seat's angle turns the *mat* so that the seat's side is at the bottom of its player's screen. The direction toward that player, in mat coordinates, is therefore "down" turned by the **inverse** of `GamePlayPlayerRotations[seat % count]`. Another player's hand is the point where that direction from the center meets the mat's edge, converted to the world with the observer's own mat transform, so it stays right when the observer has turned the mat. Flights fade out as they reach it and fade in as they leave it. Games with no player rotations use the bottom edge for everyone.

### 13. Phasing
The work ships in five steps, each with tests: drop previews; flights for the local player; stacking, snapping and rotation; rows; multiplayer. Until the last step, online games keep today's behavior for other players.

## Risks / Trade-offs

- [Animations leak objects or leave cards translucent] → Opacity is restored in one place on completion, interruption and destruction; tests assert it, and that no flights remain.
- [A tweening transform is read as state] → Decision 7 lists the readers; tests snap, then act mid-tween.
- [Slides interfere with a row's own drag reordering] → The held card is excluded from sliding, and slots use final positions.
- [Reconciling keeps a stale card] → Tests cover duplicates, pending moves, rejected moves, flipped viewer cards and reordering.
- [A motion reveals a secret] → Decision 11 is applied only on the server; tests inspect the serialized payload.
- [Large deals or deck merges create many flights] → A merged stack is one flight, and flights are single images that are destroyed on landing.
- [Held list changes make a row lag while a move is pending] → It lasts one round trip, and ends on disconnect.
- [An actor announces a false motion] → It is only a picture: endpoints are checked and the server chooses the art.
- [Face-up stacks show the new top card before the flight lands] → Accepted: the stack is the placeholder.
- [Mixed CGS versions at one table] → RPC changes already require matching versions; stated in the proposal.

## Migration Plan

No data migration. Each phase can be reverted on its own.

## Open Questions

None. The two product choices, nearest slot in the hand and other players' side of the table, were decided by the maintainer.
