# Bracket Card Metadata Specification

## Purpose

Defines authoritative card metadata for December 2026 Game Changer membership and bracket category signals.

## Requirements

### Requirement: Official 2026 Game Changer membership
The system SHALL maintain the December 2026 official Game Changer membership additions and removals.

#### Scenario: Added membership
- **WHEN** metadata is refreshed for Griselbrand, Sylvan Primordial, Entomb, Demonic Consultation, Tainted Pact, Displacer Kitten, Mana Drain, Mox Opal, Mox Amber, or Gemstone Caverns
- **THEN** each card SHALL be pinned as a Game Changer

#### Scenario: Removed membership
- **WHEN** metadata is refreshed for Biorhythm, Coalition Victory, Consecrated Sphinx, or Panoptic Mirror
- **THEN** each card SHALL be pinned as not a Game Changer

### Requirement: Persisted bracket categories
The system SHALL persist category metadata for Disruption, Tutors, Resource Advantage, Permanent Fast Mana, and Combo Pieces.

#### Scenario: Category mapping
- **WHEN** a card is part of an app-owned curated mapping
- **THEN** the card metadata SHALL retain its applicable bracket category labels through snapshot and runtime mapping

#### Scenario: Metadata serialization
- **WHEN** card metadata or bracket analysis contracts are returned or stored
- **THEN** the category and permanent fast mana fields SHALL remain serialized consistently with the existing card metadata contract conventions

### Requirement: Permanent fast mana signal
The system SHALL provide an explicit permanent fast mana flag for bracket calculations.

#### Scenario: Permanent fast mana count
- **WHEN** the deck contains a card marked as permanent fast mana
- **THEN** the bracket assessment SHALL count it as a permanent fast mana signal

#### Scenario: Sol Ring exception
- **WHEN** Sol Ring is present
- **THEN** it SHALL NOT count against the permanent fast mana restriction even though it is a permanent fast mana card in general

### Requirement: Metadata source precedence
The system SHALL use Scryfall game_changer membership when available and SHALL maintain app-owned category and permanent fast mana mappings outside Scryfall-derived membership.

#### Scenario: Scryfall membership refresh
- **WHEN** Scryfall provides game_changer membership during ingestion or runtime mapping
- **THEN** the system SHALL use that value for cards outside the pinned December 2026 additions and removals
- **AND** the pinned December 2026 additions and removals SHALL override stale Scryfall membership values

#### Scenario: Curated category refresh
- **WHEN** Scryfall membership changes
- **THEN** the app SHALL continue to derive category and permanent fast mana status from its curated local mapping
