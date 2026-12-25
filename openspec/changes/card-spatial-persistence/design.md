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

The one exception is the existing drag landing, where the real card moves to its placeholder. That stays, because the player is already holding it and its state change already waits for landing.

### 2. Endpoints are resolved every frame
A destination is one of: a card, a pose local to the play area, or a UI rectangle (a hand tab). It is converted to a world pose each frame, so flights stay correct while the drawer opens, the hand scrolls, the table pans, or a layout settles. Sources are captured as poses *before* the source is changed. A play-area pose is stored in play area coordinates.

If the destination card is destroyed mid-flight, the flight ends at once. If a destination card in a hand is outside the hand's visible area, including when the drawer is closed, the flight ends at the hand's tab.

### 3. Timing
`FlightDuration = 0.3s`, eased out, for any distance. Several cards start `0.06s` apart, with total stagger capped at `0.6s`. The existing move to a placeholder uses the same duration, easing from where the card was dropped, and also interpolates to the placeholder's rotation and world scale (15). Zero-distance moves finish immediately.

Pressing a card whose flight is still going completes that flight and handles the press normally. Starting another move of the card also completes it.

### 4. Drop areas name the row they feed (2, 4)
`ICardDropHandler` handlers that own a row expose it. When a dragged card enters one of `StackViewer`'s drop areas, `CardDropArea` sets the card's `PlaceHolderCardZone` to that row. `CardDropArea.OnDrop` already ignores cards with a row placeholder, so the existing placeholder flow delivers the card exactly once through `CardZone.OnAdd`.

A drop area either follows the pointer (the row's own viewport, including empty space) or is pinned to the leftmost slot (handle, buttons, frame). Leaving the area for another part of the same viewer keeps the placeholder in the row. If the viewer closes or the hand changes mid-drag, the placeholder is recovered by the existing lost-placeholder path.

### 5. Hand tabs (3)
The tab of the shown hand behaves as a pinned drop area. Another tab adds the card to the end of that hand, consumes the dragged card exactly once, and flies it into the tab. The suspected duplicate is reproduced with a failing test first. Offline, other tabs' hands exist only as local rows, so the card is added to that row rather than through `LocalPlayer`.

### 6. Stacks (8–10, 12)
A card consumed by a stack flies from its last pose to the pose where it stacks, which is the one `CardPlaceHolder.LandOnStack` already previews; that calculation is shared. The stack's cards, count and top card update immediately, under the arriving flight. For 10, one flight showing the target's top card, or its back, stands for the whole target. For 12, a flight goes from the requested position to the merged stack.

### 7. Snapping and synced positions (11, 19)
`CgsNetPlayable` gets an `ApplyPosition` hook, matching `ApplyRotation`: the logical `Position` changes immediately while the transform tweens. It is instant before `Start`, while held locally, for the owner's echoed drag updates, and for children of rows, which their layout positions. Remote drag updates retarget a short tween (`0.1s`).

Code that needs the settled place must not read a tweening transform. `SnapToGrid`, `MoveCardToServer`, `FindAutoStackTarget`, `SeedLocalState` and stack overlap checks use the logical target while a tween is active. Dropping and grabbing stop the tween.

### 8. Rows slide without changing layout (13)
A `CardRowSlide` component on rows implements `ILayoutGroup` and is ordered after the row's layout group, so it runs right after the group assigns final positions. It records those final positions, moves each known child back to where it was drawn, and eases it to its final position. New children start at their final position. Anything choosing a slot (`FindInsertionIndex`, `CalculateLandingPosition`) reads the recorded final positions, so a mid-slide row never flips the chosen slot. Row resizing and scrolling must not trigger slides: positions are compared relative to the row's content.

### 9. Hands and viewers are reconciled, not rebuilt (14)
`RebuildHand` and `StackViewer.Sync` match existing `CardModel`s to the new list by `ViewerSourceId`, keep and reorder matches, remove extras, and create missing ones. Duplicates match from the end, like `TryRebaseHandEdit`, and when one copy of a duplicate must go, a copy with a pending move goes first. Placeholders are not cards and are left alone, so an update during a drag no longer destroys the placeholder. `CardModel.Index` is refreshed for every viewer card.

A kept model whose move is still pending stays locked until its result arrives.

### 10. Multiplayer: the server announces motions (1, 5, 6, 16–18)
After an accepted deal or move, the server sends one `CardMotion` RPC to every client:

- actor client id and request id
- source and destination, each a play-area pose, a network object, or a player's hand
- cards: a count, and per card a face-up art id only when it is allowed (Decision 11)

RPCs and spawns are both reliable and ordered, so the motion is sent after the spawn. If a destination object still cannot be resolved, the client waits up to 1 second and then uses the pose, or drops the motion. Server-side source poses are read before the source is changed, so a deck emptied by the move still has one.

The acting client recorded its own source pose under the request id (for example the card in its hand or stack viewer) and uses it instead of the public one. Its hand destination is the new card in its own drawer; the dealt ids still arrive only in the owner-only `DealClientRpc`. Rejected moves announce nothing and drop the recorded pose, and records also expire.

For 16, `MoveCardToServer` leaves a stand-in at the drop pose showing the card. The spawn request carries a request id, and once the replacement has spawned the server replies to the owner with its object reference, which removes the stand-in. The stand-in is removed after 5 seconds in any case, so a failed spawn cannot leave a phantom card.

For 18, when a table card is dropped into a hand, the acting client reports the last table pose at which it shared a placeholder, and the server announces it as a motion from there to that player's hand. Cards that never left the hand area announce nothing.

*Alternative:* a source-pose NetworkVariable on every card. Rejected: late joiners would replay old motions, and stacks and hands have no spawned card.

### 11. Secrecy
A motion carries an art id only if the card is face up at **both** public endpoints. If either endpoint is a hand or a facedown stack, or the card is facedown, it carries only the custom card back id, under the same rule as `CardPlaceHolderState` (double-faced backs are never sent). The server decides this; clients cannot request a face.

The acting player sees the source face, then the destination face from the midpoint, so cards dealt from a facedown deck turn over on the way to the hand.

### 12. Other players' hands
Another player's hand is a point at the play mat edge on their side: from the center, `GamePlayPlayerRotations[seat % count]` applied to "down", clamped to the mat. Flights fade out as they reach it and fade in as they leave it. Games with no player rotations use the bottom edge for everyone.

### 13. Phasing
The work ships in five steps, each with tests: drop previews; flights for the local player; stacking, snapping and rotation; rows; multiplayer. Until the last step, online games keep today's behavior for other players.

## Risks / Trade-offs

- [Animations leak objects or leave cards translucent] → Opacity is restored in one place on completion, interruption and destruction; tests assert it, and that no flights remain.
- [A tweening transform is read as state] → Decision 7 lists the readers; tests snap, then act mid-tween.
- [Slides interfere with a row's own drag reordering] → The held card is excluded from sliding, and slots use final positions.
- [Reconciling keeps a stale card] → Tests cover duplicates, pending moves, rejected moves, flipped viewer cards and reordering.
- [A motion reveals a secret] → Decision 11 is applied only on the server; tests inspect the serialized payload.
- [Large deals or deck merges create many flights] → A merged stack is one flight; a deal shows at most 20 flights and the rest appear directly.
- [Face-up stacks show the new top card before the flight lands] → Accepted: the stack is the placeholder.
- [Mixed CGS versions at one table] → RPC changes already require matching versions; stated in the proposal.

## Migration Plan

No data migration. Each phase can be reverted on its own.

## Open Questions

None. The two product choices, nearest slot in the hand and other players' side of the table, were decided by the maintainer.
