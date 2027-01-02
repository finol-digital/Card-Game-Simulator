# Proposal

## Why

CGS keeps a game only in memory. Closing the app, a crash, a phone ending a background app, or going back to the Main Menu loses the whole table, and in multiplayer a dropped connection loses that player's hand. [Issue #202](https://github.com/finol-digital/Card-Game-Simulator/issues/202) asks for a single-player game that is still there when the app is opened again.

## What Changes

- The current session is always saved automatically while playing, in single-player and when hosting multiplayer. There is no save button.
- Single-player and multiplayer sessions use one format, so a session saved in either mode can be continued in the other.
- Starting single-player offers to load the last session of the selected game, with **No**, **Yes** and **Always**. No starts a new game as today.
- A new **Load Last Session** setting in the play settings menu, with **Always**, **Ask** and **Never**, shows and changes that choice for the game being played. It is **Ask** by default, and **Never** starts a new game without asking.
- The Lobby menu gets **Load Session**, which lists the saved sessions of the selected game and hosts the chosen one over LAN or Internet.
- A player who rejoins gets back their seat, name, points, hands and pieces. The host can also give an absent player's seat to someone else who joins.
- Recent sessions are kept for each game, so declining the prompt or restarting does not lose the earlier table. Older ones are removed automatically.

Not included: exporting, sharing or syncing sessions between devices; named or manual saves; undo; and saving on guests' devices.

## Capabilities

### New Capabilities
- `game-session-saving`: What a saved session contains, when it is saved, how saves survive interruption, and how long they are kept.
- `game-session-loading`: Offering and loading the last session in single-player, loading a session from the Lobby menu, and how a table is restored.
- `multiplayer-seat-reclaiming`: How absent players' seats are held, returned to them, or given to another player.

### Modified Capabilities
- `seat-based-deck-placement`: Seats are no longer assigned only in join order; seats held for absent players are skipped, and a returning player gets their earlier seat.
- `netplayable-ownership`: Restored pieces belong to the player of the seat that owned them, rather than to whoever created them in this connection.

## Impact

- **Play code**: `PlayController` (start flow, restart, leaving), `CardDrawer` (restoring hands), `CgsNetPlayer` (joining, seats, leaving), `LobbyMenu`, `PlaySettings`, `PlaySettingsMenu`, and a new session component under `Assets/Scripts/Cgs/Play/`.
- **Prefabs**: Play Settings Menu, Lobby Menu, and a new session list menu.
- **Storage**: a new `sessions` folder in the app's data folder, outside the `games` folder so that exported games never include sessions. Deleting a game deletes its sessions.
- **Network**: joining exchanges one more message, so the host and guests need the same CGS version.
- **Automation**: the startup benchmark and demo recording must start a new game without being asked about a session.
- **Text**: new interface messages in every shipped language, and updated player help.
