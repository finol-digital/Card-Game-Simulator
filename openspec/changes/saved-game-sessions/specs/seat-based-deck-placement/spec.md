# Spec Delta

## MODIFIED Requirements

### Requirement: Server assigns each player a stable seat index
In a networked play session, the server SHALL assign each player a seat index before that player loads decks or receives a hand. The host SHALL have seat 0. A player who reclaims a held seat SHALL get that seat's index; any other player SHALL get the lowest index that is neither occupied nor held for an absent player with cards in hand. The seat index SHALL be replicated to all clients and SHALL NOT change afterward for the duration of the player's connection.

#### Scenario: Seats assigned in join order
- **WHEN** a host starts a session and a second player joins
- **THEN** the host has seat index 0 and the second player has seat index 1

#### Scenario: Seat index is stable across the session
- **WHEN** a player performs any number of actions (loading decks, moving cards) after joining
- **THEN** that player's seat index remains the value assigned when they joined

#### Scenario: Returning player joins after someone else
- **WHEN** a session with held seats 1 and 2 is loaded and the player of seat 2 joins first
- **THEN** that player has seat index 2, and seat 1 stays held

#### Scenario: New player joins while a seat is held
- **WHEN** seat 1 is held for an absent player with cards in hand and a new player joins without being given it
- **THEN** the new player has seat index 2
