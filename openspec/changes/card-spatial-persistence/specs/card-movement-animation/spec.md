## ADDED Requirements

### Requirement: Cards visibly move between containers
When a card moves from one visible container to another without being carried there by the pointer, the system SHALL show it moving from its source to its destination, and SHALL show the destination card translucent until it arrives.

#### Scenario: Dealing a hand
- **WHEN** a player deals or draws cards from a deck
- **THEN** each card moves from the deck to its slot in the hand, one shortly after another

#### Scenario: Dealing the last card
- **WHEN** the dealt card empties the deck and the deck is removed
- **THEN** the card still moves from where the deck was

#### Scenario: Moving with the Move menu
- **WHEN** a player uses the Move menu to send a card to the play area, a hand, a zone or a stack
- **THEN** the card moves from where it was to where it was sent

#### Scenario: Starting cards
- **WHEN** a player accepts playing cards from their deck at the start of a game
- **THEN** each card moves from the deck to its table position

#### Scenario: Hand is closed or scrolled
- **WHEN** a card moves to a hand slot that is not visible
- **THEN** the card moves to that hand's tab

### Requirement: Movement does not delay state
Card movement SHALL be presentation only. Except for a card the player drags and drops, the source and destination SHALL change immediately, and any action taken during the movement SHALL see the card at its destination.

#### Scenario: Hosting starts while cards are being dealt
- **WHEN** a solo table starts hosting while dealt cards are still moving
- **THEN** the hosted hand contains every dealt card exactly once

#### Scenario: Card pressed while arriving
- **WHEN** a player presses a card that is still arriving
- **THEN** the movement completes at once and the card responds to the press

#### Scenario: Destination removed
- **WHEN** the destination card is deleted before the movement completes
- **THEN** the movement ends without an error or a leftover image

### Requirement: Movement takes a consistent, short time
Card movement SHALL take the same time regardless of distance or screen size, and dealing several cards SHALL NOT extend the total without limit.

#### Scenario: Large screen
- **WHEN** a card moves across a 4K screen
- **THEN** it takes the same time as on a phone

#### Scenario: Large deal
- **WHEN** a player deals 30 cards
- **THEN** all cards have settled within one second of the deal arriving

### Requirement: Cards move into stacks
When a card or stack joins another card or stack, it SHALL visibly move to the pose of the stack that takes it.

#### Scenario: Card dropped on a stack
- **WHEN** a player drops a card over the edge of a stack
- **THEN** the card moves from where it was dropped onto the stack

#### Scenario: New stack merges into another stack
- **WHEN** two cards form a stack that merges into an overlapping stack
- **THEN** both cards move to the overlapping stack

#### Scenario: Stack dropped on a stack
- **WHEN** a player drops a stack on another stack
- **THEN** the other stack's cards move to the dropped stack, shown as one card

### Requirement: Playables settle into place
Cards, stacks, dice and counters that snap to the grid SHALL move smoothly to the grid position, while their position value SHALL change immediately.

#### Scenario: Snapping to the grid
- **WHEN** a player drops a die between grid cells
- **THEN** it moves smoothly to the nearest cell

#### Scenario: Acting before it settles
- **WHEN** a card is dropped onto the same cell while the first card is still settling there
- **THEN** the cards stack as if the first card had settled

### Requirement: Neighboring cards slide
When a card or placeholder enters, leaves or changes place in a hand, row or stack viewer, the other cards SHALL slide to their new slots, and choosing a slot SHALL use the slots' final positions.

#### Scenario: Placeholder moves along a hand
- **WHEN** a player drags a card along their hand
- **THEN** the other cards slide to make room, and the placeholder does not flicker between slots while the pointer is still

### Requirement: Changed hands and viewers keep their cards
When the contents of a shown hand or viewed stack change, cards that remain SHALL be kept rather than recreated, and a placeholder in it SHALL be kept.

#### Scenario: Moving a duplicate card
- **WHEN** a hand holds two copies of a card and one is moved elsewhere
- **THEN** the moved copy leaves and the other stays in place

#### Scenario: Stack changes during a drag
- **WHEN** another player changes a stack while a player holds a card over its open viewer
- **THEN** the placeholder remains and the drop still works

### Requirement: Other players see card movement
In multiplayer, every player SHALL see cards that another player deals, draws, moves or stacks move from their source to their destination. A player's hand SHALL be represented by that player's side of the table, where cards fade out or in.

#### Scenario: Another player draws
- **WHEN** player A draws a card
- **THEN** player B sees a card back move from the deck to player A's side of the table and fade out

#### Scenario: Another player takes a card from the table
- **WHEN** player A drags a table card into their hand
- **THEN** player B sees it move from its last shared position to player A's side of the table

#### Scenario: Joining in progress
- **WHEN** a player joins a game
- **THEN** no earlier movement is replayed

### Requirement: A dropped card stays visible while it syncs
In multiplayer, a dropped card SHALL stay visible at its landing place until its synced replacement appears.

#### Scenario: Slow connection
- **WHEN** a client drops a card on the table over a slow connection
- **THEN** the card is continuously visible and appears exactly once after syncing

#### Scenario: Server does not create the card
- **WHEN** the server does not create the replacement
- **THEN** the leftover image disappears within a few seconds

### Requirement: Movement keeps secrets
Movement shown or sent to other players SHALL identify a card only if it is face up in public at both its source and its destination. Otherwise only its card back SHALL be shown, and its identity SHALL NOT be sent for that movement.

#### Scenario: Dealing from a face-up deck
- **WHEN** player A draws the visible top card of a face-up deck
- **THEN** the movement sent to player B contains no card identity

#### Scenario: Double-faced card
- **WHEN** a facedown double-faced card moves
- **THEN** the movement does not include the card id of its other face
