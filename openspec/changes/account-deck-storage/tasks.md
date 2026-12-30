# Tasks

## 1. Persistence and Configuration

- [ ] 1.1 Add PostgreSQL and EF Core infrastructure plus account, OTP challenge, deck, and revision data mappings, and verify migrations create a clean test database.
- [ ] 1.2 Add configuration models for PostgreSQL, secure auth cookies, OTP limits, and SMTP, and verify required production settings fail closed.
- [ ] 1.3 Add an account and deck application contract set, and verify existing serialization tests cover the new contracts.

## 2. Passwordless Authentication

- [ ] 2.1 Implement normalized email OTP challenge creation with expiry, attempt limits, hashed code storage, and generic responses, and verify known/unknown email enumeration behavior.
- [ ] 2.2 Implement OTP verification and authenticated session issuance, and verify valid, invalid, expired, reused, and wrong-email challenges.
- [ ] 2.3 Implement the email sender abstraction and configurable SMTP adapter, and verify delivery and failure states with a local test transport.
- [ ] 2.4 Implement sign-out and protected account authorization, and verify another account cannot load or mutate protected deck data.

## 3. Account Deck Storage

- [ ] 3.1 Add account-owned deck CRUD and active-deck persistence, and verify account isolation and revisioned mutations.
- [ ] 3.2 Add account API endpoints for load, save, update, remove, and active selection, and verify endpoint contracts and authorization tests.
- [ ] 3.3 Add browser pending-sync and latest-synchronized cache handling, and verify offline edits are retained and account data is never reported as saved prematurely.
- [ ] 3.4 Add cross-device revision conflict detection and deterministic conflict choices, and verify stale writes do not overwrite newer deck content.

## 4. Browser Migration

- [ ] 4.1 Add first-login migration from the existing browser library, keyed by stable record IDs, and verify automatic migration is idempotent.
- [ ] 4.2 Reuse existing normalized-deck duplicate resolution for name conflicts, and verify update-existing and keep-separate-copy outcomes.
- [ ] 4.3 Add per-record migration acknowledgment and retry state, and verify partial migration retains browser records and reports pending items.

## 5. Blazor Experience

- [ ] 5.1 Add email and OTP entry states, sign-out behavior, and accessible status messaging, and verify component tests for success and error states.
- [ ] 5.2 Add account-library loading, migration, sync, offline, and conflict states to the workspace, and verify state transitions in view-model tests.
- [ ] 5.3 Update the browser verification feature recipe for login, migration, reload across a second browser context, sign-out, and conflict recovery.

## 6. Verification and Documentation

- [ ] 6.1 Update API contract documentation and the README API list for account and OTP endpoints, and verify contract serialization tests pass.
- [ ] 6.2 Update deployment and configuration documentation for PostgreSQL and SMTP, and verify the documented settings are accepted.
- [ ] 6.3 Run focused account/auth, application, infrastructure, Web UI, and browser tests, and verify the full solution test command passes.

## Workflow follow-up

- Implement through the OpenSpec apply phase after the change has been reviewed.
- Run `openspec validate account-deck-storage --strict` and archive only after implementation, tests, and human review are complete.
