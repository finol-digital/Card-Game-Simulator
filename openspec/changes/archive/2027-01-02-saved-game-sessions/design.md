# Design

## Context

See proposal.md for motivation. What shapes the approach:

- A solo table starts local and is then hosted on the LAN by `PlayController.HostSoloTableWhenReady`. The host keeps what is already there through `CgsNetPlayer.AdoptLocalTable` and `PlayController.SpawnLocalTable`. "Single-player" is therefore an offline table for a moment and a hosted one afterward.
- State lives in two places depending on `IsSpawned`/`IsOnline`, but the public properties of `CgsNetPlayable` and its subclasses already hide that. Hands do not: offline they are in `CardDrawer`, online in each `CgsNetPlayer`'s `_handCards`.
- Some moves are in neither place for a while on the host. `DealServerRpc` removes cards from the deck, and the guest then adds them to their hand with another RPC. When a guest drags a card out of a hand or stack viewer, the host removes it at the start of the drag and learns of it again at the drop.
- `_sentHandEdits` counts only on the sending client, so `HasUnconfirmedHandEdits` means something only for the local player.
- A restart despawns the table on the server first; each client then clears its own drawer. The server's `_handCards` are not reset.
- Table pieces have `DontDestroyWithOwner`, so they outlive a guest's connection. The player object, and with it the hand, does not.
- Boards come from decks. Zones come only from the game definition, and players cannot move them.
- `CreateCardStack` merges overlapping stacks, and `ResetPlayArea` resets points.
- The `AlwaysLoadStartDecks:<game id>` choice, three-answer `Dialog.Ask`, and play settings toggle are an existing pattern to copy.
- `optimize-startup-performance` has a budget for a playable single-player table.

## Goals / Non-Goals

**Goals:**
- One capture path and one restore path for both modes.
- Saving that cannot be missed by future features that change the table.
- No measurable stutter on phones, and no added time to a playable table when there is no session.

**Non-Goals:**
- Recovering a hosted session on a guest's device if the host never returns.
- Restoring camera position, open viewers, or unfinished prompts.
- Hiding saved hands from the owner of the device that holds the file.

## Decisions

### D1: A plain session model, separate from Unity objects

`GameSession` is a serializable C# model under `Assets/Scripts/Cgs/Play/Sessions/`, with three collaborators: `GameSessionCapture` (table to model), `GameSessionRestore` (model to table) and `GameSessionStore` (model to disk). Only capture and restore know about Unity; the model and store are tested without a scene.

```json
{
  "version": 1, "id": "<guid>", "tableId": "<guid>", "sequence": 42, "gameId": "...", "savedAt": "<UTC>", "appVersion": "...",
  "soloDeckLoads": 1,
  "seats": [ { "index": 0, "playerKey": null, "name": "...", "points": 20, "currentDeck": 0,
               "currentHand": 0, "hands": [ { "name": "Hand", "cards": ["id"] } ] } ],
  "boards": [], "stacks": [], "cards": [], "dice": [], "counters": []
}
```

- Positions and sizes are in inches on the play mat, not pixels, so they do not depend on the screen or `PixelsPerInch`. Rotations are degrees.
- `currentDeck` is an index into `stacks`; each piece has an `ownerSeat`.
- Each piece on the mat has an `order`: its rank among all pieces there, of every type, so a card under a stack stays under it. Restoring creates and then hosting spawns pieces in that order, not type by type (zones still come first).
- Stacks keep their `GameContentLabel`, so translated deck names still work.
- A card in a zone stores the zone's index, type and name, its place in the row, and also its position on the mat. If the zone no longer matches, the mat position is used.
- Unknown fields are ignored. A `version` above the supported one is not loaded.

*Alternatives:* replaying a log of actions needs determinism that CGS lacks. Netcode's own serialization is binary, tied to the build, and absent offline.

### D2: The host is the only writer

The offline player or the server captures; guests never do. The host has every hand and the final order of every stack, so nothing needs merging. Saving on guests too would survive the loss of the host's device, but would replace the guest's own last session and keep other players' hands on their device. The maintainer confirmed this trade-off.

### D3: Poll and compare, instead of marking changes

A `GameSessionRecorder` on the play screen captures every 2 seconds, serializes, and writes only if the text differs from the last write, ignoring `savedAt` and `sequence`. Any change is included, no matter which code made it. Hooks in every mutator would be cheaper but fail silently when one is forgotten, and losing a game is the failure this change exists to prevent.

To keep it cheap: reuse lists for `GetComponentsInChildren`, read each player's hands once per capture (`HandCards` is slow, so read IDs directly), and serialize and write on a worker thread, except on the web, which has none. Target: under 2 ms of main-thread time per capture with 500 cards on the reference phone. If that fails, spread the capture over frames and discard it if the table changed meanwhile. The measured cost, about 1.8 ms on a Pixel 11 Pro XL, was accepted without this.

**Complete captures.** A capture runs late in a frame, when RPCs that arrived together have all been applied, and must find every card exactly once:
- *Deals*: the server moves cards from the deck to `_handCards` in the same call. The client callback only shows them arriving and sends no hand edit.
- *Cards a guest is holding*: the guest reports when it starts and stops holding cards, in order with its other RPCs. While it holds, the server remembers each card it removes for that guest, with its source and index. Captures put those cards back at their source, or in the guest's hand if the source is gone. So do held seats, when a guest disconnects mid-drag. Each card is forgotten when the server adds it where the guest dropped it, and the remembered places of the others are updated for that, and the whole list is cleared when the guest stops holding. Cards are matched by ID, so if a guest holds two copies of a card from different places, drops one and then disconnects, the other copy can go back to the first one's place. No card is lost or doubled.
- *The local player*: capture is skipped while the host itself is dragging, has a card still landing after its drop, has a card with `IsMovePending`, or has unconfirmed hand edits, and is retried on the next frame at rest. Guests never block a capture.

If an interruption arrives while a capture would be skipped, the last complete save stands.

**One ordered writer.** Each capture is an immutable text with an increasing `sequence`. One writer handles them in order and replaces a waiting older capture with a newer one. A flush captures, waits for a write in progress, then writes on the calling thread. A late worker can therefore never replace a newer save.

**When to flush.** On `OnApplicationPause(true)`, focus loss on mobile and web, quit, `BackToMainMenu`, before `CgsNetManager` shuts down, and before a restart. `CgsNetManager.OnApplicationQuit` also stops the network, so the flush runs from the manager's own shutdown path rather than depending on callback order. That path must include the direct `Shutdown()` call when creating a lobby fails.

**When to close.** Only leaving the table, quitting and network shutdown close the recorder, so that despawning never saves an empty table. Going to the background or losing focus flushes and keeps recording.

**Restart.** The server treats it as a boundary, whoever asked: flush the old session, stop recording, despawn, reset every player's hands, hand names, points, current deck and held cards on the server, clear held seats, then begin a new session. Hand edits carry the restart count that the client last saw, and the server ignores those from before the restart.

### D4: Files

`<data path>/sessions/<safe game id>/<session id>.a.json` and `.b.json`. The data path is chosen with the same `#if` as `UnityCardGame.GamesDirectoryPath`, because `PreviewProfile` exists only in the Editor and macOS demo builds. It is read on the main thread before any storage work. Tests use their own root.

- Saves alternate between the two files: always overwrite the one that does not hold the newest readable save. Reading takes the readable one with the highest `sequence`. There are no renames, so at every moment one complete save exists, including on the first write after recovering from a damaged file. A partly written file is not valid JSON and is skipped.
- The last session is the one with the newest `savedAt` in a readable file. There is no separate index that could disagree.
- Keep 10 per game, pruned when a new session is first written. Files of a newer version are neither counted nor pruned. A session with a file of a newer version is not offered at all, even if its other file is readable, so it is never continued and that file is never overwritten. An original that a kept session replaces because something was missing (D5) is also kept, in addition to the 10.
- `CardGameManager.Delete` removes the folder. The move in `UnityCardGame.ReadProperties` when a game's ID changes also moves the sessions folder, or its sessions one by one if the new folder exists, without overwriting any, and the folder rather than the `gameId` field decides which game a session belongs to.
- On the web, the data folder is in IndexedDB and is written back asynchronously. Verify that a save survives closing the tab, and request a sync if it does not.

*Alternative:* inside the game's folder. Export copies that folder, and updates replace it.

### D5: Restore to an offline table, then host as today

Restoring always builds a local table first. Single-player then continues with `HostSoloTableWhenReady`, and the Lobby calls `StartHost` after restoring. `AdoptLocalTable` spawns everything in both cases, so there is no second, networked restore path.

`AdoptLocalTable` needs two additions: saved hand names, which it now replaces with defaults, and the held seats, which it passes to the seat registry (D6).

Restore uses `ResetPlayArea` (zones and mat), then creates pieces with `autoStackCards: false` and the `CardZone` insertion path, then hands through `CardDrawer`, then points. It does not go through `LoadDeck` or `DecksCallback`, so no start prompts can appear. The model is validated against the game's cards before the table is touched. An exception part-way resets the table and falls back to a new game.

With missing cards, the recorder continues under a new session ID with the same `tableId`, which leaves the original intact in case the game is fixed. It records the original's ID as `originalId`, so that the original is not pruned while the new session is kept.

Internet hosting can fail before the host starts, which leaves the offline table as it is, or after: the lobby is created only once the pieces have been spawned, and its failure shuts the network down. In that case, flush first, close the recorder, and when the shutdown is complete restore that capture to an offline table and record again under the same session. The failure is reported as today.

### D6: Held seats and a per-session player key

The server keeps a registry of held seats. A seat is added from a loaded session, or in the player's despawn on the server while the network is not shutting down. Captures write present players and held seats alike. Restart clears the registry.

Every held seat reserves its index, even with no cards in hand, so a returning player can never collide with someone who took their place. A leaving guest's seat is not held at all if it has no cards in hand, no pieces and unchanged points. A current deck alone does not count, since every player is pointed at a shared deck on joining. Its key is then forgotten, and the guest returns as a new player.

Recognition: each installation has a random secret in `PlayerPrefs`. On joining, the host sends the session's `tableId` and the guest answers with `SHA-256(secret + tableId)`. The host saves that as `playerKey`. It is sent by RPC to the server only and never put in a replicated variable.

`tableId` is created with a new game and copied to every session that follows from it, by restarting or by continuing with missing cards. Keys therefore stay valid for connected and absent players without asking anyone again.

*Trust boundary:* the key separates tables of honest hosts, whose IDs are random. A modified host could repeat an ID that it knows from elsewhere, and so recognize a guest or pose as them at that table. What that yields is one hand in one casual game, and hosts already receive every hand, so this is accepted and documented rather than answered with a consent prompt on every join.

*Alternatives:* player names are not unique and default to "Unnamed Player", so anyone could take a hand by copying a name. Unity's player ID does not exist for LAN play. Netcode connection approval would deliver the key earlier, but it is off today and changes every connection path.

Joining order becomes: spawn with a provisional seat, game selection, game loaded, key sent, seat decided, then start. The decision is one of:
1. The key matches a held seat: restore it.
2. No match, but held seats exist: ask the host about each in turn with the existing yes/no dialog.
3. Otherwise: the lowest free seat, and today's `WaitToStartGame` continues with decks, points and a new hand.

Rotation is applied after the seat is decided, not before. A reclaimed seat skips decks, points and the new hand, and the server sets those variables.

Two guests can wait at once; the host's questions are queued, and each is re-checked when answered.

Ownership: restored pieces are host-owned with their saved `ownerSeat` remembered by the server. Reclaiming transfers those still host-owned and still marked with that seat. Anyone can already claim host-owned pieces, as happens today when a guest leaves, so play is not blocked while someone is absent.

### D7: Start flow

`PlayController.StartLobby` gains a step before `StartDecks`: if the game has a last session, load it (Always) or ask. `_isStartingDecks` is generalized to cover this, since hosting waits on it. The list of files is read on a worker thread while the Play scene loads, so games without sessions are not delayed.

`PlaySettings.Get/SetLoadLastSession(gameId)` uses the key `LoadLastSession:<game id>` for a `LastSessionLoading` of Always, Ask (the default) or Never. The dropdown is always shown in play settings, since every game can have sessions. Never starts a new game without even reading the sessions, but tables are still saved, so the Lobby can load them. The prompt itself only offers No, Yes and Always. The choice applies only to single-player, as the maintainer confirmed: the Lobby never loads a session that the host did not pick.

The startup benchmark and demo director set an explicit "start new" flag, and do not record sessions.

### D8: Lobby interface

A **Load Session** button beside Host opens a `SessionLoadMenu` based on `SelectionPanel`, as the lobby's own list is. Each row shows the local date and time and the player names. Choosing a row and confirming runs the same validation and `StartHost` as Host, but restores first and does not call `StartDecksOnceHosting`. Names are shown literally; other text is localized.

## Risks / Trade-offs

- [Capturing stutters on large tables] → Worker-thread serialization, a measured budget, and the spread-out fallback in D3.
- [A new piece property is added later and not saved] → A round-trip test compares every networked variable on each piece type with an explicit list of excluded ones, so an unlisted one fails.
- [Despawning at shutdown saves an empty table] → The recorder closes before shutdown, with tests for each way of leaving.
- [Joining waits for the host's answer] → Only when an unrecognized guest joins and a seat is held. The guest sees a waiting message.
- [Web storage is cleared, or the secret is lost] → The guest is not recognized, and the host can give them the seat.
- [Captures put back cards that a guest is still holding] → Loading such a save shows the card where the drag began, which is the intended result.
- [Different CGS versions] → RPCs already have to match; no new handling.
- [A session file shows every hand in plain text] → It is only on the host's device, and the host already receives every hand. Encrypting it with a key on the same device would not help.
- [Overlap with `optimize-startup-performance`] → Re-run its benchmark for a game with and without a session before completing.

## Migration Plan

There are no earlier saves. New installations and updates start with no sessions, so nothing changes until the first table is saved. An older CGS version ignores the `sessions` folder.
