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

    private async Task PersistAsync(ImportedDeckLibraryDocument nextLibrary, CancellationToken cancellationToken)
    {
        var previousLibrary = Library;
        await store.SaveAsync(nextLibrary, cancellationToken).ConfigureAwait(false);
        Library = nextLibrary with { LastSavedUtc = timeProvider.GetUtcNow() };
        RecoveryMessage = null;
        IsHydrated = true;
        if (accountDeckSyncState is not null)
        {
            await accountDeckSyncState.QueueLocalChangesAsync(previousLibrary, Library, cancellationToken).ConfigureAwait(false);
        }
    }
}
