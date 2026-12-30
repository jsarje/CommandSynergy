# Proposal

## Why

CommandSynergy currently uses a weighted bracket heuristic and a boolean Game Changer flag, so it does not represent the December 2026 Commander bracket limits or official card categories. The app needs to adopt the announced rule-based minimum-bracket signals while keeping intent checks clearly identified as heuristics rather than official classifications.

## What Changes

- Extend authoritative card metadata with Game Changer categories and a permanent fast mana signal, including the Sol Ring exception.
- Refresh pinned official Game Changer membership additions and removals for the December 2026 rules.
- Replace weighted bracket resolution for bracket-defining signals with rule-based minimum-bracket checks for Brackets 1 through 5.
- Preserve plain-deck resolution of Bracket 1 or 2 from existing synergy signals.
- Show official bracket names, category labels, limit pass/fail explanations, and the deck-signal caveat in the UI.
- Update serialized metadata and bracket contracts and add pinned membership and boundary tests.

## Capabilities

### New Capabilities

- `bracket-assessment`: Rule-based minimum-bracket assessment and the explanation users receive for 2026 Commander bracket limits.
- `bracket-card-metadata`: Persisted and curated card metadata for Game Changer categories and permanent fast mana status.

### Modified Capabilities

- None.

## Impact

Affected domain and application bracket services, card metadata models and Parquet mapping, ingestion and Scryfall mapping, serialized API contracts, the bracket Blazor panel, and existing domain, application, infrastructure, and Web UI tests.
