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

    [PostgreSqlFact]
    public async Task VerifyOtpAndCreateSessionAsync_consumes_challenges_atomically_and_enforces_attempt_limits()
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
        var now = DateTimeOffset.Parse("2026-04-20T00:00:00Z");
        var sessionExpiresAtUtc = now.AddDays(14);
        var requestWindow = TimeSpan.FromMinutes(15);
        var hashingKey = Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef");
        EmailAddress.TryCreate("player@example.com", out var playerAddress).Should().BeTrue();
        EmailAddress.TryCreate("victim@example.com", out var victimAddress).Should().BeTrue();
        EmailAddress.TryCreate("other@example.com", out var otherAddress).Should().BeTrue();
        EmailAddress.TryCreate("expired@example.com", out var expiredAddress).Should().BeTrue();
        EmailAddress.TryCreate("exhausted@example.com", out var exhaustedAddress).Should().BeTrue();

        async Task CreateChallengeAsync(
            Guid challengeId,
            EmailAddress address,
            string code,
            DateTimeOffset createdAtUtc,
            DateTimeOffset expiresAtUtc)
        {
            var codeHash = EmailOtpCodeHasher.ComputeHash(hashingKey, challengeId, address, code);
            (await store.CreateOtpChallengeAsync(
                challengeId, address, codeHash, createdAtUtc, expiresAtUtc, 5, requestWindow))
                .Should()
                .BeOfType<OtpChallengeCreationResult.Created>();
        }

        Task<OtpChallengeVerificationResult> VerifyAsync(
            Guid challengeId,
            EmailAddress address,
            string code,
            Guid sessionId,
            int maxAttempts = 5)
        {
            var candidateHash = EmailOtpCodeHasher.ComputeHash(hashingKey, challengeId, address, code);
            return store.VerifyOtpAndCreateSessionAsync(
                challengeId,
                address,
                candidateHash,
                sessionId,
                now,
                sessionExpiresAtUtc,
                maxAttempts);
        }

        var playerChallengeId = Guid.NewGuid();
        const string playerCode = "482915";
        await CreateChallengeAsync(
            playerChallengeId, playerAddress!, playerCode, now, now.AddMinutes(10));
        var playerSessionIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var concurrentVerifications = await Task.WhenAll(
            VerifyAsync(playerChallengeId, playerAddress!, playerCode, playerSessionIds[0]),
            VerifyAsync(playerChallengeId, playerAddress!, playerCode, playerSessionIds[1]));
        concurrentVerifications.OfType<OtpChallengeVerificationResult.Authenticated>()
            .Should()
            .ContainSingle();
        concurrentVerifications.OfType<OtpChallengeVerificationResult.Rejected>()
            .Should()
            .ContainSingle();
        var authenticatedPlayer = concurrentVerifications
            .OfType<OtpChallengeVerificationResult.Authenticated>()
            .Single();
        playerSessionIds.Should().Contain(authenticatedPlayer.SessionId);
        authenticatedPlayer.Session.Account.Email.Should().Be("player@example.com");
        authenticatedPlayer.Session.ExpiresAtUtc.Should().Be(sessionExpiresAtUtc);

        var activeSession = await store.GetAccountSessionAsync(authenticatedPlayer.SessionId, now);
        activeSession.Should().BeEquivalentTo(authenticatedPlayer.Session);
        (await store.GetAccountSessionAsync(authenticatedPlayer.SessionId, sessionExpiresAtUtc))
            .Should()
            .BeNull();
        (await store.RevokeAccountSessionAsync(authenticatedPlayer.SessionId, now.AddMinutes(1))).Should().BeTrue();
        (await store.RevokeAccountSessionAsync(authenticatedPlayer.SessionId, now.AddMinutes(1))).Should().BeFalse();
        (await store.GetAccountSessionAsync(authenticatedPlayer.SessionId, now)).Should().BeNull();
        var consumedState = await ReadChallengeStateAsync(connectionString, playerChallengeId);
        consumedState.Should().Be(new StoredOtpState("Consumed", 0));
        (await VerifyAsync(
            playerChallengeId, playerAddress!, playerCode, Guid.NewGuid()))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Rejected>();

        var victimChallengeId = Guid.NewGuid();
        const string victimCode = "136902";
        await CreateChallengeAsync(victimChallengeId, victimAddress!, victimCode, now, now.AddMinutes(10));
        (await VerifyAsync(victimChallengeId, otherAddress!, victimCode, Guid.NewGuid()))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Rejected>();
        (await ReadChallengeStateAsync(connectionString, victimChallengeId))
            .Should()
            .Be(new StoredOtpState("Pending", 0));
        (await VerifyAsync(victimChallengeId, victimAddress!, victimCode, Guid.NewGuid()))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Authenticated>();

        var expiredChallengeId = Guid.NewGuid();
        const string expiredCode = "745210";
        await CreateChallengeAsync(
            expiredChallengeId,
            expiredAddress!,
            expiredCode,
            now.AddMinutes(-20),
            now.AddMinutes(-1));
        (await VerifyAsync(expiredChallengeId, expiredAddress!, expiredCode, Guid.NewGuid()))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Rejected>();
        (await ReadChallengeStateAsync(connectionString, expiredChallengeId))
            .Should()
            .Be(new StoredOtpState("Pending", 0));

        var exhaustedChallengeId = Guid.NewGuid();
        const string exhaustedCode = "351804";
        await CreateChallengeAsync(exhaustedChallengeId, exhaustedAddress!, exhaustedCode, now, now.AddMinutes(10));
        (await VerifyAsync(exhaustedChallengeId, exhaustedAddress!, "000000", Guid.NewGuid(), maxAttempts: 2))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Rejected>();
        (await VerifyAsync(exhaustedChallengeId, exhaustedAddress!, "111111", Guid.NewGuid(), maxAttempts: 2))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Rejected>();
        (await ReadChallengeStateAsync(connectionString, exhaustedChallengeId))
            .Should()
            .Be(new StoredOtpState("Exhausted", 2));
        (await VerifyAsync(exhaustedChallengeId, exhaustedAddress!, exhaustedCode, Guid.NewGuid(), maxAttempts: 2))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Rejected>();

        var deliveryFailedChallengeId = Guid.NewGuid();
        const string deliveryFailedCode = "620493";
        await CreateChallengeAsync(
            deliveryFailedChallengeId,
            playerAddress!,
            deliveryFailedCode,
            now,
            now.AddMinutes(10));
        var deliveryFailedAtUtc = now.AddSeconds(1);
        await store.MarkOtpDeliveryFailedAsync(deliveryFailedChallengeId, deliveryFailedAtUtc);
        (await ReadChallengeStateAsync(connectionString, deliveryFailedChallengeId))
            .Should()
            .Be(new StoredOtpState("DeliveryFailed", 0));
        (await ReadDeliveryFailedAtUtcAsync(connectionString, deliveryFailedChallengeId))
            .Should()
            .Be(deliveryFailedAtUtc);
        (await VerifyAsync(
            deliveryFailedChallengeId,
            playerAddress!,
            deliveryFailedCode,
            Guid.NewGuid()))
            .Should()
            .BeOfType<OtpChallengeVerificationResult.Rejected>();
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

    private static async Task<StoredOtpState> ReadChallengeStateAsync(string connectionString, Guid challengeId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT \"Status\", \"AttemptCount\" FROM otp_challenges WHERE \"Id\" = @id",
            connection);
        command.Parameters.AddWithValue("id", challengeId);
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        return new StoredOtpState(reader.GetString(0), reader.GetInt32(1));
    }

    private static async Task<DateTimeOffset?> ReadDeliveryFailedAtUtcAsync(
        string connectionString,
        Guid challengeId)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            "SELECT \"DeliveryFailedAtUtc\" FROM otp_challenges WHERE \"Id\" = @id",
            connection);
        command.Parameters.AddWithValue("id", challengeId);
        await using var reader = await command.ExecuteReaderAsync();
        (await reader.ReadAsync()).Should().BeTrue();
        return reader.IsDBNull(0) ? null : reader.GetFieldValue<DateTimeOffset>(0);
    }

    private sealed record StoredChallenge(Guid Id, string Status, byte[] CodeHash, DateTimeOffset ExpiresAtUtc);

    private sealed record StoredOtpState(string Status, int AttemptCount);
}
