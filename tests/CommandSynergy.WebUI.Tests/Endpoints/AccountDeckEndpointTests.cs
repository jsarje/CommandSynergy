using System.Net;
using System.Net.Http.Json;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Client.Services;
using CommandSynergy.Domain.Accounts;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CommandSynergy.WebUI.Tests.Endpoints;

public sealed class AccountDeckEndpointTests(TestApplicationFactory factory)
    : IClassFixture<TestApplicationFactory>
{
    private const string AccountOrigin = "https://localhost:7181";
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-04-20T00:00:00Z");

    [Fact]
    public async Task Load_endpoint_requires_a_session_and_uses_its_account_id()
    {
        var sessionId = Guid.NewGuid();
        var ownerAccountId = Guid.NewGuid();
        var authenticationStore = new AuthenticationStoreStub(sessionId, CreateSession(ownerAccountId));
        var deckStore = new AccountDeckStoreStub(CreateLibrary());
        using var client = CreateClient(authenticationStore, deckStore);

        var anonymousResponse = await client.GetAsync("/api/account/decks");

        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        deckStore.LoadedAccountIds.Should().BeEmpty();

        client.DefaultRequestHeaders.Add("Cookie", $"__Host-CommandSynergy.Session={sessionId:N}");
        var response = await client.GetAsync($"/api/account/decks?accountId={Guid.NewGuid():D}");
        var library = await response.Content.ReadFromJsonAsync<AccountDeckLibraryContract>();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        library.Should().BeEquivalentTo(deckStore.Library);
        deckStore.LoadedAccountIds.Should().ContainSingle().Which.Should().Be(ownerAccountId);
    }

    [Fact]
    public async Task Mutation_endpoint_requires_authentication_and_validates_the_request_origin()
    {
        var sessionId = Guid.NewGuid();
        var ownerAccountId = Guid.NewGuid();
        var authenticationStore = new AuthenticationStoreStub(sessionId, CreateSession(ownerAccountId));
        var deckStore = new AccountDeckStoreStub(CreateLibrary());
        using var client = CreateClient(authenticationStore, deckStore);
        var batch = CreateBatch();

        var anonymousResponse = await client.PostAsJsonAsync("/api/account/decks/mutations", batch);

        anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        deckStore.AppliedBatches.Should().BeEmpty();

        client.DefaultRequestHeaders.Add("Cookie", $"__Host-CommandSynergy.Session={sessionId:N}");
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example");
        var crossOriginResponse = await client.PostAsJsonAsync("/api/account/decks/mutations", batch);

        crossOriginResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        deckStore.AppliedBatches.Should().BeEmpty();

        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", AccountOrigin);
        var response = await client.PostAsJsonAsync("/api/account/decks/mutations", batch);
        var result = await response.Content.ReadFromJsonAsync<AccountDeckMutationBatchResponseContract>();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        result.Should().NotBeNull();
        result!.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Applied);
        deckStore.AppliedBatches.Should().ContainSingle()
            .Which.AccountId.Should().Be(ownerAccountId);
        deckStore.AppliedBatches.Single().Batch.Should().BeEquivalentTo(batch);
    }

    [Fact]
    public async Task Mutation_endpoint_returns_validation_and_idempotency_errors_as_client_responses()
    {
        var sessionId = Guid.NewGuid();
        var ownerAccountId = Guid.NewGuid();
        var authenticationStore = new AuthenticationStoreStub(sessionId, CreateSession(ownerAccountId));
        var deckStore = new AccountDeckStoreStub(CreateLibrary()) { ReuseMutationId = true };
        using var client = CreateClient(authenticationStore, deckStore);
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-CommandSynergy.Session={sessionId:N}");

        var invalidResponse = await client.PostAsJsonAsync(
            "/api/account/decks/mutations",
            new AccountDeckMutationBatchRequestContract
            {
                MutationId = Guid.NewGuid(),
                Mutations = [],
            });
        var invalidBody = await invalidResponse.Content.ReadAsStringAsync();

        invalidResponse.StatusCode.Should().Be(HttpStatusCode.BadRequest, "response body was {0}", invalidBody);
        deckStore.AppliedBatches.Should().BeEmpty();

        var conflictResponse = await client.PostAsJsonAsync("/api/account/decks/mutations", CreateBatch());

        conflictResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
        deckStore.AppliedBatches.Should().ContainSingle();
    }

    [Fact]
    public void Server_circuit_can_resolve_the_account_sync_state()
    {
        using var webFactory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAccountDeckStore>();
                services.AddSingleton<IAccountDeckStore>(new AccountDeckStoreStub(CreateLibrary()));
            });
        });

        using var scope = webFactory.Services.CreateScope();
        var libraryState = scope.ServiceProvider.GetRequiredService<IImportedDeckLibraryState>();
        var syncState = scope.ServiceProvider.GetRequiredService<IAccountDeckSyncState>();

        libraryState.IsHydrated.Should().BeFalse();
        syncState.Snapshot.Status.Should().Be(AccountDeckSyncStatus.SignedOut);
    }

    private HttpClient CreateClient(
        AuthenticationStoreStub authenticationStore,
        AccountDeckStoreStub deckStore)
    {
        var client = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAccountAuthenticationStore>();
                services.AddSingleton<IAccountAuthenticationStore>(authenticationStore);
                services.RemoveAll<IAccountDeckStore>();
                services.AddSingleton<IAccountDeckStore>(deckStore);
            });
        }).CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(AccountOrigin),
        });
        client.DefaultRequestHeaders.Add("Origin", AccountOrigin);
        return client;
    }

    private static AccountSessionContract CreateSession(Guid accountId) =>
        new()
        {
            Account = new AccountIdentityContract
            {
                AccountId = accountId,
                Email = "owner@example.com",
                CreatedAtUtc = Now,
            },
            ExpiresAtUtc = Now.AddDays(14),
        };

    private static AccountDeckLibraryContract CreateLibrary() =>
        new()
        {
            RevisionNumber = 3,
            ActiveImportedDeckId = "deck-1",
            UpdatedAtUtc = Now,
            Decks = [],
        };

    private static AccountDeckMutationBatchRequestContract CreateBatch() =>
        new()
        {
            MutationId = Guid.NewGuid(),
            Mutations =
            [
                new SetActiveAccountDeckMutationContract
                {
                    Request = new SetActiveAccountDeckRequestContract
                    {
                        ActiveImportedDeckId = "deck-1",
                        ExpectedLibraryRevisionNumber = 3,
                    },
                },
            ],
        };

    private sealed class AccountDeckStoreStub(AccountDeckLibraryContract library) : IAccountDeckStore
    {
        public AccountDeckLibraryContract Library { get; } = library;

        public List<Guid> LoadedAccountIds { get; } = [];

        public List<(Guid AccountId, AccountDeckMutationBatchRequestContract Batch)> AppliedBatches { get; } = [];

        public bool ReuseMutationId { get; init; }

        public Task<AccountDeckLibraryContract> LoadLibraryAsync(
            Guid accountId,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken = default)
        {
            LoadedAccountIds.Add(accountId);
            return Task.FromResult(Library);
        }

        public Task<AccountDeckMutationBatchResponseContract> ApplyMutationsAsync(
            Guid accountId,
            AccountDeckMutationBatchRequestContract batch,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken = default)
        {
            AppliedBatches.Add((accountId, batch));
            if (ReuseMutationId)
            {
                throw new AccountDeckMutationIdReuseException();
            }

            return Task.FromResult(new AccountDeckMutationBatchResponseContract
            {
                Library = Library,
                Results = batch.Mutations.Select((_, index) => new AccountDeckMutationResultContract
                {
                    MutationIndex = index,
                    Status = AccountDeckMutationStatuses.Applied,
                }).ToArray(),
            });
        }
    }

    private sealed class AuthenticationStoreStub(
        Guid sessionId,
        AccountSessionContract session) : IAccountAuthenticationStore
    {
        public Task<OtpChallengeCreationResult> CreateOtpChallengeAsync(
            Guid challengeId,
            EmailAddress emailAddress,
            byte[] codeHash,
            DateTimeOffset createdAtUtc,
            DateTimeOffset expiresAtUtc,
            int maxRequestsPerEmail,
            TimeSpan requestWindow,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<OtpChallengeCreationResult>(new OtpChallengeCreationResult.Created());

        public Task<OtpChallengeVerificationResult> VerifyOtpAndCreateSessionAsync(
            Guid challengeId,
            EmailAddress emailAddress,
            byte[] candidateCodeHash,
            Guid newSessionId,
            DateTimeOffset nowUtc,
            DateTimeOffset sessionExpiresAtUtc,
            int maxAttempts,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<OtpChallengeVerificationResult>(new OtpChallengeVerificationResult.Rejected());

        public Task MarkOtpDeliveryFailedAsync(
            Guid challengeId,
            DateTimeOffset deliveryFailedAtUtc,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<AccountSessionContract?> GetAccountSessionAsync(
            Guid requestedSessionId,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountSessionContract?>(requestedSessionId == sessionId ? session : null);

        public Task<bool> RevokeAccountSessionAsync(
            Guid requestedSessionId,
            DateTimeOffset revokedAtUtc,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(requestedSessionId == sessionId);
    }
}
