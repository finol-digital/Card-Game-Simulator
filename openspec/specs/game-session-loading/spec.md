# game-session-loading Specification

## Purpose

Lets players continue a saved game, from a prompt when they start single-player or from the Lobby menu when they host, with the table restored as they left it.

## Requirements

### Requirement: Single-player offers the last session
When a player starts single-player, the selected game has a loadable session, and the Load Last Session setting is Ask, which is the default, CGS SHALL ask whether to load the last one before offering start decks, with the answers No, Yes and Always. The prompt SHALL say when the session was last saved.

#### Scenario: Player accepts
- **WHEN** the player answers Yes
- **THEN** the session is loaded, and no start-deck, deck menu, start-card or deal prompt appears

#### Scenario: Player declines
- **WHEN** the player answers No
- **THEN** a new game starts as it does without a saved session, including the start-deck prompt

#### Scenario: Player dismisses the prompt
- **WHEN** the player closes the prompt without an answer
- **THEN** it is treated as No

#### Scenario: No session for the selected game
- **WHEN** only other games have sessions
- **THEN** no session prompt appears

### Requirement: Always loading the last session is remembered per game
Answering Always SHALL load the session and make later single-player starts of that game load its last session without asking. The choice SHALL apply only to that game and SHALL NOT affect hosting from the Lobby menu.

#### Scenario: Later start
- **WHEN** the player answered Always earlier and starts single-player with that game
- **THEN** the last session loads without a prompt

#### Scenario: Always is on but there is no session
- **WHEN** Always is on and the game has no loadable session
- **THEN** a new game starts as today

#### Scenario: New game while Always is on
- **WHEN** Always is on and the player restarts from the table
- **THEN** a new game starts and becomes the last session

### Requirement: The choice can be changed in play settings
The play settings menu SHALL show a Load Last Session dropdown with the options Always, Ask and Never and the choice for the game being played, and changing it SHALL take effect at the next single-player start. With Never, CGS SHALL start a new game without asking, and SHALL still save it.

#### Scenario: Changed to Never
- **WHEN** the player chooses Never and starts single-player again with that game
- **THEN** a new game starts without the session prompt, and its table is saved for the Lobby menu to load

#### Scenario: Changed to Ask
- **WHEN** the player chooses Ask and starts single-player again with that game
- **THEN** CGS asks whether to load the last session

#### Scenario: Changed to Always before ever being asked
- **WHEN** the player chooses Always in the settings during their first game and later starts single-player with that game
- **THEN** the last session loads without a prompt

### Requirement: The Lobby menu can host a saved session
The Lobby menu SHALL have a Load Session control that lists the selected game's sessions, newest first, each with when it was saved and its players. Choosing one SHALL host it with the connection type and password set in the Lobby menu.

#### Scenario: Host a session over the Internet
- **WHEN** the player selects Internet, enters a password, and chooses a session
- **THEN** a password-protected room is hosted with that table, and no start-deck prompt appears

#### Scenario: Guest joins a loaded session
- **WHEN** a guest joins a room hosted from a saved session
- **THEN** the guest sees the restored table

#### Scenario: No sessions
- **WHEN** the selected game has no loadable session
- **THEN** Load Session is unavailable

#### Scenario: List is closed
- **WHEN** the player closes the list without choosing
- **THEN** the Lobby menu is as it was, and nothing is hosted

#### Scenario: Hosting fails
- **WHEN** hosting the chosen session fails
- **THEN** the failure is reported as for other hosting, and the saved session can still be loaded

#### Scenario: Internet room fails after hosting starts
- **WHEN** the session's table is already hosted and creating the Internet room then fails
- **THEN** the same table with all its hands stays on screen for offline play, and later changes are saved to that session

#### Scenario: Keyboard or gamepad only
- **WHEN** the player uses only a keyboard or gamepad
- **THEN** they can open the list, choose a session and go back

### Requirement: A loaded session fully replaces the table
Loading SHALL wait until the game's cards are loaded and SHALL then show exactly the saved pieces, hands and points, without adding start decks, starting points or dealt cards, and without merging stacks that overlap.

#### Scenario: Overlapping stacks
- **WHEN** a session has two overlapping stacks and automatic stacking is on
- **THEN** both stacks are restored separately

#### Scenario: Play continues normally
- **WHEN** a session has been loaded
- **THEN** the player can draw from their current deck, move pieces, and change points as before it was saved

### Requirement: A session loads even if the game has changed
If saved cards, boards or zones no longer exist in the game, CGS SHALL load the rest and tell the player how many cards are missing. Cards from a missing zone SHALL be placed on the play mat.

#### Scenario: Cards were removed from the game
- **WHEN** a session has two cards that the updated game does not have
- **THEN** everything else loads and the player is told that two cards are missing

#### Scenario: Missing cards are not erased from the save
- **WHEN** a session was loaded with missing cards
- **THEN** it is continued as a new session, and the original session is unchanged

### Requirement: Sessions that cannot be read do not block play
CGS SHALL NOT offer a damaged session or one saved by a newer, unsupported version, and SHALL NOT delete or overwrite one saved by a newer version. If loading fails after it starts, CGS SHALL report it and start a new game.

#### Scenario: Newest session is damaged
- **WHEN** the newest session and its previous save are unreadable and an older session is readable
- **THEN** the older session is offered as the last session

#### Scenario: Always is on and loading fails
- **WHEN** Always is on and the session fails to load
- **THEN** the player is told and a new game starts, rather than an empty or partial table
