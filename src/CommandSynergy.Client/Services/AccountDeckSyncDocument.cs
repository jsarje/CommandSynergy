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
/// Defines the choices for resolving a browser/account migration name conflict.
/// </summary>
public enum AccountDeckMigrationResolution
{
    UpdateExisting,
    KeepSeparateCopy,
    Retry,
}

/// <summary>
/// Identifies a browser deck that conflicts by name with an account deck.
/// </summary>
public sealed record AccountDeckMigrationConflict(
    string BrowserImportedDeckId,
    string AccountImportedDeckId,
    string DeckName);

/// <summary>
/// Describes the synchronization state of one browser deck migration record.
/// </summary>
public enum AccountDeckMigrationRecordStatus
{
    Pending,
    Acknowledged,
    Retry,
    Conflict,
    NeedsResolution,
    Skipped,
}

/// <summary>
/// Stores the migration acknowledgment state for one browser deck.
/// </summary>
public sealed record AccountDeckMigrationRecord(
    string BrowserImportedDeckId,
    string AccountImportedDeckId,
    AccountDeckMigrationRecordStatus Status,
    string? LastError);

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
    /// Gets browser/account name conflicts that need an explicit migration choice.
    /// </summary>
    public IReadOnlyList<AccountDeckMigrationConflict> MigrationConflicts { get; init; } =
        Array.Empty<AccountDeckMigrationConflict>();

    /// <summary>
    /// Gets per-record migration acknowledgment and retry state.
    /// </summary>
    public IReadOnlyList<AccountDeckMigrationRecord> MigrationRecords { get; init; } =
        Array.Empty<AccountDeckMigrationRecord>();

    /// <summary>
    /// Gets the status derived from the account cache and pending synchronization state.
    /// </summary>
    [JsonIgnore]
    public AccountDeckSyncStatus Status => AccountId is null
        ? AccountDeckSyncStatus.SignedOut
        : Conflict is not null
            || MigrationConflicts.Count > 0
            || MigrationRecords.Any(static record =>
                record.Status is AccountDeckMigrationRecordStatus.Conflict
                    or AccountDeckMigrationRecordStatus.NeedsResolution)
            ? AccountDeckSyncStatus.Conflict
            : LastError is not null
                ? AccountDeckSyncStatus.Offline
                : LatestSynchronizedLibrary is null
                    || PendingBatches.Count > 0
                    || MigrationRecords.Any(static record =>
                        record.Status is AccountDeckMigrationRecordStatus.Pending
                            or AccountDeckMigrationRecordStatus.Retry)
                    ? AccountDeckSyncStatus.Pending
                    : AccountDeckSyncStatus.Synchronized;
}
