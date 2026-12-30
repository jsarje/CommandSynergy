# Bracket Assessment Specification

## Purpose

Defines the observable Commander bracket result and explanations produced from December 2026 deck signals.

## Requirements

### Requirement: Rule-based minimum bracket assessment
The system SHALL resolve the deck's minimum bracket from the official December 2026 limits instead of weighted bracket pressure.

#### Scenario: Plain deck with no bracket-defining signals
- **WHEN** a deck has no multiple-extra-turn intent, intended combo, Game Changer, fast mana, or mass land denial signals
- **THEN** the system SHALL preserve the existing Bracket 1 or Bracket 2 synergy-based plain-deck resolution

#### Scenario: Exhibition and Battlecruiser restrictions
- **WHEN** a deck contains any Game Changer, multiple-extra-turn intent, or mass land denial signal
- **THEN** the system SHALL resolve it above Bracket 2

Detected two-card combos SHALL remain heuristic factors. The application SHALL NOT infer intent or escalate a bracket from combo detection alone.

#### Scenario: Clash restrictions
- **WHEN** a deck has three or fewer Game Changers, no permanent fast mana Game Changer, no multiple-extra-turn intent, no two-card combo used as evidence of intent, and no mass land denial
- **THEN** the system SHALL permit a Clash read at Bracket 3

#### Scenario: High-Power restrictions
- **WHEN** a deck has up to six Game Changers and up to three permanent fast mana Game Changers but no mass land denial
- **THEN** the system SHALL permit a High-Power read at Bracket 4

#### Scenario: Unlimited restrictions
- **WHEN** a deck exceeds the Bracket 4 restrictions or is otherwise outside the lower bracket limits
- **THEN** the system SHALL return Bracket 5 Unlimited

### Requirement: Bracket signal explanations
The system SHALL identify which official bracket limits pass or fail for the assessed deck.

#### Scenario: Passing and failing limit explanations
- **WHEN** the bracket assessment is displayed
- **THEN** the UI SHALL show the bracket level and official name and SHALL explain the relevant Game Changer, permanent fast mana, extra-turn, two-card combo, and mass land denial results

#### Scenario: Intent-based heuristic caveat
- **WHEN** extra-turn intent or another intent-based signal contributes to the result
- **THEN** the UI SHALL present it as a caveated heuristic and SHALL NOT claim that it proves official or legal intent

The extra-turn heuristic SHALL treat two or more extra-turn effects as multiple-extra-turn intent.

#### Scenario: Minimum-read caveat
- **WHEN** an assessment is shown
- **THEN** the UI SHALL state that the result is a deck signal or minimum-bracket read rather than an official classification

### Requirement: Bracket presentation
The system SHALL include the official name in the displayed bracket and Game Changer category labels in bracket factors and summary counts.

#### Scenario: Named bracket presentation
- **WHEN** a result at level 1, 2, 3, 4, or 5 is presented
- **THEN** the UI SHALL display it in the form `Bracket N - Official Name`

#### Scenario: Category-labelled factors
- **WHEN** category-mapped Game Changers contribute to the result
- **THEN** the UI SHALL include the category labels in bracket factors and summary counts
