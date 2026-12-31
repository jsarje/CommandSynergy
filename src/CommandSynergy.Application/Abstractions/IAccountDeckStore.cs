using CommandSynergy.Application.Contracts;

namespace CommandSynergy.Application.Abstractions;

/// <summary>
/// Persists account-owned deck libraries and revision-guarded mutations.
/// </summary>
public interface IAccountDeckStore
{
    /// <summary>
    /// Loads the deck library owned by an account.
    /// </summary>
    Task<AccountDeckLibraryContract> LoadLibraryAsync(
        Guid accountId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies a revision-guarded mutation batch once for its stable mutation ID.
    /// </summary>
    Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
        Guid accountId,
        AccountDeckMutationBatchRequestContract batch,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}
