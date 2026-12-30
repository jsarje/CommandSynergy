using System.Text.Json.Serialization;
using CommandSynergy.Application.Contracts;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Describes the current account deck synchronization state.
/// </summary>
public enum AccountDeckSyncStatus
{
    SignedOut,
    Synchronized,
    Pending,
    Offline,
    Conflict,
}

/// <summary>
/// Defines the explicit choices for resolving divergent browser and account libraries.
/// </summary>
public enum AccountDeckSyncConflictResolution
{
    UseAccountLibrary,
    KeepBrowserLibrary,
}

/// <summary>
/// Records a server conflict for one pending mutation batch.
/// </summary>
public sealed record AccountDeckSyncConflict(
    Guid MutationId,
    IReadOnlyList<AccountDeckMutationResultContract> Results);

/// <summary>
/// Stores the account cache, pending mutations, and last synchronization error.
/// </summary>
public sealed record AccountDeckSyncDocument(
    Guid? AccountId,
    AccountDeckLibraryContract? LatestSynchronizedLibrary,
    IReadOnlyList<AccountDeckMutationBatchRequestContract> PendingBatches,
    string? LastError,
    AccountDeckSyncConflict? Conflict)
{
    /// <summary>
    /// Gets the empty state used before browser synchronization data is loaded.
    /// </summary>
    public static AccountDeckSyncDocument Empty { get; } = new(
        null,
        null,
        Array.Empty<AccountDeckMutationBatchRequestContract>(),
        null,
        null);

    /// <summary>
    /// Gets the status derived from the account cache and pending synchronization state.
    /// </summary>
    [JsonIgnore]
    public AccountDeckSyncStatus Status => AccountId is null
        ? AccountDeckSyncStatus.SignedOut
        : Conflict is not null
            ? AccountDeckSyncStatus.Conflict
            : LastError is not null
                ? AccountDeckSyncStatus.Offline
                : LatestSynchronizedLibrary is null || PendingBatches.Count > 0
                    ? AccountDeckSyncStatus.Pending
                    : AccountDeckSyncStatus.Synchronized;
}
