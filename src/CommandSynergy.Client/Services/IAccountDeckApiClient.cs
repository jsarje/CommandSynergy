using CommandSynergy.Application.Contracts;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Loads and mutates the library belonging to the authenticated account.
/// </summary>
public interface IAccountDeckApiClient
{
    /// <summary>
    /// Loads the latest account library.
    /// </summary>
    Task<AccountDeckLibraryContract> LoadLibraryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies an idempotent account mutation batch.
    /// </summary>
    Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
        AccountDeckMutationBatchRequestContract batch,
        CancellationToken cancellationToken = default);
}
