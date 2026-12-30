using System.Text;
using System.Security.Cryptography;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Domain.Accounts;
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
public sealed class AccountAuthenticationStoreTests
{
    [PostgreSqlFact]
    public async Task CreateOtpChallengeAsync_serializes_requests_and_throttles_per_email()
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
        services.AddCommandSynergyInfrastructure(configuration);
        using var provider = services.BuildServiceProvider();

        var contextFactory = provider.GetRequiredService<IDbContextFactory<AccountStorageDbContext>>();
        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            await context.Database.MigrateAsync();
        }

        using var scope = provider.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IAccountAuthenticationStore>();
        EmailAddress.TryCreate("Player@Example.com", out var emailAddress).Should().BeTrue();
        var now = DateTimeOffset.Parse("2026-04-20T00:00:00Z");
        var requestWindow = TimeSpan.FromMinutes(15);
        const int maxRequestsPerEmail = 3;
        var challengeIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var codeHashes = new[]
        {
            SHA256.HashData(Encoding.UTF8.GetBytes("otp-code-one")),
            SHA256.HashData(Encoding.UTF8.GetBytes("otp-code-two")),
            SHA256.HashData(Encoding.UTF8.GetBytes("otp-code-three")),
            SHA256.HashData(Encoding.UTF8.GetBytes("otp-code-four")),
        };

        (await store.CreateOtpChallengeAsync(
            challengeIds[0], emailAddress!, codeHashes[0], now, now.AddMinutes(10),
            maxRequestsPerEmail, requestWindow)).Should().BeOfType<OtpChallengeCreationResult.Created>();
        (await store.CreateOtpChallengeAsync(
            challengeIds[1], emailAddress!, codeHashes[1], now, now.AddMinutes(10),
            maxRequestsPerEmail, requestWindow)).Should().BeOfType<OtpChallengeCreationResult.Created>();

        var concurrentResults = await Task.WhenAll(
            store.CreateOtpChallengeAsync(
                challengeIds[2], emailAddress!, codeHashes[2], now, now.AddMinutes(10),
                maxRequestsPerEmail, requestWindow),
            store.CreateOtpChallengeAsync(
                challengeIds[3], emailAddress!, codeHashes[3], now, now.AddMinutes(10),
                maxRequestsPerEmail, requestWindow));

        concurrentResults.Count(result => result is OtpChallengeCreationResult.Created).Should().Be(1);
        var acceptedConcurrentId = concurrentResults[0] is OtpChallengeCreationResult.Created
            ? challengeIds[2]
            : challengeIds[3];
        var throttledResult = concurrentResults
            .OfType<OtpChallengeCreationResult.Throttled>()
            .Should()
            .ContainSingle()
            .Which;
        throttledResult.RetryAfterUtc.Should().Be(now.Add(requestWindow));

        var storedChallenges = await ReadChallengesAsync(connectionString, emailAddress!.Value);
        storedChallenges.Should().HaveCount(3);
        storedChallenges.Count(challenge => challenge.Status == "Pending").Should().Be(1);
        storedChallenges.Count(challenge => challenge.Status == "Superseded").Should().Be(2);
        storedChallenges.Should().OnlyContain(challenge => challenge.ExpiresAtUtc == now.AddMinutes(10));
        storedChallenges.Select(challenge => $"{challenge.Id}:{Convert.ToHexString(challenge.CodeHash)}")
            .Should()
            .BeEquivalentTo(new[]
            {
                $"{challengeIds[0]}:{Convert.ToHexString(codeHashes[0])}",
                $"{challengeIds[1]}:{Convert.ToHexString(codeHashes[1])}",
                $"{acceptedConcurrentId}:{Convert.ToHexString(codeHashes[acceptedConcurrentId == challengeIds[2] ? 2 : 3])}",
            });

        EmailAddress.TryCreate("other@example.com", out var otherEmail).Should().BeTrue();
        (await store.CreateOtpChallengeAsync(
            Guid.NewGuid(), otherEmail!, codeHashes[3], now, now.AddMinutes(10),
            maxRequestsPerEmail, requestWindow)).Should().BeOfType<OtpChallengeCreationResult.Created>();
    }

    private static async Task<List<StoredChallenge>> ReadChallengesAsync(
        string connectionString,
        string normalizedEmail)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT \"Id\", \"Status\", \"CodeHash\", \"ExpiresAtUtc\" FROM otp_challenges WHERE \"NormalizedEmail\" = @email",
            connection);
        command.Parameters.AddWithValue("email", normalizedEmail);
        await using var reader = await command.ExecuteReaderAsync();
        var challenges = new List<StoredChallenge>();
        while (await reader.ReadAsync())
        {
            challenges.Add(new StoredChallenge(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetFieldValue<byte[]>(2),
                reader.GetFieldValue<DateTimeOffset>(3)));
        }

        return challenges;
    }

    private sealed record StoredChallenge(Guid Id, string Status, byte[] CodeHash, DateTimeOffset ExpiresAtUtc);
}
