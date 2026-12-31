using CommandSynergy.Application.Contracts;
using CommandSynergy.Application.Decks.Portability;

namespace CommandSynergy.Client.Services;

public sealed class ImportedDeckLibraryState : IImportedDeckLibraryState
{
    private readonly IImportedDeckLibraryStore store;
    private readonly TimeProvider timeProvider;
    private readonly IAccountDeckSyncState? accountDeckSyncState;

    public ImportedDeckLibraryState(
        IImportedDeckLibraryStore store,
        TimeProvider timeProvider,
        IAccountDeckSyncState? accountDeckSyncState = null)
    {
        this.store = store;
        this.timeProvider = timeProvider;
        this.accountDeckSyncState = accountDeckSyncState;
        Library = ImportedDeckLibraryDocument.Empty;
    }

    public ImportedDeckLibraryDocument Library { get; private set; }

    public bool IsHydrating { get; private set; }

    public bool IsHydrated { get; private set; }

    public string? RecoveryMessage { get; private set; }

    public IReadOnlyList<AccountDeckMigrationConflict> MigrationConflicts =>
        accountDeckSyncState?.Snapshot.MigrationConflicts
        ?? Array.Empty<AccountDeckMigrationConflict>();

    public IReadOnlyList<AccountDeckMigrationRecord> MigrationRecords =>
        accountDeckSyncState?.Snapshot.MigrationRecords
        ?? Array.Empty<AccountDeckMigrationRecord>();

    public AccountDeckSyncDocument AccountSyncSnapshot =>
        accountDeckSyncState?.Snapshot ?? AccountDeckSyncDocument.Empty;

    public async Task HydrateAsync(CancellationToken cancellationToken = default)
    {
        IsHydrating = true;
        try
        {
            var result = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
            Library = result.Document;
            RecoveryMessage = result.RecoveryMessage;
            if (accountDeckSyncState is not null)
            {
                await accountDeckSyncState.HydrateAsync(cancellationToken).ConfigureAwait(false);
            }

            IsHydrated = true;
        }
        finally
        {
            IsHydrating = false;
        }
    }

    /// <inheritdoc />
    public async Task ConnectAccountAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        if (!IsHydrated)
        {
            await HydrateAsync(cancellationToken).ConfigureAwait(false);
        }

        var syncState = accountDeckSyncState
            ?? throw new InvalidOperationException("Account synchronization is not available for this deck library.");
        await syncState.SetAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        await RetryMigrationAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DisconnectAccountAsync(CancellationToken cancellationToken = default)
    {
        if (!IsHydrated)
        {
            await HydrateAsync(cancellationToken).ConfigureAwait(false);
        }

        if (accountDeckSyncState is not null)
        {
            await accountDeckSyncState.DisconnectAccountAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task RetryMigrationAsync(CancellationToken cancellationToken = default)
    {
        if (!IsHydrated)
        {
            await HydrateAsync(cancellationToken).ConfigureAwait(false);
        }

        var syncState = accountDeckSyncState
            ?? throw new InvalidOperationException("Account synchronization is not available for this deck library.");
        var previouslySynchronizedLibrary = syncState.Snapshot.LatestSynchronizedLibrary;
        var hadPendingMutations = syncState.Snapshot.PendingBatches.Count > 0;
        await syncState.RefreshLatestAsync(cancellationToken).ConfigureAwait(false);
        var latestSynchronizedLibrary = syncState.Snapshot.LatestSynchronizedLibrary;
        if (latestSynchronizedLibrary is null)
        {
            return;
        }

        if (syncState.Snapshot.LastError is null
            && !hadPendingMutations
            && syncState.Snapshot.PendingBatches.Count == 0
            && (Library.Decks.Count == 0
                || previouslySynchronizedLibrary is not null
                    && HasSameDeckIdentitiesAndSelection(Library, previouslySynchronizedLibrary)))
        {
            await RestoreAccountLibraryAsync(latestSynchronizedLibrary, cancellationToken).ConfigureAwait(false);
        }

        await syncState.QueueMigrationAsync(Library, cancellationToken).ConfigureAwait(false);
        await MergeIdenticalMigrationDuplicatesAsync(
            latestSynchronizedLibrary,
            cancellationToken).ConfigureAwait(false);
        await syncState.SyncPendingAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task SaveImportedDeckAsync(ImportedDeckRecord record, bool setActive, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        var existingDecks = Library.Decks
            .Where(deck => !string.Equals(deck.ImportedDeckId, record.ImportedDeckId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        existingDecks.Add(record);

        var nextLibrary = Library with
        {
            Decks = existingDecks.OrderByDescending(static deck => deck.ImportedAtUtc).ToArray(),
            ActiveDeckId = setActive ? record.ImportedDeckId : Library.ActiveDeckId,
        };

        await PersistAsync(nextLibrary, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetActiveDeckAsync(string? importedDeckId, CancellationToken cancellationToken = default)
    {
        ImportedDeckRecord[] nextDecks = Library.Decks
            .Select(deck => string.Equals(deck.ImportedDeckId, importedDeckId, StringComparison.OrdinalIgnoreCase)
                ? deck with { LastOpenedUtc = timeProvider.GetUtcNow() }
                : deck)
            .ToArray();

        await PersistAsync(Library with
        {
            ActiveDeckId = importedDeckId,
            Decks = nextDecks,
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateDeckAsync(ImportedDeckRecord record, CancellationToken cancellationToken = default)
    {
        await SaveImportedDeckAsync(record, string.Equals(record.ImportedDeckId, Library.ActiveDeckId, StringComparison.OrdinalIgnoreCase), cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveImportedDeckAsync(string importedDeckId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(importedDeckId))
        {
            return;
        }

        var nextDecks = Library.Decks
            .Where(deck => !string.Equals(deck.ImportedDeckId, importedDeckId, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (nextDecks.Length == Library.Decks.Count)
        {
            return;
        }

        var nextActiveDeckId = string.Equals(Library.ActiveDeckId, importedDeckId, StringComparison.OrdinalIgnoreCase)
            ? nextDecks.FirstOrDefault()?.ImportedDeckId
            : Library.ActiveDeckId;

        await PersistAsync(Library with
        {
            ActiveDeckId = nextActiveDeckId,
            Decks = nextDecks,
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await store.ClearAsync(cancellationToken).ConfigureAwait(false);
        var previousLibrary = Library;
        Library = ImportedDeckLibraryDocument.Empty;
        RecoveryMessage = null;
        IsHydrated = true;
        if (accountDeckSyncState is not null)
        {
            await accountDeckSyncState.QueueLocalChangesAsync(previousLibrary, Library, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ResolveSyncConflictAsync(
        AccountDeckSyncConflictResolution resolution,
        CancellationToken cancellationToken = default)
    {
        if (resolution is not AccountDeckSyncConflictResolution.UseAccountLibrary
            and not AccountDeckSyncConflictResolution.KeepBrowserLibrary)
        {
            throw new ArgumentOutOfRangeException(nameof(resolution));
        }

        var syncState = accountDeckSyncState
            ?? throw new InvalidOperationException("Account synchronization is not available for this deck library.");
        var syncSnapshot = syncState.Snapshot;
        var accountLibrary = syncSnapshot.LatestSynchronizedLibrary;
        if (syncSnapshot.Conflict is null || accountLibrary is null)
        {
            throw new InvalidOperationException("An account deck conflict must be loaded before it can be resolved.");
        }

        if (resolution == AccountDeckSyncConflictResolution.UseAccountLibrary)
        {
            var accountDocument = CreateImportedDeckLibraryDocument(accountLibrary);
            await store.SaveAsync(accountDocument, cancellationToken).ConfigureAwait(false);
            Library = accountDocument;
            RecoveryMessage = null;
            IsHydrated = true;
        }

        await syncState.ResolveConflictAsync(resolution, Library, cancellationToken).ConfigureAwait(false);
        if (resolution == AccountDeckSyncConflictResolution.KeepBrowserLibrary)
        {
            await syncState.SyncPendingAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task ResolveMigrationConflictAsync(
        string browserImportedDeckId,
        AccountDeckMigrationResolution resolution,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(browserImportedDeckId);

        if (resolution is not AccountDeckMigrationResolution.UpdateExisting
            and not AccountDeckMigrationResolution.KeepSeparateCopy
            and not AccountDeckMigrationResolution.Retry)
        {
            throw new ArgumentOutOfRangeException(nameof(resolution));
        }

        if (!IsHydrated)
        {
            await HydrateAsync(cancellationToken).ConfigureAwait(false);
        }

        var syncState = accountDeckSyncState
            ?? throw new InvalidOperationException("Account synchronization is not available for this deck library.");
        var syncSnapshot = syncState.Snapshot;
        if (syncSnapshot.Conflict is not null)
        {
            throw new InvalidOperationException("Resolve the pending account mutation conflict before resolving migration conflicts.");
        }

        var migrationConflict = syncSnapshot.MigrationConflicts.FirstOrDefault(conflict =>
            string.Equals(
                conflict.BrowserImportedDeckId,
                browserImportedDeckId,
                StringComparison.OrdinalIgnoreCase));
        if (resolution == AccountDeckMigrationResolution.Retry)
        {
            if (migrationConflict is null)
            {
                throw new InvalidOperationException("Load the migration conflict before retrying it.");
            }

            await RetryMigrationAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var accountLibrary = syncSnapshot.LatestSynchronizedLibrary;
        var browserDeck = Library.Decks.FirstOrDefault(deck =>
            string.Equals(deck.ImportedDeckId, browserImportedDeckId, StringComparison.OrdinalIgnoreCase));
        var accountDeck = migrationConflict is null || accountLibrary is null
            ? null
            : accountLibrary.Decks
                .FirstOrDefault(deck => string.Equals(
                    deck.Deck.ImportedDeckId,
                    migrationConflict.AccountImportedDeckId,
                    StringComparison.OrdinalIgnoreCase))
                ?.Deck;
        if (migrationConflict is null || browserDeck is null || accountDeck is null)
        {
            throw new InvalidOperationException("Load the browser and account decks before resolving the migration conflict.");
        }

        var existingDeck = ImportedDeckRecord.FromContract(accountDeck);
        var resolvedDeck = resolution switch
        {
            AccountDeckMigrationResolution.UpdateExisting =>
                ImportedDeckDuplicateResolver.UpdateExisting(browserDeck, existingDeck),
            AccountDeckMigrationResolution.KeepSeparateCopy =>
                ImportedDeckDuplicateResolver.KeepSeparateCopy(
                    browserDeck,
                    Library.Decks.Select(static deck => deck.Name)
                        .Concat(accountLibrary!.Decks.Select(static deck => deck.Deck.Name))),
            _ => throw new ArgumentOutOfRangeException(nameof(resolution)),
        };
        var nextDecks = Library.Decks
            .Where(deck =>
                !string.Equals(
                    deck.ImportedDeckId,
                    browserDeck.ImportedDeckId,
                    StringComparison.OrdinalIgnoreCase)
                && (resolution != AccountDeckMigrationResolution.UpdateExisting
                    || !string.Equals(
                        deck.ImportedDeckId,
                        existingDeck.ImportedDeckId,
                        StringComparison.OrdinalIgnoreCase)))
            .Append(resolvedDeck)
            .OrderByDescending(static deck => deck.ImportedAtUtc)
            .ToArray();
        var nextActiveDeckId = resolution == AccountDeckMigrationResolution.UpdateExisting
            && string.Equals(
                Library.ActiveDeckId,
                browserDeck.ImportedDeckId,
                StringComparison.OrdinalIgnoreCase)
                ? existingDeck.ImportedDeckId
                : Library.ActiveDeckId;

        await PersistAsync(Library with
        {
            Decks = nextDecks,
            ActiveDeckId = nextActiveDeckId,
        }, cancellationToken, browserImportedDeckId).ConfigureAwait(false);
        await syncState.QueueMigrationAsync(Library, cancellationToken).ConfigureAwait(false);
        await syncState.SyncPendingAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task MergeIdenticalMigrationDuplicatesAsync(
        AccountDeckLibraryContract accountLibrary,
        CancellationToken cancellationToken)
    {
        var accountDecks = accountLibrary.Decks
            .Select(static deck => ImportedDeckRecord.FromContract(deck.Deck))
            .ToArray();
        var accountDeckIds = accountDecks
            .Select(static deck => deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nextDecks = Library.Decks.ToList();
        var nextActiveDeckId = Library.ActiveDeckId;
        var changed = false;

        foreach (var browserDeck in Library.Decks)
        {
            if (accountDeckIds.Contains(browserDeck.ImportedDeckId))
            {
                continue;
            }

            var matchingDeck = accountDecks
                .Where(accountDeck => string.Equals(
                    accountDeck.Name,
                    browserDeck.Name,
                    StringComparison.OrdinalIgnoreCase))
                .Where(accountDeck => ImportedDeckDuplicateResolver.HasSameNormalizedContent(
                    accountDeck.NormalizedDeck,
                    browserDeck.NormalizedDeck))
                .OrderByDescending(accountDeck => string.Equals(
                    accountDeck.ImportedDeckId,
                    accountLibrary.ActiveImportedDeckId,
                    StringComparison.OrdinalIgnoreCase))
                .ThenBy(static accountDeck => accountDeck.ImportedDeckId, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (matchingDeck is null)
            {
                continue;
            }

            nextDecks.RemoveAll(deck => string.Equals(
                deck.ImportedDeckId,
                browserDeck.ImportedDeckId,
                StringComparison.OrdinalIgnoreCase));
            if (!nextDecks.Any(deck => string.Equals(
                    deck.ImportedDeckId,
                    matchingDeck.ImportedDeckId,
                    StringComparison.OrdinalIgnoreCase)))
            {
                nextDecks.Add(ImportedDeckDuplicateResolver.UpdateExisting(browserDeck, matchingDeck));
            }

            if (string.Equals(
                    nextActiveDeckId,
                    browserDeck.ImportedDeckId,
                    StringComparison.OrdinalIgnoreCase))
            {
                nextActiveDeckId = matchingDeck.ImportedDeckId;
            }

            changed = true;
        }

        if (!changed)
        {
            return;
        }

        var nextLibrary = Library with
        {
            Decks = nextDecks.OrderByDescending(static deck => deck.ImportedAtUtc).ToArray(),
            ActiveDeckId = nextActiveDeckId,
        };
        await store.SaveAsync(nextLibrary, cancellationToken).ConfigureAwait(false);
        Library = nextLibrary with { LastSavedUtc = timeProvider.GetUtcNow() };
        RecoveryMessage = null;
        IsHydrated = true;
    }

    private async Task RestoreAccountLibraryAsync(
        AccountDeckLibraryContract accountLibrary,
        CancellationToken cancellationToken)
    {
        var accountDocument = CreateImportedDeckLibraryDocument(accountLibrary);
        await store.SaveAsync(accountDocument, cancellationToken).ConfigureAwait(false);
        Library = accountDocument;
        RecoveryMessage = null;
        IsHydrated = true;
    }

    private ImportedDeckLibraryDocument CreateImportedDeckLibraryDocument(
        AccountDeckLibraryContract accountLibrary) =>
        new(
            DeckPortabilityContract.CurrentSchemaVersion,
            accountLibrary.ActiveImportedDeckId,
            accountLibrary.Decks
                .Select(static deck => ImportedDeckRecord.FromContract(deck.Deck))
                .OrderByDescending(static deck => deck.ImportedAtUtc)
                .ToArray(),
            timeProvider.GetUtcNow());

    private static bool HasSameDeckIdentitiesAndSelection(
        ImportedDeckLibraryDocument browserLibrary,
        AccountDeckLibraryContract accountLibrary)
    {
        if (!string.Equals(
                browserLibrary.ActiveDeckId,
                accountLibrary.ActiveImportedDeckId,
                StringComparison.OrdinalIgnoreCase)
            || browserLibrary.Decks.Count != accountLibrary.Decks.Count)
        {
            return false;
        }

        var accountDeckIds = accountLibrary.Decks
            .Select(static deck => deck.Deck.ImportedDeckId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return browserLibrary.Decks.All(deck => accountDeckIds.Contains(deck.ImportedDeckId));
    }

    private async Task PersistAsync(
        ImportedDeckLibraryDocument nextLibrary,
        CancellationToken cancellationToken,
        string? migrationBrowserImportedDeckId = null)
    {
        var previousLibrary = Library;
        await store.SaveAsync(nextLibrary, cancellationToken).ConfigureAwait(false);
        Library = nextLibrary with { LastSavedUtc = timeProvider.GetUtcNow() };
        RecoveryMessage = null;
        IsHydrated = true;
        if (accountDeckSyncState is not null)
        {
            await accountDeckSyncState.QueueLocalChangesAsync(
                previousLibrary,
                Library,
                cancellationToken,
                migrationBrowserImportedDeckId).ConfigureAwait(false);
        }
    }
}
