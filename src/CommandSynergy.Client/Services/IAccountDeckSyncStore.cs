namespace CommandSynergy.Client.Services;

/// <summary>
/// Persists account synchronization state in browser storage.
/// </summary>
public interface IAccountDeckSyncStore
{
    /// <summary>
    /// Loads the saved synchronization snapshot.
    /// </summary>
    Task<AccountDeckSyncDocument> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the synchronization snapshot.
    /// </summary>
    Task SaveAsync(AccountDeckSyncDocument document, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the saved synchronization snapshot.
    /// </summary>
    Task ClearAsync(CancellationToken cancellationToken = default);
}
