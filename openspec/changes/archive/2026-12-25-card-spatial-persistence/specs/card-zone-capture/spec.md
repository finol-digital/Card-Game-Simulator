## MODIFIED Requirements

### Requirement: Capture uses the placeholder movement flow
When a card the player dropped is captured, the system SHALL create a placeholder in the target card zone at the layout position corresponding to the card's position, and the card SHALL visibly move and turn to the placeholder's pose, in the same time as other card movement, before being reparented into the zone.

#### Scenario: Placeholder created at the appropriate location
- **WHEN** a card dropped on the play area overlaps a horizontal or vertical card zone
- **THEN** a placeholder is created inside that zone at the sibling index matching the card's position in the zone's layout

#### Scenario: Card animates to the placeholder
- **WHEN** the placeholder has been created
- **THEN** the card moves toward the placeholder position and, upon arrival, is reparented into the card zone at the placeholder's position

#### Scenario: Zone turns its cards
- **WHEN** a card, even one that is not otherwise moving, is captured by a zone with a default card rotation
- **THEN** the card turns to that rotation while it is captured, without snapping on arrival

## ADDED Requirements

### Requirement: Cards created over a zone start inside it
When a deal, the Move menu or a start-of-game play creates a card over a card zone, the system SHALL create it directly in the zone at the layout position corresponding to its target, and SHALL show it moving there from its source in a single movement.

#### Scenario: Starting card played over a zone
- **WHEN** a card is played from a deck to a position over a card zone
- **THEN** it belongs to the zone at once and is shown moving from the deck to its slot in one movement
