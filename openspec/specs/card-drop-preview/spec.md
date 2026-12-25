# card-drop-preview Specification

## Purpose

Show players where a dragged card will land before they release it, anywhere on a hand or open stack viewer, and make sure each drop adds the card exactly once.

## Requirements

### Requirement: Hands and stack viewers preview every drop
While a dragged card is over any part of the hand drawer or an open stack viewer that accepts it, the system SHALL show a placeholder in the slot that will take it, and on release SHALL move the card into that slot exactly once.

#### Scenario: Empty space beside the cards
- **WHEN** a player drops a card on the empty space to the right of the cards in their hand
- **THEN** the placeholder shows after the last card and the card moves there

#### Scenario: Card held by a corner
- **WHEN** a player holds a card far from its center and points at a slot in their hand
- **THEN** the placeholder shows in the slot nearest the pointer

#### Scenario: Moving between the cards and the buttons
- **WHEN** a player drags a card from the cards in their hand to the drawer's buttons, and releases it in the same frame
- **THEN** the card moves to the leftmost slot

#### Scenario: Handle and buttons
- **WHEN** a player drops a card on the hand drawer's handle or one of its buttons
- **THEN** the placeholder shows in the leftmost slot and the card moves there

#### Scenario: Stack viewer frame
- **WHEN** a player drops a card on the frame of an open stack viewer
- **THEN** the placeholder shows in the leftmost slot, the card moves there, and it is added to the stack once at the matching position

#### Scenario: Hand switched or viewer closed
- **WHEN** another hand is selected, or the viewer closes, while a card is held over it or is still landing in it
- **THEN** a held card shows a placeholder where it would now land, a landing card is in the original hand or stack, and no card is lost or duplicated

#### Scenario: Leaving without dropping
- **WHEN** a player drags a card over the hand drawer and back over the table
- **THEN** the hand's placeholder is removed and the table's placeholder shows

### Requirement: Hand tabs take a card exactly once
Dropping a card on a hand tab SHALL add it to that hand exactly once and remove it from its source, both before and after the table is hosted.

#### Scenario: Tab of the shown hand
- **WHEN** a player drops a table card on the tab of the hand that is shown
- **THEN** the card moves to the leftmost slot of the hand and is no longer on the table

#### Scenario: Tab of another hand
- **WHEN** a player drops a table card on the tab of another hand
- **THEN** the card moves into the tab, is added to the end of that hand, and is no longer on the table
