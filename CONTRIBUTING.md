# Contributing & Developer Guide

This document collects developer-facing instructions for building, testing, and security notes previously present in the README.

## Development

Restore, build, and test the full solution:

```powershell
dotnet restore src/CommandSynergy.slnx
dotnet build src/CommandSynergy.slnx
dotnet test src/CommandSynergy.slnx
```

Run the live dependency integration tests locally only:

```powershell
dotnet test src/CommandSynergy.slnx --filter "Category=LocalOnly"
```

Refresh the local metadata snapshot (ingestion tool):

```powershell
dotnet run --project src/CommandSynergy.Ingestion/CommandSynergy.Ingestion.csproj
```

## Account storage and email

The web app stores accounts, OTP challenges, sessions, and account decks in PostgreSQL. It does not apply EF migrations at startup. Account configuration uses the standard .NET configuration keys below; environment variables use double underscores in place of colons.

| Configuration key | Requirement |
|-------------------|-------------|
| `ConnectionStrings:Accounts` | PostgreSQL connection string with host, database, and username. Outside Development, use `SSL Mode=Require`, `VerifyCA`, or preferably `VerifyFull`. |
| `AccountAuthentication:PublicOrigin` | Exact public HTTPS origin with no path, query, or fragment, such as `https://decks.example.com`. State-changing account requests must send this origin. |
| `AccountAuthentication:OtpHashingKey` | Base64 encoding of exactly 32 random bytes. Required outside Development; Development generates a key if omitted. Store this value in a secret manager. |
| `AccountAuthentication:OtpLifetimeMinutes` | Defaults to `10`; accepted range is 1–30. |
| `AccountAuthentication:OtpMaxAttempts` | Defaults to `5`; accepted range is 1–10. |
| `AccountAuthentication:OtpMaxRequestsPerEmail` | Defaults to `3`; accepted range is 1–10. |
| `AccountAuthentication:OtpRequestWindowMinutes` | Defaults to `15`; accepted range is 1–60. |
| `AccountAuthentication:SessionLifetimeDays` | Defaults to `14`; accepted range is 1–30. |
| `AccountAuthentication:Cookie:Name` | Defaults to `__Host-CommandSynergy.Session`; names must use the `__Host-` prefix. |
| `AccountAuthentication:Cookie:Secure` / `HttpOnly` / `SameSite` | Must be `true` / `true` / `Strict`. |
| `Mailjet:PublicApiKey` | Mailjet public API key. Required outside Development. |
| `Mailjet:PrivateApiKey` | Mailjet private API key. Required outside Development. |
| `Mailjet:FromAddress` | A previously validated Mailjet sender address without a display name. |
| `Mailjet:FromName` | Defaults to `CommandSynergy`. |
| `Mailjet:BaseUrl` | Defaults to `https://api.mailjet.com/`; must be HTTPS. |

`src/CommandSynergy/appsettings.Development.json` provides local-only defaults for PostgreSQL at `localhost:5432`, Mailjet delivery configuration, and the HTTPS origin `https://localhost:7181`. Mailjet API keys are read from environment variables or user secrets outside this file. The Development-only PostgreSQL `SSL Mode=Disable` setting is not acceptable in other environments.

Apply migrations explicitly before running the app. For the local Development database, set the design-time connection string from the local settings and run:

```powershell
$settings = Get-Content -Raw src/CommandSynergy/appsettings.Development.json | ConvertFrom-Json
$env:ConnectionStrings__Accounts = $settings.ConnectionStrings.Accounts
dotnet ef database update --project src/CommandSynergy.Infrastructure/CommandSynergy.Infrastructure.csproj --startup-project src/CommandSynergy/CommandSynergy.csproj --context AccountStorageDbContext
```

In deployment, run the same `dotnet ef database update` command from a migration job with `ConnectionStrings__Accounts` supplied securely and configured for TLS. Do not commit production connection strings, OTP hashing keys, or Mailjet credentials to the repository or a Compose `.env` file.

Verify that the documented local and production settings are accepted and unsafe settings are rejected:

```powershell
dotnet test tests/CommandSynergy.WebUI.Tests/CommandSynergy.WebUI.Tests.csproj --no-restore --filter FullyQualifiedName~AccountConfigurationTests
```

## Browser integration tests

Install PowerShell 7, then install Playwright and its Chromium browser once:

```powershell
pwsh -File scripts/setup-playwright.ps1
```

In another terminal, start the web app:

```powershell
$env:DisableHttpsRedirection = "true"
dotnet run --project src/CommandSynergy --urls http://127.0.0.1:5136
```

Run the browser suite against that app:

```powershell
$env:COMMANDSYNERGY_BASE_URL = "http://127.0.0.1:5136/"
dotnet test tests/CommandSynergy.PlaywrightTests/CommandSynergy.PlaywrightTests.csproj
```

Browser tests are skipped during the regular solution test run unless `COMMANDSYNERGY_BASE_URL` is set. CI starts the app and runs this suite separately.

## Quality Notes

- External Scryfall access is wrapped in a typed `HttpClient` with standard .NET resilience handlers and safe fallback behavior.
- Local Parquet metadata remains authoritative on the server and is regenerated by the ingestion tool from Scryfall bulk data.
- Runtime Scryfall lookups remain available as a read-only fallback for cards missing from the current snapshot.
- Regression coverage includes domain rules, endpoint contracts, UI behavior, security-focused endpoint validation, and focused performance budget checks.

## Security Notes (OWASP review)

The following OWASP Top 10 controls were reviewed as part of implementation sign-off:

| Control | Finding | Disposition |
|---------|---------|-------------|
| A01 Broken Access Control | Account deck routes require an authenticated session and derive ownership from it; other workspace APIs remain intended for the local developer tool | Account endpoints enforce session authorization; do not expose non-account APIs beyond the intended network boundary |
| A03 Injection | Scryfall query values are escaped via `Uri.EscapeDataString`; account persistence uses EF Core and Npgsql | Satisfied |
| A05 Security Misconfiguration | Account startup validation requires an HTTPS origin, secure cookie policy, TLS PostgreSQL, a 32-byte OTP hashing key outside Development, and Mailjet API credentials outside Development; reverse proxies must preserve HTTPS forwarding | Satisfied |
| A08 Software and Data Integrity | OTP challenges are stored as keyed hashes, deck writes use revision guards, and Parquet writes use `.tmp` + `File.Move(overwrite:true)` for atomic snapshot replacement | Satisfied |
| A09 Security Logging and Monitoring | All Scryfall and metadata error paths log at `Warning` with structured message templates | Satisfied |

No high-severity issues remain open.

## Local workflow suggestions

- Run focused tests under `tests/` when changing domain, application, or infrastructure code.
- When updating Parquet snapshots, verify ingestion output in a disposable environment before replacing production snapshots.

## Contact

Open issues or PRs for feature requests, bug fixes, or security findings.
