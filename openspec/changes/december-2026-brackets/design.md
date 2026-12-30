# Design

## Context

The current implementation is described in `proposal.md` and has weighted bracket factors in `BracketEngine` and `BracketCalculationService`, while card category metadata has no persistent fields beyond `IsGameChanger` and `IsMassLandDenial`. The authoritative runtime source is the local Parquet snapshot, with Scryfall used for refresh and fallback mapping. This change spans the domain model, application analysis, infrastructure ingestion and Parquet mapping, serialized contracts, and the Blazor bracket panel.

## Goals / Non-Goals

**Goals:**
- Represent the five December 2026 bracket categories and permanent fast mana as persisted card metadata.
- Use rule-based bracket limits with existing plain-deck synergy resolution as the fallback.
- Propagate bracket names and explanatory signals through contracts and UI.
- Add pinned tests for membership and boundary behavior.

**Non-Goals:**
- Target-bracket validation.
- Category search filters.
- Replacing the existing combo analysis or card metadata snapshot authority.
- Treating heuristic extra-turn or combo intent as official classification.

## Decisions

### Separate membership from category metadata
`IsGameChanger` remains the membership source, while category membership is stored as explicit metadata, and permanent fast mana gets a separate flag. Scryfall supplies membership refreshes where available; an app-owned curated mapping supplies category and permanent fast mana values. This avoids encoding category or fast-mana rules in Scryfall text parsing.

Alternative: derive all signals from oracle text. Rejected because the rules are curated and oracle text is not stable enough for pinned membership.

### Keep authoritative metadata additive
The `CardProfile`, Parquet row, metadata record, ingestion mapper, runtime mapper, and serialized card contracts should gain additive fields. Existing fields remain compatible. UTC ticks and current snapshot replacement patterns remain unchanged.

Alternative: place the curated map in a separate runtime-only lookup. Rejected because it would create a second source of truth outside the Parquet snapshot.

### Model bracket limits in the domain engine
`BracketResolutionInput` should carry explicit counts for Game Changers, permanent fast mana Game Changers, extra-turn intent, two-card combos, infinite combos only where useful, and mass land denial. `BracketEngine` should determine the minimum bracket by ordered rule constraints, then preserve synergy-based resolution only for a deck with no bracket-defining signals.

Alternative: continue weighted factors and only add thresholds. Rejected because it cannot explain official limits cleanly or enforce the permanent fast mana and intent boundaries.

### Preserve weighted factor types as UI explanations
The existing factor list can remain the explanation payload, but bracket weight semantics should no longer decide the level. A pass/fail summary should be added to the bracket contract, and factors should identify category labels and relevant cards. If the contract shape becomes expansive, use separate counts and limit explanations rather than overloading `Weight`.

Alternative: remove factors completely. Rejected because existing UI and contract consumers already expose them and they are useful for card-level explanations.

### Apply the Sol Ring exception at counting time
The permanent fast mana count excludes Sol Ring explicitly. The general permanent fast mana flag still describes the card as permanent fast mana; bracket counting applies the exception rather than erasing the metadata flag.

Alternative: omit permanent fast mana metadata on Sol Ring. Rejected because category metadata should describe the card generally and the exception is bracket-rule-specific.

## Risks / Trade-offs

- Curated category mappings may drift from future official updates -> Pin membership/category tests and keep mappings centralized with named update metadata.
- Extra-turn and two-card combo detection remains heuristic -> Label intent checks as caveated deck signals in every user-visible explanation.
- Parquet schema changes can require snapshot refreshes -> Keep fields additive and preserve fallback behavior for missing or older snapshots.
- Changing contract fields can invalidate cached UI payloads -> Add additive fields and update serialization tests; preserve existing required fields.

## Migration Plan

1. Extend card metadata types and Parquet row mapping.
2. Refresh curated membership/category mappings and ingestion/runtime mapping.
3. Replace bracket resolution logic and contract fields while retaining the existing plain-deck fallback.
4. Update the bracket panel and focused tests.
5. Refresh `cards.parquet` or allow runtime fallback to operate read-only until the snapshot is refreshed.

Rollback is additive: remove the new resolution mapping from the UI or restore a prior snapshot if the rule update is reverted. Existing snapshots remain readable because metadata fields are additive.

## Open Questions

No open questions remain. The issue scope defines the metadata set, bracket boundaries, presentation requirement, and exclusions.
