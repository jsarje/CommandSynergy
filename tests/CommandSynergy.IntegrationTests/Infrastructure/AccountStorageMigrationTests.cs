using CommandSynergy.Infrastructure.AccountStorage;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace CommandSynergy.IntegrationTests.Infrastructure;

[Trait("Category", "LocalOnly")]
public sealed class AccountStorageMigrationTests
{
    [PostgreSqlFact]
    public async Task MigrateAsync_WhenDatabaseIsEmpty_CreatesAccountStorageSchema()
    {
        await using var postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();

        var options = new DbContextOptionsBuilder<AccountStorageDbContext>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;

        await using (var context = new AccountStorageDbContext(options))
        {
            await context.Database.MigrateAsync();
            var appliedMigrations = await context.Database.GetAppliedMigrationsAsync();
            var pendingMigrations = await context.Database.GetPendingMigrationsAsync();

            appliedMigrations.Should().ContainInOrder(
                "20261230143223_AccountStorageInitial",
                "20261230155053_AccountDeckMutationReceipts",
                "20261231095746_RemoveUnusedAccountLibraryMigrationState");
            pendingMigrations.Should().BeEmpty();
        }

        await using var connection = new NpgsqlConnection(postgres.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public'",
            connection);
        await using var reader = await command.ExecuteReaderAsync();

        var tables = new List<string>();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        tables.Should().Contain(
            "accounts",
            "otp_challenges",
            "account_sessions",
            "account_libraries",
            "account_decks",
            "account_deck_revisions",
            "account_deck_mutation_receipts");
        tables.Should().NotContain("account_library_migrations");
    }
}

public sealed class PostgreSqlFactAttribute : FactAttribute
{
    public PostgreSqlFactAttribute()
    {
        if (!string.Equals(
                Environment.GetEnvironmentVariable("COMMANDSYNERGY_RUN_POSTGRES_TESTS"),
                "1",
                StringComparison.Ordinal))
        {
            Skip = "Set COMMANDSYNERGY_RUN_POSTGRES_TESTS=1 to run PostgreSQL container tests.";
        }
    }
}
