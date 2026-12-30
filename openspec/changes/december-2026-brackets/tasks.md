# Tasks

## 1. Extend card bracket metadata

- [ ] 1.1 Add category and permanent fast mana fields to `CardProfile`, metadata records, and Parquet row mappings, then verify infrastructure metadata tests cover round-trip persistence.
- [ ] 1.2 Add a centralized curated December 2026 membership/category map with the named additions and removals, the five categories, and the Sol Ring exception, then verify pinned infrastructure tests pass.
- [ ] 1.3 Update ingestion and runtime Scryfall mapping to prefer `game_changer` membership while applying curated categories and permanent fast mana data, then verify metadata refresh and fallback tests pass.

## 2. Replace bracket resolution logic

- [ ] 2.1 Update bracket resolution inputs and the domain engine to implement the official Bracket 1 through 5 minimum-bracket boundaries, then verify domain boundary tests pass.
- [ ] 2.2 Preserve plain-deck Bracket 1 or 2 resolution from existing synergy signals, then verify focused bracket engine tests cover no-signal decks.
- [ ] 2.3 Update bracket calculation to count permanent fast mana Game Changers with the Sol Ring exception, extra-turn intent, two-card combos, and mass land denial, then verify application analysis tests pass.

## 3. Update bracket explanations and contracts

- [ ] 3.1 Extend serialized bracket and card metadata contracts with official names, category labels, limit explanations, and additive metadata fields, then verify contract serialization tests pass.
- [ ] 3.2 Update the bracket Blazor panel to show `Bracket N - Official Name`, category-labelled factors, pass/fail limit explanations, and minimum-read/heuristic caveats, then verify component tests pass.
- [ ] 3.3 Update the relevant browser verification recipe only if it asserts bracket presentation, then verify the recipe reaches and covers the changed bracket state.

## 4. Complete pinned coverage and validation

- [ ] 4.1 Add pinned tests for all named Game Changer additions/removals and all five category mappings plus Sol Ring, then verify the targeted infrastructure test projects pass.
- [ ] 4.2 Add Bracket 1 through 5 and boundary tests for Game Changer count, permanent fast mana count, extra-turn heuristic, two-card combo, and mass land denial, then verify domain and application test projects pass.
- [ ] 4.3 Run restore, build, and the full automated test suite, then verify all three commands succeed.

## Workflow follow-up

- Archive this change after the implementation and review workflow is complete and a human has approved the diff.
