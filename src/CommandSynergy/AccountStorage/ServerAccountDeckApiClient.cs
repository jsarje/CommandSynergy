using System.Net;
using System.Security.Claims;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace CommandSynergy.AccountStorage;

internal sealed class ServerAccountDeckApiClient(
    AccountDeckService accountDeckService,
    AuthenticationStateProvider authenticationStateProvider) : IAccountDeckApiClient
{
    public async Task<AccountDeckLibraryContract> LoadLibraryAsync(CancellationToken cancellationToken = default)
    {
        var accountId = await GetAccountIdAsync(cancellationToken).ConfigureAwait(false);
        return await accountDeckService.LoadAsync(accountId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
        AccountDeckMutationBatchRequestContract batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        var accountId = await GetAccountIdAsync(cancellationToken).ConfigureAwait(false);
        return await accountDeckService.ApplyMutationsAsync(accountId, batch, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Guid> GetAccountIdAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var authenticationState = await authenticationStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false);
        var user = authenticationState.User;
        if (user.Identity?.IsAuthenticated != true
            || !Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId)
            || accountId == Guid.Empty)
        {
            throw new HttpRequestException(
                "The account session is not authenticated.",
                inner: null,
                HttpStatusCode.Unauthorized);
        }

        return accountId;
    }
}
