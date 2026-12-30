# Spec Delta

## Purpose

Lets Commander players share a direct link that opens a fixed snapshot of a deck in CommandSynergy without exporting and reimporting text.

## ADDED Requirements

### Requirement: Generate a fixed deck snapshot link

The system SHALL generate a direct link from the current deck snapshot and SHALL mark the payload as a versioned deck-sharing format.

#### Scenario: Generate a valid link
- **WHEN** a user requests sharing from a workspace containing one or more resolved deck cards
- **THEN** the system SHALL create a link whose fragment contains a compact, versioned representation of the deck name and canonical card entries needed to reopen the deck
- **AND** the system SHALL copy or prepare the link for copying without navigating away from the workspace

#### Scenario: Compact identity representation
- **WHEN** the share payload contains deck cards
- **THEN** the system SHALL use canonical card names and quantities rather than workspace-only metadata
- **AND** the system SHALL compress the payload before base64url encoding it

#### Scenario: Snapshot does not track later edits
- **WHEN** the original deck changes after a share link is generated
- **THEN** the link SHALL continue to open the deck snapshot that was present when it was generated

### Requirement: Open a shared deck snapshot

The system SHALL restore a shared deck snapshot into the workspace without requiring text export or text import steps.

#### Scenario: Open a supported shared link
- **WHEN** a user opens a link with a valid, supported deck-sharing payload
- **THEN** the system SHALL hydrate the deck card entries and display the deck in the workspace
- **AND** the deck SHALL participate in existing validation and analysis workflows

#### Scenario: Shared deck conflicts with a local deck name
- **WHEN** the opened snapshot has the same name as an existing browser-local deck
- **THEN** the system SHALL preserve both choices for the user and SHALL offer update or create-new-copy resolution using the existing deck-library behavior

### Requirement: Preserve privacy and payload limits

The system SHALL keep shared deck data out of normal application server requests and SHALL reject oversized or malformed payloads safely.

#### Scenario: Deck data stays in the URL fragment
- **WHEN** a share link is generated or opened
- **THEN** the deck payload SHALL reside in the URL fragment rather than the server path or query string
- **AND** the application SHALL not create a server-side deck record merely to resolve the link

#### Scenario: Oversized deck snapshot
- **WHEN** the complete generated URL exceeds the configured 8 KiB limit
- **THEN** the system SHALL explain that the link could not be generated
- **AND** the system SHALL leave the workspace unchanged
- **AND** the system SHALL not silently omit cards or create a server-stored fallback

#### Scenario: Malformed or unsupported link
- **WHEN** a user opens a fragment that is malformed, corrupted, or from an unsupported sharing schema version
- **THEN** the system SHALL show a recoverable error
- **AND** the system SHALL not execute markup or treat the payload as text deck import input

### Requirement: Report share-link status

The system SHALL present concise status for link preparation and copying.

#### Scenario: Clipboard succeeds
- **WHEN** the browser copies the generated link successfully
- **THEN** the system SHALL report success and SHALL keep the link available for retry

#### Scenario: Clipboard is unavailable
- **WHEN** the browser cannot copy to the clipboard
- **THEN** the system SHALL provide a selectable link or another visible copy path
- **AND** the system SHALL not claim that copying succeeded
