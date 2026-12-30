# Proposal

## Why

Sharing a deck currently requires exporting text and asking another player to reimport it.
Issue #56 asks for a direct permanent link that opens the deck in CommandSynergy immediately.

## What Changes

- Add a share action that creates a versioned, fixed-snapshot link for the current deck.
- Compact and encode the deck payload in the URL fragment so deck data is not sent to the application server or included in normal server request logs.
- Keep the URL within a bounded length and explain when a full snapshot cannot fit; do not silently omit cards or create a server-stored fallback.
- Open a shared deck into the workspace as a local copy, using the existing card lookup and validation flows.
- Show copy success, payload-too-large, malformed-link, and duplicate-deck recovery states.
- The shared snapshot will not update when the original deck is edited later.

## Capabilities

### New Capabilities

- `deck-sharing`: Direct URL sharing of a fixed Commander deck snapshot, including generation and opening behavior.

### Modified Capabilities

- None.

## Impact

- Blazor workspace and deck library UI in `src/CommandSynergy/Components/Pages/` and `src/CommandSynergy/Components/Decks/`.
- Client-side URL and browser clipboard handling.
- Existing imported-deck normalized snapshot and browser-local library state.
- New browser-only unit and Playwright coverage.
- No API, database, authentication, or server persistence is required for the MVP.
