# multiplayer-seat-reclaiming Specification

## Purpose

Holds the seats of players who are absent from a multiplayer session, so that they, or someone the host chooses, can continue where they left off.

## Requirements

### Requirement: Absent players' seats are held
When a guest leaves, or a session is loaded with players who are not present, the host SHALL keep each absent player's seat, name, points, hands and current deck, and SHALL keep saving them with the session. A leaving guest who has no cards in hand, no pieces and unchanged points SHALL NOT have a seat held, whatever their current deck.

#### Scenario: Guest loses connection
- **WHEN** a guest with five cards in hand disconnects
- **THEN** those cards stay saved as that guest's hand, and are not placed on the table

#### Scenario: Guest with only points leaves
- **WHEN** a guest with no cards but changed points leaves, another player joins without being given the seat, and the guest returns
- **THEN** the guest gets their own seat and points, and the other player keeps a different seat

#### Scenario: Guest leaves without having played
- **WHEN** a guest leaves before getting any cards, pieces or points
- **THEN** their seat is free for the next player

#### Scenario: Game is restarted
- **WHEN** the host or a guest restarts the game
- **THEN** no seats are held for players who are absent at that time

### Requirement: A returning player gets their seat back
When a guest joins from the same CGS installation that earlier held an absent seat in that session, the host SHALL give them that seat with its points, hands, current deck and pieces, without asking anyone.

#### Scenario: Rejoin after a dropped connection
- **WHEN** a disconnected guest joins the same session again
- **THEN** they have the same seat, hands, points and pieces, and are not asked about decks or dealt a hand

#### Scenario: Rejoin after the host reloads the session
- **WHEN** the host closes CGS, loads the session from the Lobby menu, and the guest joins
- **THEN** the guest gets their seat back in the same way

#### Scenario: Rejoin after a restart
- **WHEN** the game is restarted while a guest is connected, and the guest later disconnects and joins again
- **THEN** the guest gets their seat back

#### Scenario: Player changed their name
- **WHEN** a returning guest has changed their player name
- **THEN** they still get their seat, with their new name

### Requirement: The host can give a held seat to someone else
When a guest who is not recognized joins while seats are held, the host SHALL be asked whether to give the guest one of those seats. The guest SHALL wait for the answer before starting. Without the host's agreement, the guest SHALL join as a new player.

#### Scenario: Friend joins from another device
- **WHEN** an unrecognized guest joins and the host agrees to give them Ana's seat
- **THEN** the guest gets the seat, points, hands, current deck and pieces that Ana had

#### Scenario: Host declines
- **WHEN** the host declines for every held seat, or closes the prompt
- **THEN** the guest joins at a free seat as a new player, and the held seats stay held

#### Scenario: Guest leaves while the host is being asked
- **WHEN** the guest disconnects before the host answers
- **THEN** the prompt has no effect and the seat stays held

### Requirement: Recognition is limited to one table
What a guest sends so that a host can recognize them SHALL differ between separately started games, and SHALL stay the same when a game is restarted or its session is loaded again. It SHALL be sent only to the host and SHALL NOT contain or reveal anything else about the guest. This protects guests from other players and from hosts running unmodified CGS, not from a host that deliberately reuses another game's identity.

#### Scenario: Same guest at two tables
- **WHEN** a guest joins two games that were started separately
- **THEN** the values that they send to be recognized are different and unrelated

#### Scenario: Another guest at the same table
- **WHEN** two guests are at the same table
- **THEN** neither receives the other's value
