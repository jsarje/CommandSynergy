using CommandSynergy.Application.Contracts;
using CommandSynergy.Application.Decks.Portability;

namespace CommandSynergy.Client.Services;

internal static class AccountDeckSyncReducer
{
    public static AccountDeckSyncDocument SetAccount(AccountDeckSyncDocument state, Guid accountId)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("An account ID is required.", nameof(accountId));
        }

        if (state.AccountId is { } currentAccountId && currentAccountId != accountId)
        {
            throw new InvalidOperationException("Sign out before switching the account deck sync state to another account.");
        }

        return state with
        {
            AccountId = accountId,
            LastError = null,
        };
    }

    public static AccountDeckSyncDocument Queue(
        AccountDeckSyncDocument state,
        AccountDeckMutationBatchRequestContract batch)
    {
        if (state.AccountId is null)
        {
            throw new InvalidOperationException("An account must be selected before queuing deck mutations.");
        }

        if (state.PendingBatches.Any(pending => pending.MutationId == batch.MutationId))
        {
            throw new InvalidOperationException("The account deck mutation ID is already queued.");
        }

        return state with { PendingBatches = [.. state.PendingBatches, batch] };
    }

    public static AccountDeckSyncDocument LibraryLoaded(
        AccountDeckSyncDocument state,
        AccountDeckLibraryContract library) =>
        state with
        {
            LatestSynchronizedLibrary = library,
            LastError = null,
        };

    public static AccountDeckSyncDocument RequestFailed(AccountDeckSyncDocument state, string error) =>
        state with { LastError = error };

    public static AccountDeckSyncDocument ResolveConflict(
        AccountDeckSyncDocument state,
        AccountDeckSyncConflictResolution resolution,
        ImportedDeckLibraryDocument browserLibrary)
    {
        ArgumentNullException.ThrowIfNull(browserLibrary);

        var accountLibrary = state.LatestSynchronizedLibrary;
        if (state.Conflict is null || accountLibrary is null)
        {
            throw new InvalidOperationException("An account deck conflict must be loaded before it can be resolved.");
        }

        var resolvedState = state with
        {
            PendingBatches = Array.Empty<AccountDeckMutationBatchRequestContract>(),
            Conflict = null,
            LastError = null,
        };

        return resolution switch
        {
            AccountDeckSyncConflictResolution.UseAccountLibrary => resolvedState,
            AccountDeckSyncConflictResolution.KeepBrowserLibrary => RebaseBrowserLibrary(
                resolvedState,
                accountLibrary,
                browserLibrary),
            _ => throw new ArgumentOutOfRangeException(nameof(resolution)),
        };
    }

    public static AccountDeckSyncDocument QueueMigration(
        AccountDeckSyncDocument state,
        ImportedDeckLibraryDocument browserLibrary)
    {
        ArgumentNullException.ThrowIfNull(browserLibrary);

        if (state.AccountId is null || state.LatestSynchronizedLibrary is null)
        {
            throw new InvalidOperationException("Load an account library before migrating browser decks.");
        }

        var accountDecks = state.LatestSynchronizedLibrary.Decks;
        var accountDeckIds = accountDecks
            .Select(static deck => deck.Deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var queuedSaveIds = state.PendingBatches
            .SelectMany(static batch => batch.Mutations)
            .OfType<SaveAccountDeckMutationContract>()
            .Select(static save => save.Request.Deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var mutations = new List<AccountDeckMutationContract>();
        var conflicts = new List<AccountDeckMigrationConflict>();

        foreach (var deck in browserLibrary.Decks.OrderBy(
                     static deck => deck.ImportedDeckId,
                     StringComparer.OrdinalIgnoreCase))
        {
            if (accountDeckIds.Contains(deck.ImportedDeckId))
            {
                continue;
            }

            var matchingName = accountDecks
                .Where(accountDeck => string.Equals(
                    accountDeck.Deck.Name,
                    deck.Name,
                    StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(accountDeck => string.Equals(
                    accountDeck.Deck.ImportedDeckId,
                    state.LatestSynchronizedLibrary.ActiveImportedDeckId,
                    StringComparison.OrdinalIgnoreCase))
                .ThenBy(
                    static accountDeck => accountDeck.Deck.ImportedDeckId,
                    StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (matchingName is not null)
            {
                var existingDeck = ImportedDeckRecord.FromContract(matchingName.Deck);
                if (!ImportedDeckDuplicateResolver.HasSameNormalizedContent(
                        deck.NormalizedDeck,
                        existingDeck.NormalizedDeck))
                {
                    conflicts.Add(new AccountDeckMigrationConflict(
                        deck.ImportedDeckId,
                        existingDeck.ImportedDeckId,
                        deck.Name));
                }

                continue;
            }

            if (queuedSaveIds.Contains(deck.ImportedDeckId))
            {
                continue;
            }

            mutations.Add(new SaveAccountDeckMutationContract
            {
                Request = new SaveAccountDeckRequestContract
                {
                    ExpectedRevisionNumber = GetProjectedDeckRevision(state, deck.ImportedDeckId),
                    Deck = deck.ToContract(),
                },
            });
        }

        var nextState = state with { MigrationConflicts = conflicts };
        var unresolvedBrowserIds = conflicts
            .Select(static conflict => conflict.BrowserImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (GetProjectedActiveDeckId(nextState) is null
            && browserLibrary.ActiveDeckId is { } activeDeckId
            && !unresolvedBrowserIds.Contains(activeDeckId)
            && browserLibrary.Decks.Any(deck => string.Equals(
                deck.ImportedDeckId,
                activeDeckId,
                StringComparison.OrdinalIgnoreCase)))
        {
            mutations.Add(new SetActiveAccountDeckMutationContract
            {
                Request = new SetActiveAccountDeckRequestContract
                {
                    ActiveImportedDeckId = activeDeckId,
                    ExpectedLibraryRevisionNumber = GetProjectedLibraryRevision(nextState),
                },
            });
        }

        return mutations.Count == 0
            ? nextState
            : Queue(nextState, new AccountDeckMutationBatchRequestContract
                {
                    MutationId = Guid.NewGuid(),
                    Mutations = mutations,
                });
    }

    public static AccountDeckSyncDocument MutationResponseReceived(
        AccountDeckSyncDocument state,
        AccountDeckMutationBatchRequestContract batch,
        AccountDeckMutationBatchResponseContract response)
    {
        if (response.Results.Count != batch.Mutations.Count
            || response.Results.Where((result, index) => result.MutationIndex != index).Any())
        {
            throw new InvalidDataException("The account deck mutation response did not match the submitted batch.");
        }

        if (response.Results.Any(result =>
                result.Status != AccountDeckMutationStatuses.Applied
                && result.Status != AccountDeckMutationStatuses.Unchanged))
        {
            return state with
            {
                LatestSynchronizedLibrary = response.Library,
                Conflict = new AccountDeckSyncConflict(batch.MutationId, response.Results),
                LastError = null,
            };
        }

        return state with
        {
            LatestSynchronizedLibrary = response.Library,
            PendingBatches = state.PendingBatches
                .Where(pending => pending.MutationId != batch.MutationId)
                .ToArray(),
            Conflict = null,
            LastError = null,
        };
    }

    public static AccountDeckMutationBatchRequestContract? CreateLocalChangesBatch(
        AccountDeckSyncDocument state,
        ImportedDeckLibraryDocument previousLibrary,
        ImportedDeckLibraryDocument nextLibrary)
    {
        if (state.AccountId is null)
        {
            return null;
        }

        var mutations = new List<AccountDeckMutationContract>();
        foreach (var nextDeck in nextLibrary.Decks.OrderBy(
                     static deck => deck.ImportedDeckId,
                     StringComparer.OrdinalIgnoreCase))
        {
            var previousDeck = previousLibrary.Decks.FirstOrDefault(deck =>
                string.Equals(deck.ImportedDeckId, nextDeck.ImportedDeckId, StringComparison.OrdinalIgnoreCase));
            if (previousDeck is null || previousDeck != nextDeck)
            {
                mutations.Add(new SaveAccountDeckMutationContract
                {
                    Request = new SaveAccountDeckRequestContract
                    {
                        ExpectedRevisionNumber = GetProjectedDeckRevision(state, nextDeck.ImportedDeckId),
                        Deck = nextDeck.ToContract(),
                    },
                });
            }
        }

        foreach (var previousDeck in previousLibrary.Decks.OrderBy(
                     static deck => deck.ImportedDeckId,
                     StringComparer.OrdinalIgnoreCase))
        {
            if (nextLibrary.Decks.Any(deck =>
                    string.Equals(deck.ImportedDeckId, previousDeck.ImportedDeckId, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var expectedRevision = GetProjectedDeckRevision(state, previousDeck.ImportedDeckId);
            if (expectedRevision == 0)
            {
                continue;
            }

            mutations.Add(new RemoveAccountDeckMutationContract
            {
                Request = new RemoveAccountDeckRequestContract
                {
                    ImportedDeckId = previousDeck.ImportedDeckId,
                    ExpectedRevisionNumber = expectedRevision,
                },
            });
        }

        var projectedActiveDeckId = GetProjectedActiveDeckId(state);
        if (!string.Equals(
                projectedActiveDeckId,
                nextLibrary.ActiveDeckId,
                StringComparison.OrdinalIgnoreCase))
        {
            mutations.Add(new SetActiveAccountDeckMutationContract
            {
                Request = new SetActiveAccountDeckRequestContract
                {
                    ActiveImportedDeckId = nextLibrary.ActiveDeckId,
                    ExpectedLibraryRevisionNumber = GetProjectedLibraryRevision(state),
                },
            });
        }

        return mutations.Count == 0
            ? null
            : new AccountDeckMutationBatchRequestContract
            {
                MutationId = Guid.NewGuid(),
                Mutations = mutations,
            };
    }

    private static AccountDeckSyncDocument RebaseBrowserLibrary(
        AccountDeckSyncDocument state,
        AccountDeckLibraryContract accountLibrary,
        ImportedDeckLibraryDocument browserLibrary)
    {
        var synchronizedLibrary = new ImportedDeckLibraryDocument(
            DeckPortabilityContract.CurrentSchemaVersion,
            accountLibrary.ActiveImportedDeckId,
            accountLibrary.Decks
                .Select(static deck => ImportedDeckRecord.FromContract(deck.Deck))
                .ToArray(),
            accountLibrary.UpdatedAtUtc);
        var batch = CreateLocalChangesBatch(state, synchronizedLibrary, browserLibrary);
        return batch is null
            ? state
            : state with { PendingBatches = [batch] };
    }

    private static long GetProjectedDeckRevision(AccountDeckSyncDocument state, string importedDeckId)
    {
        var revision = state.LatestSynchronizedLibrary?.Decks
            .FirstOrDefault(deck => string.Equals(
                deck.Deck.ImportedDeckId,
                importedDeckId,
                StringComparison.OrdinalIgnoreCase))
            ?.RevisionNumber ?? 0;

        foreach (var batch in state.PendingBatches)
        {
            foreach (var mutation in batch.Mutations)
            {
                switch (mutation)
                {
                    case SaveAccountDeckMutationContract save
                        when string.Equals(
                            save.Request.Deck.ImportedDeckId,
                            importedDeckId,
                            StringComparison.OrdinalIgnoreCase)
                        && save.Request.ExpectedRevisionNumber == revision:
                        revision++;
                        break;
                    case RemoveAccountDeckMutationContract remove
                        when string.Equals(
                            remove.Request.ImportedDeckId,
                            importedDeckId,
                            StringComparison.OrdinalIgnoreCase)
                        && remove.Request.ExpectedRevisionNumber == revision:
                        revision = 0;
                        break;
                }
            }
        }

        return revision;
    }

    private static long GetProjectedLibraryRevision(AccountDeckSyncDocument state)
    {
        var revision = state.LatestSynchronizedLibrary?.RevisionNumber ?? 0;
        var activeDeckId = state.LatestSynchronizedLibrary?.ActiveImportedDeckId;

        foreach (var batch in state.PendingBatches)
        {
            foreach (var mutation in batch.Mutations)
            {
                switch (mutation)
                {
                    case SaveAccountDeckMutationContract:
                    case RemoveAccountDeckMutationContract:
                        revision++;
                        break;
                    case SetActiveAccountDeckMutationContract active
                        when !string.Equals(
                            activeDeckId,
                            active.Request.ActiveImportedDeckId,
                            StringComparison.OrdinalIgnoreCase):
                        activeDeckId = active.Request.ActiveImportedDeckId;
                        revision++;
                        break;
                }
            }
        }

        return revision;
    }

    private static string? GetProjectedActiveDeckId(AccountDeckSyncDocument state)
    {
        var activeDeckId = state.LatestSynchronizedLibrary?.ActiveImportedDeckId;

        foreach (var batch in state.PendingBatches)
        {
            foreach (var mutation in batch.Mutations)
            {
                switch (mutation)
                {
                    case RemoveAccountDeckMutationContract remove
                        when string.Equals(
                            activeDeckId,
                            remove.Request.ImportedDeckId,
                            StringComparison.OrdinalIgnoreCase):
                        activeDeckId = null;
                        break;
                    case SetActiveAccountDeckMutationContract active:
                        activeDeckId = active.Request.ActiveImportedDeckId;
                        break;
                }
            }
        }

        return activeDeckId;
    }
}
