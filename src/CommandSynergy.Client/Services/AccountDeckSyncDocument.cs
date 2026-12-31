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
/// Keeps the former account association and unsent work until that account reconnects.
/// </summary>
public sealed record AccountDeckSyncRecovery(
    Guid AccountId,
    IReadOnlyList<AccountDeckMutationBatchRequestContract> PendingBatches,
    IReadOnlyList<AccountDeckMigrationConflict> MigrationConflicts,
    IReadOnlyList<AccountDeckMigrationRecord> MigrationRecords);

/// <summary>
/// Indicates that this browser's saved account work belongs to a different account.
/// </summary>
public sealed class AccountDeckAccountMismatchException : InvalidOperationException
{
    public AccountDeckAccountMismatchException(Guid existingAccountId, Guid attemptedAccountId)
        : base("This browser has deck data or pending changes associated with a different account.")
    {
        ExistingAccountId = existingAccountId;
        AttemptedAccountId = attemptedAccountId;
    }

    public Guid ExistingAccountId { get; }

    public Guid AttemptedAccountId { get; }
}

/// <summary>
/// Reports that account work could not be safely moved into local recovery.
/// </summary>
public sealed class AccountDeckRecoveryException : Exception
{
    public AccountDeckRecoveryException(Exception innerException)
        : base("The browser could not save account work for recovery.", innerException)
    {
    }
}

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
    /// Gets recovery data and its former account association while no account is connected.
    /// </summary>
    public AccountDeckSyncRecovery? Recovery { get; init; }

    /// <summary>
    /// Gets the account bound to the recovery copy, if one exists.
    /// </summary>
    [JsonIgnore]
    public Guid? RecoveryAccountId => Recovery?.AccountId;

    /// <summary>
    /// Gets the queued mutations held in the recovery copy.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<AccountDeckMutationBatchRequestContract> RecoveryBatches =>
        Recovery?.PendingBatches ?? Array.Empty<AccountDeckMutationBatchRequestContract>();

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
