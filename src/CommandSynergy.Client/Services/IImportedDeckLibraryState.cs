using CommandSynergy.Application.Decks.Portability;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Manages the interactive imported deck library state.
/// </summary>
public interface IImportedDeckLibraryState
{
    /// <summary>
    /// Gets the current imported deck library document.
    /// </summary>
    ImportedDeckLibraryDocument Library { get; }

    /// <summary>
    /// Gets whether hydration is in progress.
    /// </summary>
    bool IsHydrating { get; }

    /// <summary>
    /// Gets whether the library has been hydrated.
    /// </summary>
    bool IsHydrated { get; }

    /// <summary>
    /// Gets the latest recovery message, if one exists.
    /// </summary>
    string? RecoveryMessage { get; }

    /// <summary>
    /// Gets browser/account name conflicts that need an explicit migration choice.
    /// </summary>
    IReadOnlyList<AccountDeckMigrationConflict> MigrationConflicts { get; }

    /// <summary>
    /// Gets per-record migration acknowledgment and retry state.
    /// </summary>
    IReadOnlyList<AccountDeckMigrationRecord> MigrationRecords { get; }

    /// <summary>
    /// Gets the latest account synchronization snapshot.
    /// </summary>
    AccountDeckSyncDocument AccountSyncSnapshot { get; }

    /// <summary>
    /// Hydrates the library from browser storage.
    /// </summary>
    Task HydrateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Connects the library to an account and migrates browser records on first use.
    /// </summary>
    Task ConnectAccountAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Disconnects the current account without clearing local deck data.
    /// </summary>
    Task DisconnectAccountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Retries pending browser deck migrations and account mutations.
    /// </summary>
    Task RetryMigrationAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves or replaces an imported deck.
    /// </summary>
    Task SaveImportedDeckAsync(ImportedDeckRecord record, bool setActive, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the active imported deck.
    /// </summary>
    Task SetActiveDeckAsync(string? importedDeckId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an existing imported deck.
    /// </summary>
    Task UpdateDeckAsync(ImportedDeckRecord record, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes an imported deck.
    /// </summary>
    Task RemoveImportedDeckAsync(string importedDeckId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears the imported deck library.
    /// </summary>
    Task ClearAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies an explicit choice to a conflict between the browser and account libraries.
    /// </summary>
    Task ResolveSyncConflictAsync(
        AccountDeckSyncConflictResolution resolution,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Resolves or retries one browser/account migration name conflict.
    /// </summary>
    Task ResolveMigrationConflictAsync(
        string browserImportedDeckId,
        AccountDeckMigrationResolution resolution,
        CancellationToken cancellationToken = default);
}
