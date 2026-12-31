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

        if (state.Recovery is { } recovery)
        {
            if (recovery.AccountId != accountId)
            {
                throw new AccountDeckAccountMismatchException(recovery.AccountId, accountId);
            }

            return state with
            {
                AccountId = accountId,
                LatestSynchronizedLibrary = null,
                PendingBatches = recovery.PendingBatches,
                LastError = null,
                Conflict = null,
                MigrationConflicts = recovery.MigrationConflicts,
                MigrationRecords = recovery.MigrationRecords,
                Recovery = null,
            };
        }

        if (state.AccountId is { } currentAccountId && currentAccountId != accountId)
        {
            throw new AccountDeckAccountMismatchException(currentAccountId, accountId);
        }

        return state with
        {
            AccountId = accountId,
            LastError = null,
        };
    }

    public static AccountDeckSyncDocument DisconnectAccount(AccountDeckSyncDocument state)
    {
        if (state.AccountId is not { } accountId)
        {
            return state;
        }

        var recovery = new AccountDeckSyncRecovery(
            accountId,
            state.PendingBatches.ToArray(),
            state.MigrationConflicts.ToArray(),
            state.MigrationRecords.ToArray());

        return state with
        {
            AccountId = null,
            LatestSynchronizedLibrary = null,
            PendingBatches = Array.Empty<AccountDeckMutationBatchRequestContract>(),
            LastError = null,
            Conflict = null,
            MigrationConflicts = Array.Empty<AccountDeckMigrationConflict>(),
            MigrationRecords = Array.Empty<AccountDeckMigrationRecord>(),
            Recovery = recovery,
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

    public static AccountDeckSyncDocument RequestFailed(
        AccountDeckSyncDocument state,
        AccountDeckMutationBatchRequestContract batch,
        string error)
    {
        var savedDeckIds = batch.Mutations
            .OfType<SaveAccountDeckMutationContract>()
            .Select(static save => save.Request.Deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var migrationRecords = state.MigrationRecords
            .Select(record => savedDeckIds.Contains(record.AccountImportedDeckId)
                && (record.Status is AccountDeckMigrationRecordStatus.Pending
                    or AccountDeckMigrationRecordStatus.Retry)
                    ? record with
                    {
                        Status = AccountDeckMigrationRecordStatus.Retry,
                        LastError = error,
                    }
                    : record)
            .ToArray();
        return state with { LastError = error, MigrationRecords = migrationRecords };
    }

    public static AccountDeckSyncDocument RequestFailed(AccountDeckSyncDocument state, string error) =>
        state with { LastError = error };

    public static AccountDeckSyncDocument MigrationMutationQueued(
        AccountDeckSyncDocument state,
        AccountDeckMutationBatchRequestContract batch,
        string browserImportedDeckId)
    {
        var save = batch.Mutations
            .OfType<SaveAccountDeckMutationContract>()
            .SingleOrDefault()
            ?? throw new InvalidOperationException("A migration resolution must queue exactly one deck save.");
        var migrationRecordFound = false;
        var migrationRecords = state.MigrationRecords
            .Select(record =>
            {
                if (!string.Equals(
                        record.BrowserImportedDeckId,
                        browserImportedDeckId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return record;
                }

                migrationRecordFound = true;
                return record with
                {
                    AccountImportedDeckId = save.Request.Deck.ImportedDeckId,
                    Status = AccountDeckMigrationRecordStatus.Pending,
                    LastError = null,
                };
            })
            .ToArray();
        if (!migrationRecordFound)
        {
            throw new InvalidOperationException("The browser migration record is not available for resolution.");
        }

        return state with { MigrationRecords = migrationRecords };
    }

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

        var conflictedBatch = state.PendingBatches.FirstOrDefault(batch =>
            batch.MutationId == state.Conflict.MutationId);
        var conflictedDeckIds = conflictedBatch?.Mutations
            .OfType<SaveAccountDeckMutationContract>()
            .Select(static save => save.Request.Deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase)
            ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var migrationRecords = state.MigrationRecords
            .Select(record =>
            {
                if (!conflictedDeckIds.Contains(record.AccountImportedDeckId)
                    || record.Status != AccountDeckMigrationRecordStatus.Conflict)
                {
                    return record;
                }

                var status = resolution == AccountDeckSyncConflictResolution.KeepBrowserLibrary
                    ? AccountDeckMigrationRecordStatus.Pending
                    : accountLibrary.Decks.Any(deck => string.Equals(
                        deck.Deck.ImportedDeckId,
                        record.AccountImportedDeckId,
                        StringComparison.OrdinalIgnoreCase))
                        ? AccountDeckMigrationRecordStatus.Acknowledged
                        : AccountDeckMigrationRecordStatus.Skipped;
                return record with { Status = status, LastError = null };
            })
            .ToArray();
        var resolvedState = state with
        {
            PendingBatches = Array.Empty<AccountDeckMutationBatchRequestContract>(),
            Conflict = null,
            LastError = null,
            MigrationRecords = migrationRecords,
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

        var accountLibrary = state.LatestSynchronizedLibrary;
        var accountDecks = accountLibrary.Decks;
        var accountDeckIds = accountDecks
            .Select(static deck => deck.Deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var queuedSaveIds = state.PendingBatches
            .SelectMany(static batch => batch.Mutations)
            .OfType<SaveAccountDeckMutationContract>()
            .Select(static save => save.Request.Deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var conflicts = new List<AccountDeckMigrationConflict>();
        var nextState = state with { MigrationConflicts = Array.Empty<AccountDeckMigrationConflict>() };

        foreach (var deck in browserLibrary.Decks.OrderBy(
                     static deck => deck.ImportedDeckId,
                     StringComparer.OrdinalIgnoreCase))
        {
            if (accountDeckIds.Contains(deck.ImportedDeckId))
            {
                var existingMigrationRecord = FindMigrationRecord(nextState, deck.ImportedDeckId);
                if (queuedSaveIds.Contains(deck.ImportedDeckId))
                {
                    if (existingMigrationRecord is null
                        && !nextState.MigrationRecords.Any(record => string.Equals(
                            record.AccountImportedDeckId,
                            deck.ImportedDeckId,
                            StringComparison.OrdinalIgnoreCase)))
                    {
                        nextState = UpsertMigrationRecord(
                            nextState,
                            deck.ImportedDeckId,
                            deck.ImportedDeckId,
                            AccountDeckMigrationRecordStatus.Pending,
                            null);
                    }
                }
                else
                {
                    var existingDeck = ImportedDeckRecord.FromContract(accountDecks
                        .First(accountDeck => string.Equals(
                            accountDeck.Deck.ImportedDeckId,
                            deck.ImportedDeckId,
                            StringComparison.OrdinalIgnoreCase))
                        .Deck);
                    if (HasSameDeckContent(deck, existingDeck))
                    {
                        nextState = UpsertMigrationRecord(
                            nextState,
                            deck.ImportedDeckId,
                            deck.ImportedDeckId,
                            AccountDeckMigrationRecordStatus.Acknowledged,
                            null);
                    }
                    else
                    {
                        nextState = UpsertMigrationRecord(
                            nextState,
                            deck.ImportedDeckId,
                            deck.ImportedDeckId,
                            AccountDeckMigrationRecordStatus.Pending,
                            null);
                        nextState = QueueMigrationSave(nextState, deck, expectedRevisionNumber: 0);
                        queuedSaveIds.Add(deck.ImportedDeckId);
                    }
                }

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
                if (ImportedDeckDuplicateResolver.HasSameNormalizedContent(
                        deck.NormalizedDeck,
                        existingDeck.NormalizedDeck))
                {
                    nextState = UpsertMigrationRecord(
                        nextState,
                        deck.ImportedDeckId,
                        existingDeck.ImportedDeckId,
                        AccountDeckMigrationRecordStatus.Acknowledged,
                        null);
                }
                else
                {
                    conflicts.Add(new AccountDeckMigrationConflict(
                        deck.ImportedDeckId,
                        existingDeck.ImportedDeckId,
                        deck.Name));
                    nextState = UpsertMigrationRecord(
                        nextState,
                        deck.ImportedDeckId,
                        existingDeck.ImportedDeckId,
                        AccountDeckMigrationRecordStatus.NeedsResolution,
                        null);
                }

                continue;
            }

            var migrationRecord = FindMigrationRecord(nextState, deck.ImportedDeckId);
            var migrationStatus = queuedSaveIds.Contains(deck.ImportedDeckId)
                ? GetPendingMigrationStatus(nextState, deck.ImportedDeckId)
                : AccountDeckMigrationRecordStatus.Pending;
            nextState = UpsertMigrationRecord(
                nextState,
                migrationRecord?.BrowserImportedDeckId ?? deck.ImportedDeckId,
                deck.ImportedDeckId,
                migrationStatus,
                migrationStatus is AccountDeckMigrationRecordStatus.Retry
                    or AccountDeckMigrationRecordStatus.Conflict
                    ? migrationRecord?.LastError
                    : null);
            if (queuedSaveIds.Contains(deck.ImportedDeckId))
            {
                continue;
            }

            nextState = QueueMigrationSave(
                nextState,
                deck,
                GetProjectedDeckRevision(nextState, deck.ImportedDeckId));
            queuedSaveIds.Add(deck.ImportedDeckId);
        }

        nextState = nextState with { MigrationConflicts = conflicts };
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
            var accountActiveDeckId = nextState.MigrationRecords
                .FirstOrDefault(record => string.Equals(
                    record.BrowserImportedDeckId,
                    activeDeckId,
                    StringComparison.OrdinalIgnoreCase))
                ?.AccountImportedDeckId ?? activeDeckId;
            nextState = Queue(nextState, new AccountDeckMutationBatchRequestContract
            {
                MutationId = Guid.NewGuid(),
                Mutations =
                [
                    new SetActiveAccountDeckMutationContract
                    {
                        Request = new SetActiveAccountDeckRequestContract
                        {
                            ActiveImportedDeckId = accountActiveDeckId,
                            ExpectedLibraryRevisionNumber = GetProjectedLibraryRevision(nextState),
                        },
                    },
                ],
            });
        }

        return nextState;
    }

    private static bool HasSameDeckContent(ImportedDeckRecord browserDeck, ImportedDeckRecord accountDeck) =>
        string.Equals(browserDeck.Name, accountDeck.Name, StringComparison.Ordinal)
        && ImportedDeckDuplicateResolver.HasSameNormalizedContent(
            browserDeck.NormalizedDeck,
            accountDeck.NormalizedDeck);

    private static AccountDeckSyncDocument QueueMigrationSave(
        AccountDeckSyncDocument state,
        ImportedDeckRecord deck,
        long expectedRevisionNumber) =>
        Queue(state, new AccountDeckMutationBatchRequestContract
        {
            MutationId = Guid.NewGuid(),
            Mutations =
            [
                new SaveAccountDeckMutationContract
                {
                    Request = new SaveAccountDeckRequestContract
                    {
                        ExpectedRevisionNumber = expectedRevisionNumber,
                        Deck = deck.ToContract(),
                    },
                },
            ],
        });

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

        var migrationRecords = UpdateMigrationRecords(state.MigrationRecords, batch, response);
        if (response.Results.Any(result =>
                result.Status != AccountDeckMutationStatuses.Applied
                && result.Status != AccountDeckMutationStatuses.Unchanged))
        {
            return state with
            {
                LatestSynchronizedLibrary = response.Library,
                Conflict = new AccountDeckSyncConflict(batch.MutationId, response.Results),
                LastError = null,
                MigrationRecords = migrationRecords,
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
            MigrationRecords = migrationRecords,
        };
    }

    private static AccountDeckSyncDocument UpsertMigrationRecord(
        AccountDeckSyncDocument state,
        string browserImportedDeckId,
        string accountImportedDeckId,
        AccountDeckMigrationRecordStatus status,
        string? lastError)
    {
        var records = state.MigrationRecords.ToList();
        var recordIndex = records.FindIndex(record => string.Equals(
            record.BrowserImportedDeckId,
            browserImportedDeckId,
            StringComparison.OrdinalIgnoreCase));
        if (recordIndex < 0)
        {
            records.Add(new AccountDeckMigrationRecord(
                browserImportedDeckId,
                accountImportedDeckId,
                status,
                lastError));
        }
        else
        {
            records[recordIndex] = records[recordIndex] with
            {
                AccountImportedDeckId = accountImportedDeckId,
                Status = status,
                LastError = lastError,
            };
        }

        return state with { MigrationRecords = records.ToArray() };
    }

    private static AccountDeckSyncDocument SetMigrationRecordStatus(
        AccountDeckSyncDocument state,
        string browserImportedDeckId,
        AccountDeckMigrationRecordStatus status,
        string? lastError) =>
        state with
        {
            MigrationRecords = state.MigrationRecords
                .Select(record => string.Equals(
                        record.BrowserImportedDeckId,
                        browserImportedDeckId,
                        StringComparison.OrdinalIgnoreCase)
                    ? record with { Status = status, LastError = lastError }
                    : record)
                .ToArray(),
        };

    private static AccountDeckMigrationRecordStatus GetPendingMigrationStatus(
        AccountDeckSyncDocument state,
        string browserImportedDeckId)
    {
        var records = state.MigrationRecords.Where(record => string.Equals(
            record.BrowserImportedDeckId,
            browserImportedDeckId,
            StringComparison.OrdinalIgnoreCase));
        if (records.Any(static record => record.Status == AccountDeckMigrationRecordStatus.Conflict))
        {
            return AccountDeckMigrationRecordStatus.Conflict;
        }

        return records.Any(static record => record.Status == AccountDeckMigrationRecordStatus.Retry)
            ? AccountDeckMigrationRecordStatus.Retry
            : AccountDeckMigrationRecordStatus.Pending;
    }

    private static string? GetMigrationError(AccountDeckSyncDocument state, string browserImportedDeckId) =>
        state.MigrationRecords.FirstOrDefault(record => string.Equals(
            record.BrowserImportedDeckId,
            browserImportedDeckId,
            StringComparison.OrdinalIgnoreCase))?.LastError;

    private static AccountDeckMigrationRecord? FindMigrationRecord(
        AccountDeckSyncDocument state,
        string importedDeckId) =>
        state.MigrationRecords.FirstOrDefault(record => string.Equals(
            record.BrowserImportedDeckId,
            importedDeckId,
            StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<AccountDeckMigrationRecord> UpdateMigrationRecords(
        IReadOnlyList<AccountDeckMigrationRecord> records,
        AccountDeckMutationBatchRequestContract batch,
        AccountDeckMutationBatchResponseContract response)
    {
        var updatedRecords = records;
        foreach (var result in response.Results)
        {
            if (batch.Mutations[result.MutationIndex] is not SaveAccountDeckMutationContract save)
            {
                continue;
            }

            var applied = result.Status is AccountDeckMutationStatuses.Applied or AccountDeckMutationStatuses.Unchanged;
            updatedRecords = updatedRecords
                .Select(record => string.Equals(
                        record.AccountImportedDeckId,
                        save.Request.Deck.ImportedDeckId,
                        StringComparison.OrdinalIgnoreCase)
                    && (record.Status is AccountDeckMigrationRecordStatus.Pending
                        or AccountDeckMigrationRecordStatus.Retry)
                        ? record with
                        {
                            Status = applied
                                ? AccountDeckMigrationRecordStatus.Acknowledged
                                : AccountDeckMigrationRecordStatus.Conflict,
                            LastError = applied ? null : result.Status,
                        }
                    : record)
                .ToArray();
        }

        return updatedRecords;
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
