using System.Text.Json;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Stores the account cache and pending synchronization batches in local storage.
/// </summary>
public sealed class AccountDeckSyncStore(
    ILocalStorageStringStore localStorageStringStore) : IAccountDeckSyncStore
{
    /// <summary>
    /// Gets the browser key used for account synchronization state.
    /// </summary>
    public const string StorageKey = "command-synergy:account-deck-sync";

    /// <summary>
    /// Gets the maximum serialized synchronization payload size.
    /// </summary>
    public const int MaxPersistedPayloadLength = 1024 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async Task<AccountDeckSyncDocument> LoadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var payload = await localStorageStringStore.GetItemAsync(StorageKey, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(payload))
        {
            return AccountDeckSyncDocument.Empty;
        }

        if (payload.Length > MaxPersistedPayloadLength)
        {
            throw new InvalidDataException("The saved account deck sync state exceeds the browser payload limit.");
        }

        return JsonSerializer.Deserialize<AccountDeckSyncDocument>(payload, SerializerOptions)
            ?? throw new InvalidDataException("The saved account deck sync state was empty.");
    }

    /// <inheritdoc />
    public async Task SaveAsync(AccountDeckSyncDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();

        var payload = JsonSerializer.Serialize(document, SerializerOptions);
        if (payload.Length > MaxPersistedPayloadLength)
        {
            throw new InvalidOperationException("The account deck sync state exceeds the browser payload limit.");
        }

        await localStorageStringStore.SetItemAsync(StorageKey, payload, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await localStorageStringStore.RemoveItemAsync(StorageKey, cancellationToken).ConfigureAwait(false);
    }
}
