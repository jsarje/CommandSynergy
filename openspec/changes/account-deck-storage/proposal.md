# Proposal

## Why

Decks currently live only in browser localStorage, so they disappear or become inaccessible when a player changes devices or browsers. Issue #55 requires account-backed persistence and passwordless access so a player's deck library can follow their identity.

## What Changes

- Add email-only passwordless authentication using a short-lived OTP delivered by email.
- Add a server-owned account and persistent deck library protected by authenticated access.
- Automatically upload the browser-local deck library as the initial account library after the first successful login, after which account changes synchronize across devices.
- Preserve browser-local recovery and support explicit conflict handling when the local library differs from the account library.
- Add sign-in, sign-out, OTP status, migration, sync, and account recovery states to the deck library experience.

## Capabilities

### New Capabilities

- `passwordless-email-auth`: Request, verify, expire, and revoke email-based OTP login sessions.
- `account-deck-storage`: Store, load, update, and synchronize a user's deck library across browsers and devices.

### Modified Capabilities

- None.

## Impact

- ASP.NET Core authentication, OTP storage and verification, and email delivery configuration.
- A new durable data store and data access layer for users, OTP challenges, and account-owned decks.
- Blazor client and server session state, with browser localStorage retained as a local cache or recovery copy.
- Existing imported-deck normalization and duplicate-resolution behavior will be reused for migration and sync.
- API contracts, security tests, browser verification, deployment configuration, and database migration coverage.
