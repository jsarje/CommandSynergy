# Account sign-in and sync

Exercise passwordless sign-in, first-login migration, account-library restoration in a second browser context, conflict recovery, and sign-out through the real workspace.

## Preconditions

- The verify skill's Doctor check passes for a unique HTTPS origin.
- A dedicated PostgreSQL database is reachable, its account migrations are applied, and Bird API credentials plus a validated sender address are configured. Replace `bk_xxxxxxxxx` with the real Bird API key. Do not use production services or a personal mailbox.
- Use a unique browser instance for each context. Both contexts must open the same HTTPS origin but have separate browser storage.
- The account email used for the run can receive OTP messages from the Bird test sender.
- Card search is available if needed to create a non-empty local deck before sign-in.

## Browser journey

1. In the first browser context, build a non-empty deck and save it to Deck Library under a run-specific name. Confirm `Library (1)` and that `command-synergy.imported-decks` has a non-empty value. Do not copy or decode the stored value.
2. Open account access, enter the isolated test email, and request a one-time code. Retrieve the newest code from the Bird test inbox and enter it in the UI. Confirm the workspace shows the signed-in state.
3. Wait for migration and synchronization to finish. Open Deck Library and confirm the migrated deck and active selection are present and the account status reports synchronization. The local browser copy must remain available.
4. Open the same HTTPS origin in a second, isolated browser context. Sign in to the same test account and wait for the account library to load. Open Deck Library and confirm the account deck is restored there. Reload this context and verify the deck and active selection remain.
5. To exercise a revision conflict, use the linked-deck `Saved deck name` field and `Rename deck` button to rename the deck in the first context, then wait for synchronization. In the second context, enter a different name in its stale `Saved deck name` field and choose `Rename deck`. Confirm a conflict is reported, choose `Use account library`, and verify the first context's winning name is shown in the second context.
6. Sign out in the second context. Confirm account-only status is cleared while the local deck remains available, then reload and verify that the local copy is still present.
7. Clean up only this run's test data. While signed in, delete the account deck through Deck Library in the first context and wait for synchronization. In each browser context, delete any remaining local copy through the UI, reload, and confirm the library is empty. Only then remove `command-synergy.imported-decks` from each run-specific browser origin and verify the key is absent.

## Proof

Capture the sign-in and migration result, second-context restoration after reload, conflict choice and winning result, sign-out result, and cleanup. Record the run ID, HTTPS URL, each observed state, and any unmet precondition in `proof.md`. Check localStorage only for key presence and value length; never include email addresses, OTP codes, session cookies, database credentials, or compressed deck data. Browser screenshots remain in the Browser canvas transcript; copy them to the evidence directory only if the canvas offers a file export.
