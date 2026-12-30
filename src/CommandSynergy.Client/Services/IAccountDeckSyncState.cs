using CommandSynergy.Application.Decks.Portability;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Coordinates the browser cache and pending account deck mutations.
/// </summary>
public interface IAccountDeckSyncState
{
    /// <summary>
    /// Gets the current synchronization snapshot.
    /// </summary>
    AccountDeckSyncDocument Snapshot { get; }

    /// <summary>
    /// Loads the saved browser synchronization snapshot.
    /// </summary>
    Task HydrateAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Associates the snapshot with the authenticated account.
    /// </summary>
    Task SetAccountAsync(Guid accountId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears the active account cache and preserves unsent work for that account.
    /// </summary>
    Task DisconnectAccountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Queues browser records that are not already stored in the account library.
    /// </summary>
    Task QueueMigrationAsync(
        ImportedDeckLibraryDocument browserLibrary,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Refreshes the latest synchronized library from the account service.
    /// </summary>
    Task RefreshLatestAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Queues browser-library changes without marking them as synchronized.
    /// </summary>
    Task QueueLocalChangesAsync(
        ImportedDeckLibraryDocument previousLibrary,
        ImportedDeckLibraryDocument nextLibrary,
        CancellationToken cancellationToken = default,
        string? migrationBrowserImportedDeckId = null);

    /// <summary>
    /// Resolves a conflict by accepting the account library or rebasing the browser library.
    /// </summary>
    Task ResolveConflictAsync(
        AccountDeckSyncConflictResolution resolution,
        ImportedDeckLibraryDocument browserLibrary,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends pending mutation batches until none remain or a request fails.
    /// </summary>
    Task SyncPendingAsync(CancellationToken cancellationToken = default);
}
