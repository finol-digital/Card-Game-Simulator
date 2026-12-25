## MODIFIED Requirements

### Requirement: Capture uses the placeholder movement flow
The system SHALL perform the capture by creating a placeholder in the target card zone at the layout position corresponding to the card's position, and the card SHALL visibly move and turn to the placeholder's pose, in the same time as other card movement, before being reparented into the zone.

#### Scenario: Placeholder created at the appropriate location
- **WHEN** a card added to the play area overlaps a horizontal or vertical card zone
- **THEN** a placeholder is created inside that zone at the sibling index matching the card's position in the zone's layout

#### Scenario: Card animates to the placeholder
- **WHEN** the placeholder has been created
- **THEN** the card moves toward the placeholder position and, upon arrival, is reparented into the card zone at the placeholder's position

#### Scenario: Zone turns its cards
- **WHEN** a card is captured by a zone with a default card rotation
- **THEN** the card turns to that rotation while it moves, without snapping on arrival
