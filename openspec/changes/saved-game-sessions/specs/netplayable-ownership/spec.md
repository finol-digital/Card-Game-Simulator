# Spec Delta

## ADDED Requirements

### Requirement: Restored playables return to their seat's player
When a session is restored, each playable MUST be owned by the player in the seat that owned it when it was saved. While that seat is absent, the host MUST own it unless another player takes it. When the seat is reclaimed, the seat's playables MUST be transferred to the reclaiming player, except those that another player has taken.

#### Scenario: Guest reclaims a seat
- **WHEN** a guest reclaims seat 1 in a restored session
- **THEN** the playables that seat 1 owned when it was saved are owned by that guest, except those that another player has taken

#### Scenario: Another player took a piece meanwhile
- **WHEN** a player takes ownership of an absent seat's playable before that seat is reclaimed
- **THEN** the playable stays with the player who took it
