# Spec Delta

## MODIFIED Requirements

### Requirement: Localize all application-owned interface text

CGS SHALL localize its authored and dynamically produced interface text across MainMenu, Settings, CardsExplorer, DeckEditor, PlayGame, and their shared or instantiated UI. This includes labels, buttons, dropdown options, input placeholders, tooltips, help, dialog prompts, loading/progress text, status messages, and user-facing errors. A coverage inventory SHALL identify each text source as localized or excluded with a reason.

#### Scenario: Traverse the application in a non-English language
- **WHEN** the player visits all five shipped scenes and opens their menus/dialogs in a supported non-English language
- **THEN** CGS-owned interface text uses that locale's catalog
- **AND** remaining original text is accounted for by an explicit scope exclusion

#### Scenario: Open a native dialog
- **WHEN** CGS opens a native dialog with its own title or prompt
- **THEN** that title or prompt uses the current language
