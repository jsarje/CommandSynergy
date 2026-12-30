using System.Text;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Domain.Accounts;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Application.Tests.Accounts;

public sealed class VerifyEmailOtpServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-04-20T00:00:00Z");
    private static readonly byte[] HashingKey = Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef");

    [Fact]
    public async Task VerifyAsync_hashes_the_challenge_context_and_uses_configured_limits()
    {
        var challengeId = Guid.NewGuid();
        EmailAddress.TryCreate(" Player@Example.com ", out var emailAddress).Should().BeTrue();
        var accountSession = new AccountSessionContract
        {
            Account = new AccountIdentityContract
            {
                AccountId = Guid.NewGuid(),
                Email = "player@example.com",
                CreatedAtUtc = Now,
            },
            ExpiresAtUtc = Now.AddDays(14),
        };
        var store = new CapturingAuthenticationStore
        {
            VerificationResult = new OtpChallengeVerificationResult.Authenticated(Guid.Empty, accountSession),
        };
        var service = CreateService(store);

        var result = await service.VerifyAsync(challengeId, emailAddress!, "482915");

        var authenticatedResult = result.Should()
            .BeOfType<OtpChallengeVerificationResult.Authenticated>()
            .Which;
        authenticatedResult.Session.Should().BeEquivalentTo(accountSession);
        store.CandidateCodeHash.Should().Equal(
            EmailOtpCodeHasher.ComputeHash(HashingKey, challengeId, emailAddress!, "482915"));
        authenticatedResult.SessionId.Should().Be(store.SessionId);
        store.SessionId.Should().NotBeEmpty();
        store.SessionExpiresAtUtc.Should().Be(Now.AddDays(14));
        store.MaxAttempts.Should().Be(5);
    }

    [Fact]
    public async Task VerifyAsync_returns_the_store_rejection_without_a_session()
    {
        var store = new CapturingAuthenticationStore
        {
            VerificationResult = new OtpChallengeVerificationResult.Rejected(),
        };
        var service = CreateService(store);
        EmailAddress.TryCreate("player@example.com", out var emailAddress).Should().BeTrue();

        var result = await service.VerifyAsync(Guid.NewGuid(), emailAddress!, "123456");

        result.Should().BeOfType<OtpChallengeVerificationResult.Rejected>();
    }

    private static VerifyEmailOtpService CreateService(CapturingAuthenticationStore store)
    {
        var options = Options.Create(new AccountAuthenticationOptions
        {
            OtpHashingKey = Convert.ToBase64String(HashingKey),
        });

        return new VerifyEmailOtpService(store, options, new FixedTimeProvider(Now));
    }

    private sealed class CapturingAuthenticationStore : IAccountAuthenticationStore
    {
        public OtpChallengeVerificationResult VerificationResult { get; init; }
            = new OtpChallengeVerificationResult.Rejected();

        public byte[] CandidateCodeHash { get; private set; } = [];

        public Guid SessionId { get; private set; }

        public DateTimeOffset SessionExpiresAtUtc { get; private set; }

        public int MaxAttempts { get; private set; }

        public Task<OtpChallengeCreationResult> CreateOtpChallengeAsync(
            Guid challengeId,
            EmailAddress emailAddress,
            byte[] codeHash,
            DateTimeOffset createdAtUtc,
            DateTimeOffset expiresAtUtc,
            int maxRequestsPerEmail,
            TimeSpan requestWindow,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<OtpChallengeCreationResult>(new OtpChallengeCreationResult.Created());
        }

        public Task<OtpChallengeVerificationResult> VerifyOtpAndCreateSessionAsync(
            Guid challengeId,
            EmailAddress emailAddress,
            byte[] candidateCodeHash,
            Guid sessionId,
            DateTimeOffset nowUtc,
            DateTimeOffset sessionExpiresAtUtc,
            int maxAttempts,
            CancellationToken cancellationToken = default)
        {
            CandidateCodeHash = candidateCodeHash;
            SessionId = sessionId;
            SessionExpiresAtUtc = sessionExpiresAtUtc;
            MaxAttempts = maxAttempts;
            return Task.FromResult(VerificationResult is OtpChallengeVerificationResult.Authenticated authenticated
                ? new OtpChallengeVerificationResult.Authenticated(sessionId, authenticated.Session)
                : VerificationResult);
        }

        public Task MarkOtpDeliveryFailedAsync(
            Guid challengeId,
            DateTimeOffset deliveryFailedAtUtc,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }

        public Task<AccountSessionContract?> GetAccountSessionAsync(
            Guid sessionId,
            DateTimeOffset nowUtc,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<AccountSessionContract?>(null);
        }

        public Task<bool> RevokeAccountSessionAsync(
            Guid sessionId,
            DateTimeOffset revokedAtUtc,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(false);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
