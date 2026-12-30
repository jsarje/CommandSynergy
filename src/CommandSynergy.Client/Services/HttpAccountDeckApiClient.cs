using System.Net.Http.Json;
using System.Text.Json;
using CommandSynergy.Application.Contracts;

namespace CommandSynergy.Client.Services;

internal sealed class HttpAccountDeckApiClient(HttpClient httpClient) : IAccountDeckApiClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<AccountDeckLibraryContract> LoadLibraryAsync(CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync("/api/account/decks", cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AccountDeckLibraryContract>(
                SerializerOptions,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new JsonException("The account deck library response was empty.");
    }

    public async Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
        AccountDeckMutationBatchRequestContract batch,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(batch);
        using var response = await httpClient.PostAsJsonAsync(
                "/api/account/decks/mutations",
                batch,
                SerializerOptions,
                cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AccountDeckMutationBatchResponseContract>(
                SerializerOptions,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new JsonException("The account deck mutation response was empty.");
    }
}
