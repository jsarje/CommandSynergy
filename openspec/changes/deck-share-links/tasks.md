# Tasks

## 1. Payload Model and Codec

- [ ] 1.1 Add a versioned compact share-payload contract and strict GZip/base64url decoder/encoder, and verify round-trip, complete-URL size-limit, malformed, and unsupported-version tests pass.
- [ ] 1.2 Convert the current workspace deck snapshot to compact canonical-name entries and back into the existing normalized snapshot, and verify quantities, names, commanders, and companions remain accurate.
- [ ] 1.3 Document the share payload's privacy and size constraints in the feature specification and design, and verify `openspec validate deck-share-links --strict` passes.

## 2. Workspace Opening Flow

- [ ] 2.1 Parse a supported `#deck=...` fragment before the workspace restores its previously active browser-local deck, and verify a shared snapshot takes precedence on first render.
- [ ] 2.2 Add a shared-deck error state for malformed, unsupported, and oversized payloads, and verify the workspace remains usable after an invalid link.
- [ ] 2.3 Route a valid shared snapshot through existing normalized-deck and duplicate-name resolution behavior, and verify the resulting deck can enter validation and analysis.

## 3. Share Action and Clipboard UX

- [ ] 3.1 Add a share action to the deck export/library surface and generate a fixed snapshot link, and verify the UI remains on the workspace and reports success or failure.
- [ ] 3.2 Add clipboard fallback for denied or unavailable clipboard access, and verify the generated link is visible and selectable.
- [ ] 3.3 Add accessible status copy and loading/error states, and verify bUnit coverage for success, failure, and oversized-payload states.

## 4. Verification and Documentation

- [ ] 4.1 Add focused view-model and component tests for fixed-snapshot generation, invalid fragments, opening precedence, and duplicate-name behavior, and run the relevant test project.
- [ ] 4.2 Add a browser verification recipe that reaches the share action and proves the link opens an equivalent fixed snapshot, and verify it against the live app.
- [ ] 4.3 Update product-facing feature documentation and the relevant deck-library verification feature map, and verify documentation references and commands are accurate.

## Workflow follow-up

- Leave implementation to the apply phase after this change is reviewed.
- Archive only after implementation, tests, and human review are complete.
