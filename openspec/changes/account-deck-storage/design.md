# Design

## Context

The app currently combines Interactive Server and WebAssembly rendering with browser-local deck persistence. It has no authentication packages, database context, or server-owned deck model. See `proposal.md` for the feature motivation.

## Goals / Non-Goals

**Goals:**

- Add passwordless account identity and durable server storage without passwords.
- Reuse the existing normalized deck snapshot model for account records and browser migration.
- Preserve browser usability and make account synchronization conflict-safe.
- Keep identity and email delivery replaceable from application code.

**Non-Goals:**

- Social login, passkeys, password reset, or account recovery outside email OTP.
- Public sharing records or shared-deck links; those remain in `deck-share-links`.
- Real-time multi-device editing or collaborative deck editing.
- Cross-provider account linking or migration from third-party identity systems.

## Decisions

### 1. Use ASP.NET authentication with short-lived OTP challenges

The server SHALL create an email OTP challenge, hash or otherwise one-way encode the code, enforce expiry and attempt limits, and issue an authenticated session cookie only after successful verification.

Equivalent responses for known and unknown addresses reduce account enumeration. OTP values and delivery bodies SHALL not appear in normal application logs.

Alternatives considered:

- Password plus reset flow: rejected because the issue requires no password.
- Magic link without a code: simpler for some users but weaker because email clients can prefetch links and the issue is written around OTP.
- Third-party identity provider: defers account security but adds vendor configuration and does not fit an explicit self-hosted MVP choice.

### 2. Use PostgreSQL and EF Core for account data

PostgreSQL SHALL store accounts, OTP challenges, deck records, and synchronization metadata. EF Core SHALL isolate persistence behind application interfaces and prepare a migration path for schema changes.

Deck records SHALL use stable record identifiers, account ownership, normalized snapshot JSON or normalized child data, and updated/revision timestamps. Authorization SHALL derive ownership from the authenticated account and SHALL never trust a user-supplied account identifier.

Alternatives considered:

- SQLite: simpler for local development but less suitable for container replicas and concurrent account updates.
- In-memory or file storage: rejected because account data must survive restarts and remain available across devices.
- Managed database only: possible later but not required for the self-hosted MVP.

### 3. Add an email delivery abstraction with Mailjet first

An `IEmailSender`-style application abstraction SHALL generate OTP delivery, and the implementation SHALL use the configurable Mailjet Send API. Provider-specific delivery can later add another adapter.

Mailjet public and private API keys, sender address, sender name, and API base URL SHALL come from configuration and secrets. OTP text SHALL have no clickable tracking or external redirect target.

Alternatives considered:

- Direct provider SDK: fewer abstraction costs in one provider but creates avoidable coupling.
- Provider-specific SDKs outside the Mailjet adapter: rejected for the MVP in favor of the provider-neutral email sender boundary.

### 4. Merge browser data on the first successful login

After first login, the client SHALL present the browser-local library to the server as an explicit initial migration payload. The server SHALL accept records not present in the account, then return the resulting account library and per-mutation results.

The migration SHALL be idempotent and keyed by existing browser record IDs. Duplicate names SHALL reuse existing normalized deck duplicate-resolution behavior: users choose update-existing or keep-separate-copy rather than silently replacing content.

The server does not keep a separate browser-source migration ledger. The client keeps per-record migration status in its browser sync state and reconstructs acknowledgments after cache loss by refreshing the account library and reconciling stable imported deck IDs. Identical records are acknowledged; divergent content under a matching ID is surfaced as a revision conflict instead of being silently accepted or overwritten. Account-scoped mutation receipts make retries of the same mutation batch safe.

Alternatives considered:

- Server library wins: predictable but loses local decks.
- Automatic local merge without review: fastest but can overwrite divergent account state.
- Manual re-import only: rejected because the accepted first-login behavior is automatic migration.

### 5. Synchronize with per-record revisions

Each account deck record SHALL carry a stable ID and revision metadata. Mutations SHALL include the expected revision, so stale writes can be rejected and re-presented as conflicts. The browser SHALL retain pending mutations and the latest synchronized library in localStorage.

The initial implementation can use load/save/retry operations rather than real-time push. A successful reconnect SHALL synchronize pending mutations or present a deterministic conflict before the account copy is overwritten.

The browser SHALL keep the existing unauthenticated deck library separate from account synchronization state. Sign-out SHALL clear the account identity and account-only synchronized records, while retaining an explicitly unauthenticated recovery copy of the local library and unsent mutations. It SHALL not purge unsent work or present that work as already synchronized.

Alternatives considered:

- Last-write-wins: simpler but can lose deck edits.
- Full-library replacement: avoids merge logic but creates avoidable conflicts and may overwrite concurrent edits.
- Real-time SignalR synchronization: useful later but not required for the issue's cross-device persistence goal.

### 6. Keep API and UI states explicit

The server SHALL expose auth challenges and account-library operations through authenticated HTTP endpoints. The UI SHALL distinguish not signed in, OTP pending, verifying, signed in, migrating, synchronized, offline/pending, conflict, and delivery/server error states.

The existing normalized deck contracts remain the serialization boundary. Account ownership, revisions, and mutation receipts stay server-side; per-record migration status stays in browser sync state.

State-changing account and deck endpoints SHALL require antiforgery protection or equivalent origin validation in addition to the authenticated session cookie. The session cookie SHALL remain Secure and HTTP-only with an explicit restrictive SameSite policy; HTTPS SHALL be required for account routes.

## Risks / Trade-offs

- [Email delivery availability] -> Configurable Mailjet adapter, delivery state, retry guidance, and no unauthenticated account access on delivery failure.
- [OTP brute force] -> Hashed challenge storage, expiry, attempt limits, throttled requests, and generic responses.
- [Cross-device conflict] -> Stable record IDs, revisions, pending local mutations, and explicit conflict choices.
- [Local migration failure] -> Stable imported deck IDs, account-scoped mutation receipts, retained browser copies, and browser-local retry status.
- [PostgreSQL availability] -> Clear sync errors, local cache preservation, health/readiness coverage, and rollback-safe migrations.
- [Session theft] -> Secure, HTTP-only, SameSite cookies plus HTTPS deployment and explicit sign-out revocation.

## Migration Plan

Add PostgreSQL migrations and identity/deck tables before enabling account routes. Deploy OTP and account endpoints with UI gated behind a product configuration flag if staged rollout is required.

On first login, migrate browser records through the existing normalization model. Keep localStorage data until each save is acknowledged by the server, and retain the active-deck selection. After sync-state loss, refresh the account library and reconcile stable deck IDs before queuing any saves; account-scoped mutation receipts replay an uncertain batch safely.

Rollback SHALL disable account UI and routes without deleting account records. Existing browser-local decks remain usable, and no migration is considered complete unless the server confirms the corresponding save.
