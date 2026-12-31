# CommandSynergy

[![AI Ready](https://img.shields.io/badge/AI--Ready-yes-brightgreen?style=flat)](https://github.com/johnpapa/ai-ready)

CommandSynergy is a developer-focused .NET 10 Blazor Web App to build, validate, and analyze Commander (EDH) Magic: The Gathering decks using server-authoritative rules and a local Parquet-backed card metadata snapshot.

> [!NOTE]
> This repository is primarily a local developer tool and workspace. It supports passwordless email authentication and account-backed deck storage when configured with PostgreSQL and Mailjet; it does not provide managed hosting.

## What it does

- Validate Commander legality and deck rules using a centralized domain ruleset.
- Provide fast card search backed by a derived, client-friendly index generated from a Parquet snapshot of Scryfall data.
- Produce deck analyses (brackets, synergy matrices, and other metrics) driven by server-side logic.
- Offer an interactive workspace UI for organizing piles and inspecting card faces while keeping analysis and validation synchronized with server logic.

## Key features

- `GET /api/cards/search` — search the derived card index.
- `POST /api/decks/validate` — validate deck legality and surface rule violations.
- `POST /api/decks/analyze` — compute bracket and synergy outputs for a deck.
- `POST /api/auth/email-otp/request` — request a generic passwordless email verification challenge.
- `POST /api/auth/email-otp/verify` — verify a challenge and establish the account session cookie.
- `GET /api/auth/session` — read the current authenticated account identity and session expiry.
- `POST /api/auth/sign-out` — revoke the session and return browser-cache preservation instructions.
- `GET /api/account/decks` — load the signed-in account's deck library.
- `POST /api/account/decks/mutations` — apply revision-guarded save, update, removal, and active-deck mutations.
- Parquet-backed metadata with a separate ingestion tool that regenerates the authoritative snapshot from Scryfall bulk data.

Account endpoints require HTTPS. State-changing requests must include an `Origin` matching `AccountAuthentication:PublicOrigin`; account deck routes require the session cookie. See the [account API contract](specs/004-account-deck-storage/contracts/account-api.yaml) and [PostgreSQL/Mailjet configuration](CONTRIBUTING.md#account-storage-and-email).

## Theme analysis

- Theme analysis ranks deck themes, computes a qualitative synergy score, and reports commander alignment directly in the workspace.
- The ingestion pipeline now pre-computes per-card `ThemeSignals` into the Parquet snapshot so deck analysis stays fast at request time.
- Optional EDHREC enrichment is SSRF-guarded, cached for 15 minutes, and degrades cleanly to local-only scoring when unavailable.
- The workspace keeps the last successful theme result visible while a refresh is in flight so deck edits do not blank the analysis panel.

## Architecture overview

- `src/CommandSynergy`: Blazor Web App, JSON endpoints, and interactive workspace shell.
- `src/CommandSynergy.Client`: Interactive client services for workspace integration.
- `src/CommandSynergy.Domain`: Domain rules, deck entities, and analysis models.
- `src/CommandSynergy.Application`: Search, validation, and analysis orchestration.
- `src/CommandSynergy.Infrastructure`: Scryfall adapters, Parquet metadata access, caching, and telemetry.
- `src/CommandSynergy.Ingestion`: Console tool to refresh the Parquet snapshot.

## Containers

- GitHub Actions publishes two GHCR images from `main`: `ghcr.io/jsarje/commandsynergy-web` and `ghcr.io/jsarje/commandsynergy-ingestion`.
- Both containers should point `CardMetadata__SnapshotDirectory` at the same mounted directory so the web app and scheduled ingestion jobs read and write the same Parquet snapshot.
- The complete Compose example includes PostgreSQL, Caddy, the migrations job, the web app, the ingestion job, and Ofelia. Mailjet delivery is an external API dependency. Provide Mailjet and PostgreSQL secrets through environment variables and keep the app's HTTP port private behind Caddy.
- Caddy must forward `X-Forwarded-Proto: https`; the app uses forwarded scheme information to enforce HTTPS for account endpoints. Set `AccountAuthentication__PublicOrigin` to the exact public HTTPS origin.

Use the checked-in [`docker-compose.yml`](docker-compose.yml) and [Caddyfile](Caddyfile). Copy [`.env.example`](.env.example) to `.env`, set the public domain and secrets, then run:

```powershell
docker compose pull
docker compose up -d
```

1. The migrations service applies `AccountStorageDbContext` migrations before the web app starts.
2. Seed the shared card-metadata volume once with `docker compose --profile manual run --rm ingestion`.
3. Caddy exposes the app on ports 80 and 443; keep port 8080 private.
4. Use a validated Mailjet sender address and Mailjet API credentials. Do not commit `.env` values.
5. Keep the explicit `name: shared-data` entry so Ofelia reuses the same named volume instead of a Compose-generated alias.

## Next steps & contribution

If you'd like to contribute, run the tests and follow the development and security guidelines in [CONTRIBUTING.md](CONTRIBUTING.md).

## License

See the repository LICENSE file.
