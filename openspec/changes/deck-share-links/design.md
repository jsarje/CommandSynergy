# Design

## Context

The deck workspace is rooted at `/`, while deck library records are persisted only in browser localStorage.
There is no database or server-owned deck persistence. Existing normalized snapshots already separate
card identity, quantities, commander roles, sections, and display metadata.

See `proposal.md` for the feature motivation and scope.

## Goals / Non-Goals

**Goals:**

- Produce a direct link that reopens the same resolved card snapshot.
- Keep sharing browser-local and avoid introducing authentication or server deck records.
- Reuse existing normalized deck, duplicate-resolution, validation, and analysis behavior.

**Non-Goals:**

- Live updates after the original deck is edited.
- Server-side public deck IDs or hosted sharing records.
- Sharing third-party account data, private user information, or custom workspace-only UI state.
- Preserving custom pile layout or analysis annotations in the snapshot.

## Decisions

### 1. Use a compact, versioned URL fragment payload

The share link SHALL use a fragment such as `#deck=v1.<base64url-gzip>`. Fragments are not sent in HTTP
requests, so the payload remains in the browser and is less likely to appear in server access logs.
The decoded payload SHALL be JSON or a compact binary equivalent containing the schema version,
deck name, commander and companion identities, and card entries with canonical card name, quantity,
and deck role.

The encoder SHALL prefer canonical card names over print-specific card IDs. Card names provide shorter
portable identities and rehydrate the deck through the existing card lookup. The payload SHOULD
compress names and repeated role/quantity data with GZip before unpadded base64url encoding.
Workspace-only metadata SHALL be excluded.

Alternatives considered:

- Query parameter: simpler but sends deck data to the server and may enter logs.
- Server short ID: provides shorter links but requires persistence, expiration, privacy, and public API work.
- Raw plaintext or raw JSON in the fragment: simpler to inspect but longer and easier to misuse.
- Printing-specific UUIDs: more exact for print representation but unnecessary for Commander deck identity and substantially longer.

### 2. Bound the complete URL

The final share URL SHALL have a configurable maximum encoded length of 8 KiB. The MVP SHALL measure
the complete URL, not only the decoded JSON. Payload generation SHALL fail before changing workspace
state when the limit is exceeded.

The complete URL limit keeps direct links compatible with common browsers and link-sharing surfaces.
An exact full-snapshot link remains preferable to a server fallback; the app SHALL not silently
truncate entries or replace them with an abbreviated deck.

Canonical card names are authoritative. Display names remain fallback metadata for cards that cannot
be resolved to a card at open time. The implementation SHALL include only deck-name, card-name,
quantity, commander/companion, and section/role data.

### 3. Reuse existing deck normalization and library flows

Opening a valid payload SHALL convert it into an imported normalized snapshot and enter the existing
browser-local library lifecycle. A name conflict SHALL use the existing update-versus-new-copy
resolution. Opening a shared deck SHALL take precedence over automatically reopening the previously
active local deck for that page load.

The existing card metadata lookup and deck validation/analysis services remain the source of truth.
The share link stores card identity and quantity, not a server-owned copy of analysis state.

### 4. Fail closed on payload validation

The fragment decoder SHALL require the declared schema version and SHALL validate deck name length,
entry count, quantities, role values, and canonical text fields. Invalid, unsupported, or oversized
payloads SHALL show a recoverable workspace error and SHALL not be passed to the plaintext import
parser.

### 5. Provide clipboard fallback

Link generation SHALL attempt browser clipboard copy. If clipboard access is denied or unavailable,
the UI SHALL display a selectable read-only link and SHALL not report copy success.

## Risks / Trade-offs

- [Large URL] -> 8 KiB complete-URL limit, GZip plus base64url, compact card names, and explicit overflow feedback.
- [Stale card metadata] -> Store canonical card names plus display-name fallback and rehydrate through current metadata lookup.
- [Fragment visibility] -> Link recipients can read shared deck data; there is no secret or authorization boundary.
- [Origin changes] -> A link remains usable only while it points to a deployed copy that understands the versioned fragment.
- [Malformed data] -> Strict schema validation and no markup rendering.
- [Duplicate names] -> Reuse the existing library duplicate-resolution UI rather than silently replacing decks.

## Migration Plan

This is additive and browser-only. No database migration or server route deployment is required.
Schema version `1` SHALL be supported; later schema versions are rejected visibly until the app adds
decode support. Rollback removes the share UI and fragment handling; existing browser-local decks
remain unchanged.

## Open Questions

None for this proposal.
