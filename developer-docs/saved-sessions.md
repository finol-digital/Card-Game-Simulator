# Saved sessions

CGS always saves the table that this player plays alone or hosts, in the same form for both. A player can go on with the
last session when single-player starts, or host any saved session from the Lobby menu. Guests save nothing.

The code is in `Assets/Scripts/Cgs/Play/Sessions/`:

- `GameSession`: the saved form.
- `GameSessionStore` and `GameSessionWriter`: the files, and saving them in order on another thread.
- `GameSessionCapture` and `GameSessionRestore`: from the table to a session, and back.
- `GameSessionRecorder`: when to save. It compares the whole table every 2 seconds, so code that changes the table does
  not have to report it. It also saves when CGS goes to the background, quits, leaves the table or stops hosting.
- `HeldSeats` and `PlayerKey`: keeping a seat for a player who is not at the table. The order in which a guest gets a
  seat is described in [multiplayer-debugging.md](multiplayer-debugging.md).

## Files

The sessions of a game are in `sessions/<game ID>/` in the persistent data folder, outside the folder of the game, so
that exporting a game does not include them. Deleting a game deletes them. CGS keeps the 10 newest sessions of each game.
A session that misses something its game no longer has is continued as a new session, whose `originalId` is the ID of the
one that was loaded. That original is kept, in addition to the 10, for as long as the new one is among them. This does not
extend to the original of an original. Sessions with a file from
a newer version of CGS are never offered, overwritten or removed.

Each session has two files, `<session ID>.a.json` and `<session ID>.b.json`. Every save overwrites the one that does not
have the newest readable save, so a save that is interrupted leaves the one before it. The readable file with the higher
`sequence` is the current one. The time of the last save only decides which session is the last one.

## Format

Positions and sizes are in inches on the play mat, and rotations are in degrees. `order` is the layer on the mat across
every type of piece, from the bottom up. Cards are IDs in the game. `ownerSeat` is the `index` of a seat, and the host is
always seat 0. `currentDeck` is an index in `stacks`. Stacks list their cards from the bottom to the top. Fields without a
value are left out.

```json
{
  "version": 1,
  "id": "7b0c8c0f1f0e4f0b9d0d5c1f2a3b4c5d",
  "tableId": "0a1b2c3d4e5f60718293a4b5c6d7e8f9",
  "sequence": 42,
  "gameId": "Standard Playing Cards@www.cardgamesimulator.com",
  "savedAt": "2027-01-01T12:00:00Z",
  "appVersion": "1.170.0",
  "soloDeckLoads": 1,
  "seats": [
    {
      "index": 0, "name": "Ana", "points": 20, "currentDeck": 0, "currentHand": 0, "isDeckShared": false,
      "hands": [ { "name": "Hand", "cards": ["SA", "HK"] } ]
    },
    {
      "index": 1, "playerKey": "5f2d...", "name": "Ben", "points": 18, "currentHand": 0, "isDeckShared": true,
      "hands": [ { "name": "Hand", "cards": ["D7"] } ]
    }
  ],
  "boards": [],
  "stacks": [
    {
      "name": "Standard 52-card Deck", "cards": ["C2", "C3", "C4"], "isTopFaceup": false, "isDeckShared": false,
      "x": -5.5, "y": 0, "rotation": 0, "order": 0, "ownerSeat": 0
    }
  ],
  "cards": [
    { "id": "S10", "isFacedown": false, "isShared": false, "x": 1.25, "y": -2, "rotation": 90, "order": 1, "ownerSeat": 1 },
    {
      "id": "H2", "isFacedown": true, "isShared": false, "x": 0, "y": 4, "rotation": 0, "order": 2, "ownerSeat": 0,
      "zone": { "index": 0, "type": "Horizontal", "name": "Row", "place": 0, "rotation": 0 }
    }
  ],
  "dice": [ { "max": 6, "value": 3, "color": "FF0000", "x": 2, "y": 2, "rotation": 0, "order": 3 } ],
  "counters": [ { "value": 5, "color": "00FF00", "x": 3, "y": 2, "rotation": 0, "order": 4, "ownerSeat": 1 } ]
}
```

`GameSessionStoreTests` loads this example.

### Changing the format

Fields that CGS does not know are ignored, so a new optional field needs no new version. Increase
`GameSession.CurrentVersion` only when an older version of CGS would misread the file. Older versions then neither load nor
remove the session. Keep reading every earlier version.

A new networked variable on a piece or a player must be saved or be listed as not worth saving;
`GameSessionCoverageTests` fails until one of these is done.

## Players and privacy

`playerKey` recognizes a guest at this table only. It is a hash of a random secret of that installation and the table ID,
it is sent only to the host, and the host never passes it on. It stops a guest from taking a seat by using another name; it
is not a login, and whoever has the session file can read every hand in it.

## When the game has changed

Cards that the game no longer has are left out and counted in a message. Zones that no longer match put their cards on the
mat instead, and boards that are gone are left out. All of these continue as a new session, so the original stays as it was.

## Cost

Measured on 2027-01-02 with version 1.175.44 (`659dd73fc`).

**Saving.** The target is under 2 ms of main-thread time per capture with 500 cards. On a Pixel 11 Pro XL (Android 17,
Google Play build) with 500 loose cards on the mat, a save added about 1.8 ms of processor time to its frame (median of 197
saves compared with 192 moments without a save; 95% confidence interval 1.5 to 2.2 ms). Five saves added more than 6 ms, at
most about 11 ms, and no moment without a save did. The table was idle, so the main thread mostly ran at about 1 GHz. This
is too close to the target to say that it is met, and older phones may exceed it. It was accepted as it is. If large tables
stutter, spread the capture over several frames and start over when the table changes meanwhile.

To measure it again, put a session file with 500 cards in the `sessions` folder of the app, load it, and record
`perfetto -t 200s -b 256mb sched freq` with the screen kept on. A thread named `IL2CPP Threadpo` wakes at the end of each
capture, every 2 seconds. Compare the running time of `Unity Main Thre` in those frames with the drawn frames around them.

**Startup.** `desktop_benchmark.py` on a Mac, medians of 30 alternating runs of each:

| Build | Launch to menu | Start to action |
|---|---|---|
| Before saved sessions (`06a543ad0`) | 1152 ms | 111 ms |
| With saved sessions, nothing saved | 1093 ms | 122 ms |
| With saved sessions, one saved | 938 ms | 110 ms |

Starting single-player with nothing saved took about 11 ms longer (95% confidence interval 8 to 20 ms; the budget is 500 ms).
The runs with a saved session always followed a run of the same build, which probably made them faster. The benchmark turns
saved sessions off, so it does not include reading or loading one.

## Turning it off

Set `GameSessionRecorder.IsDisabled` for runs that must always start with a new table and must not save, as the startup
benchmark and the demo recording do.
