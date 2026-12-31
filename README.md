# CommandSynergy

[![AI Ready](https://img.shields.io/badge/AI--Ready-yes-brightgreen?style=flat)](https://github.com/johnpapa/ai-ready)

CommandSynergy is a developer-focused .NET 10 Blazor Web App to build, validate, and analyze Commander (EDH) Magic: The Gathering decks using server-authoritative rules and a local Parquet-backed card metadata snapshot.

> [!NOTE]
> This repository is primarily a local developer tool and workspace. It supports passwordless email authentication and account-backed deck storage when configured with PostgreSQL and Bird; it does not provide managed hosting.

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

Account endpoints require HTTPS. State-changing requests must include an `Origin` matching `AccountAuthentication:PublicOrigin`; account deck routes require the session cookie. See the [account API contract](specs/004-account-deck-storage/contracts/account-api.yaml) and [PostgreSQL/Bird configuration](CONTRIBUTING.md#account-storage-and-email).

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
- The Compose example runs the web app and migration job in Production, with PostgreSQL TLS enabled and a required persistent OTP hashing key. Its self-signed database certificate is trusted only for this local setup; use certificate verification for networked deployments.
- This Compose deployment is local-only: Caddy binds to `127.0.0.1` and uses `localhost`, while non-account workspace APIs do not have an app-wide access boundary. Do not expose Caddy or the app on a public interface.
- Caddy must forward `X-Forwarded-Proto: https`; the app uses forwarded scheme information to enforce HTTPS for account endpoints. Set `AccountAuthentication__PublicOrigin` to the exact HTTPS origin.

Use the checked-in [`docker-compose.yml`](docker-compose.yml) and [Caddyfile](Caddyfile). Copy [`.env.example`](.env.example) to `.env`, keep `ACCOUNT_PUBLIC_DOMAIN=localhost`, set a random PostgreSQL password, a base64-encoded random 32-byte `ACCOUNT_OTP_HASHING_KEY`, and valid Bird credentials, then run. Replace `bk_xxxxxxxxx` in `BIRD_API_KEY` with your real Bird API key before starting. Preserve the OTP key across restarts; rotating it invalidates outstanding challenges.

```powershell
docker compose pull
docker compose up -d
```

For a local source build, use [`docker-compose.override.yml`](docker-compose.override.yml). Docker Compose automatically loads this file alongside [`docker-compose.yml`](docker-compose.yml). It replaces the web and ingestion registry images with local builds and disables Caddy and Ofelia.

```powershell
docker compose build
docker compose up -d --build
docker compose --profile manual run --rm --build ingestion
```

The Caddy and Ofelia steps below apply to the registry-backed deployment. The local override disables both services. Development account routes allow same-origin plain HTTP on the loopback source-build port, while Production still requires HTTPS and a matching public origin.

1. The migrations service applies `AccountStorageDbContext` migrations before the web app starts.
2. Seed the shared card-metadata volume once with `docker compose --profile manual run --rm ingestion`.
3. Caddy serves local HTTPS on ports 80 and 443 bound only to `127.0.0.1`; its localhost certificate may need to be trusted by your browser.
4. Use a validated Bird sender address and Bird API key. Do not commit `.env` values.
5. Keep the explicit `name: shared-data` entry so Ofelia reuses the same named volume instead of a Compose-generated alias.

## Next steps & contribution

If you'd like to contribute, run the tests and follow the development and security guidelines in [CONTRIBUTING.md](CONTRIBUTING.md).

## License

See the repository LICENSE file.
