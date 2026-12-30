using CommandSynergy.Application;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Infrastructure;
using CommandSynergy.Infrastructure.AccountStorage;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CommandSynergy.IntegrationTests.Infrastructure;

[Trait("Category", "LocalOnly")]
public sealed class AccountDeckStoreTests
{
    [PostgreSqlFact]
    public async Task Mutation_batches_guard_revisions_and_isolate_each_accounts_library()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        var connectionString = postgres.GetConnectionString();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Accounts"] = connectionString,
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCommandSynergyApplication(configuration);
        services.AddCommandSynergyInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        var contextFactory = provider.GetRequiredService<IDbContextFactory<AccountStorageDbContext>>();
        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            await context.Database.MigrateAsync();
        }

        var now = DateTimeOffset.Parse("2026-04-20T00:00:00Z");
        var ownerAccountId = Guid.NewGuid();
        var otherAccountId = Guid.NewGuid();
        await CreateAccountAsync(connectionString, ownerAccountId, "owner@example.com", now);
        await CreateAccountAsync(connectionString, otherAccountId, "other@example.com", now);

        using var scope = provider.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<AccountDeckService>();
        var originalDeck = CreateDeck("deck-1", "Atraxa Blink", now);
        var createBatch = CreateBatch(
            Guid.NewGuid(),
            new SaveAccountDeckMutationContract
            {
                Request = new SaveAccountDeckRequestContract
                {
                    ExpectedRevisionNumber = 0,
                    Deck = originalDeck,
                },
            });

        var created = await service.ApplyMutationsAsync(ownerAccountId, createBatch);

        created.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Applied);
        created.Library.RevisionNumber.Should().Be(1);
        created.Library.Decks.Should().ContainSingle()
            .Which.RevisionNumber.Should().Be(1);

        var replays = await Task.WhenAll(
            service.ApplyMutationsAsync(ownerAccountId, createBatch),
            service.ApplyMutationsAsync(ownerAccountId, createBatch));
        replays.Should().OnlyContain(result =>
            result.Results.Single().Status == AccountDeckMutationStatuses.Applied);
        (await service.LoadAsync(ownerAccountId)).Decks.Should().ContainSingle();

        var updatedDeck = CreateDeck("deck-1", "Atraxa Control", now.AddMinutes(1));
        var updated = await service.ApplyMutationsAsync(
            ownerAccountId,
            CreateBatch(
                Guid.NewGuid(),
                new SaveAccountDeckMutationContract
                {
                    Request = new SaveAccountDeckRequestContract
                    {
                        ExpectedRevisionNumber = 1,
                        Deck = updatedDeck,
                    },
                }));
        updated.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Applied);
        updated.Library.RevisionNumber.Should().Be(2);
        updated.Library.Decks.Should().ContainSingle()
            .Which.RevisionNumber.Should().Be(2);

        var staleUpdate = await service.ApplyMutationsAsync(
            ownerAccountId,
            CreateBatch(
                Guid.NewGuid(),
                new SaveAccountDeckMutationContract
                {
                    Request = new SaveAccountDeckRequestContract
                    {
                        ExpectedRevisionNumber = 1,
                        Deck = CreateDeck("deck-1", "Stale Deck", now.AddMinutes(2)),
                    },
                }));
        staleUpdate.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Conflict);
        staleUpdate.Results.Single().CurrentDeck!.Deck.Name.Should().Be("Atraxa Control");
        staleUpdate.Library.Decks.Single().RevisionNumber.Should().Be(2);

        var selected = await service.ApplyMutationsAsync(
            ownerAccountId,
            CreateBatch(
                Guid.NewGuid(),
                new SetActiveAccountDeckMutationContract
                {
                    Request = new SetActiveAccountDeckRequestContract
                    {
                        ActiveImportedDeckId = "deck-1",
                        ExpectedLibraryRevisionNumber = 2,
                    },
                }));
        selected.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Applied);
        selected.Library.ActiveImportedDeckId.Should().Be("deck-1");

        var removed = await service.ApplyMutationsAsync(
            ownerAccountId,
            CreateBatch(
                Guid.NewGuid(),
                new RemoveAccountDeckMutationContract
                {
                    Request = new RemoveAccountDeckRequestContract
                    {
                        ImportedDeckId = "deck-1",
                        ExpectedRevisionNumber = 2,
                    },
                }));
        removed.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Applied);
        removed.Library.Decks.Should().BeEmpty();
        removed.Library.ActiveImportedDeckId.Should().BeNull();

        var otherAccountSave = await service.ApplyMutationsAsync(
            otherAccountId,
            CreateBatch(
                Guid.NewGuid(),
                new SaveAccountDeckMutationContract
                {
                    Request = new SaveAccountDeckRequestContract
                    {
                        ExpectedRevisionNumber = 0,
                        Deck = CreateDeck("deck-1", "Other Account Deck", now),
                    },
                }));
        otherAccountSave.Results.Should().ContainSingle()
            .Which.Status.Should().Be(AccountDeckMutationStatuses.Applied);
        (await service.LoadAsync(otherAccountId)).Decks.Should().ContainSingle()
            .Which.Deck.Name.Should().Be("Other Account Deck");
        (await service.LoadAsync(ownerAccountId)).Decks.Should().BeEmpty();

        var mutationIdReuse = createBatch with
        {
            Mutations =
            [
                new SaveAccountDeckMutationContract
                {
                    Request = new SaveAccountDeckRequestContract
                    {
                        ExpectedRevisionNumber = 0,
                        Deck = CreateDeck("deck-1", "Different Request", now),
                    },
                },
            ],
        };
        await service.Invoking(candidate => candidate.ApplyMutationsAsync(ownerAccountId, mutationIdReuse))
            .Should()
            .ThrowAsync<AccountDeckMutationIdReuseException>();
    }

    private static AccountDeckMutationBatchRequestContract CreateBatch(
        Guid mutationId,
        params AccountDeckMutationContract[] mutations) =>
        new()
        {
            MutationId = mutationId,
            Mutations = mutations,
        };

    private static ImportedDeckRecordContract CreateDeck(
        string importedDeckId,
        string name,
        DateTimeOffset importedAtUtc) =>
        new()
        {
            ImportedDeckId = importedDeckId,
            Name = name,
            SourceFormatId = "manual-text",
            ImportedAtUtc = importedAtUtc,
            NormalizedDeck = new PortableDeckSnapshotContract
            {
                DeckName = name,
                ImportedCardCount = 0,
                HasUnresolvedLines = false,
                Entries = [],
                Sections = [],
            },
            Diagnostics = [],
        };

    private static async Task CreateAccountAsync(
        string connectionString,
        Guid accountId,
        string normalizedEmail,
        DateTimeOffset createdAtUtc)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "INSERT INTO accounts (\"Id\", \"NormalizedEmail\", \"CreatedAtUtc\") VALUES (@id, @email, @createdAtUtc)",
            connection);
        command.Parameters.AddWithValue("id", accountId);
        command.Parameters.AddWithValue("email", normalizedEmail);
        command.Parameters.AddWithValue("createdAtUtc", createdAtUtc);
        await command.ExecuteNonQueryAsync();
    }
}
