# Spec Delta

## Purpose

Keeps the game being played saved at all times, in one format for single-player and multiplayer, so that it can be recovered after the app closes, fails or disconnects.

## ADDED Requirements

### Requirement: The current session is saved automatically
While a player plays alone or hosts, CGS SHALL save the session without any player action. A change to the table, hands or points SHALL be saved within 5 seconds of the table coming to rest.

#### Scenario: App is killed during a single-player game
- **WHEN** a player moves a card, waits 5 seconds, and the app is killed
- **THEN** the saved session has the card at its new place

#### Scenario: Host's app is killed
- **WHEN** a guest draws a card, 5 seconds pass, and the host's app is killed
- **THEN** the host's saved session has that card in the guest's hand and not in the deck

#### Scenario: Nothing changes
- **WHEN** the table, hands and points do not change
- **THEN** the session is not written again

### Requirement: The session is saved before play is interrupted
CGS SHALL save unsaved changes when the app goes to the background or quits, when the player leaves the table, when hosting stops, and before a restart.

#### Scenario: Phone app goes to the background
- **WHEN** a player changes the table and immediately switches to another app
- **THEN** the change is in the saved session even if the system then ends CGS

#### Scenario: Return to the Main Menu
- **WHEN** a player changes the table and immediately goes back to the Main Menu
- **THEN** the change is in the saved session

### Requirement: Sessions contain everything needed to continue
A saved session SHALL contain the game; every board, card stack, card, die and counter on the table; and each player's seat, name, points, hands and current deck. It SHALL keep card order, positions, rotations, which side is up, zone placement, sharing, and which seat owns each piece.

#### Scenario: Stack order is kept
- **WHEN** a session with a shuffled face-down deck is saved and loaded
- **THEN** the deck has the same cards in the same order and is face down

#### Scenario: Cards in a zone are kept
- **WHEN** a session with three cards in a horizontal zone is saved and loaded
- **THEN** the cards are in that zone in the same order, facing and rotation

#### Scenario: Different screen size
- **WHEN** a session is saved and then loaded with another window size or zoom
- **THEN** every piece is at the same place on the play mat

### Requirement: Single-player and multiplayer share one format
CGS SHALL save single-player and hosted sessions in the same versioned format and the same place, and SHALL allow each to be loaded in the other mode.

#### Scenario: Single-player session is hosted
- **WHEN** a session was saved in single-player
- **THEN** it can be chosen in the Lobby menu and hosted

#### Scenario: Multiplayer session is continued alone
- **WHEN** the host's last session had two players and the host starts single-player
- **THEN** that session is offered, the host gets their own hands back, and the other player's hands stay saved for them

### Requirement: Cards in motion are not lost or duplicated
A saved session SHALL contain each card exactly once. While a piece is being dragged or a move awaits the host, CGS SHALL keep the last complete save rather than save a partial table.

#### Scenario: App is killed during a drag
- **WHEN** the app is killed while a card is being dragged from a hand to the table
- **THEN** the saved session has that card once, where it was before the drag

### Requirement: An interrupted save does not destroy the session
CGS SHALL keep the previous complete save until a new one is complete. If the newest save cannot be read, CGS SHALL use the previous one.

#### Scenario: App is killed while saving
- **WHEN** the app is killed while a save is being written
- **THEN** the last complete save can still be loaded

#### Scenario: Saving fails
- **WHEN** a save fails, for example because storage is full
- **THEN** play continues, the player is told once that the session is not being saved, and CGS tries again after later changes

### Requirement: Recent sessions are kept for each game
CGS SHALL save a new session separately from earlier ones and SHALL keep the 10 most recently saved sessions of each game. Starting a new game or restarting SHALL begin a new session. Continuing a loaded session SHALL update that session.

#### Scenario: Declined session is kept
- **WHEN** a player declines the last session and plays a new game
- **THEN** the declined session can still be chosen in the Lobby menu

#### Scenario: Restart keeps the earlier table
- **WHEN** a player restarts
- **THEN** the table as it was before the restart is kept as its own session

#### Scenario: Limit is reached
- **WHEN** an eleventh session of a game is saved
- **THEN** the session of that game that was saved longest ago is removed, and other games' sessions are unaffected

### Requirement: Empty tables are not saved as sessions
CGS SHALL NOT create a session until the table has a card, stack, die or counter, or a hand has a card.

#### Scenario: Table is opened and closed
- **WHEN** a player starts a game, declines the decks, and goes back to the Main Menu
- **THEN** no session is created, and the last session is still the earlier one

### Requirement: Sessions stay on the host's device
CGS SHALL save a multiplayer session only on the host's device, SHALL NOT include sessions in an exported game, and SHALL delete a game's sessions when the player deletes that game.

#### Scenario: Guest plays in a hosted session
- **WHEN** a guest joins, plays and leaves
- **THEN** the guest's own last session for that game is unchanged

#### Scenario: Game is exported
- **WHEN** a player who has sessions for a game exports that game
- **THEN** the exported file contains no session

#### Scenario: Game is deleted
- **WHEN** a player deletes a game that has sessions
- **THEN** those sessions are deleted

#### Scenario: Game is updated
- **WHEN** a game with sessions is updated, even if the update changes its identifier
- **THEN** its sessions are still available for it
