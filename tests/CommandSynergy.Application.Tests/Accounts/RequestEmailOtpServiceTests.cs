using System.Text;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Domain.Accounts;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Application.Tests.Accounts;

public sealed class RequestEmailOtpServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-04-20T00:00:00Z");
    private static readonly byte[] HashingKey = Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef");

    [Fact]
    public async Task RequestAsync_stores_a_bound_hash_and_sends_a_six_digit_code()
    {
        var store = new CapturingAuthenticationStore();
        var sender = new CapturingEmailSender();
        var service = CreateService(store, sender);
        EmailAddress.TryCreate(" Player@Example.com ", out var emailAddress).Should().BeTrue();

        var response = await service.RequestAsync(emailAddress!);

        response.Status.Should().Be(EmailOtpRequestStatuses.PendingVerification);
        response.ChallengeId.Should().Be(store.ChallengeId);
        response.ExpiresAtUtc.Should().Be(Now.AddMinutes(10));
        store.EmailAddress!.Value.Should().Be("player@example.com");
        store.CodeHash.Should().HaveCount(32);
        sender.Messages.Should().ContainSingle();
        sender.Messages[0].Code.Should().MatchRegex("^[0-9]{6}$");
        sender.Messages[0].ExpiresAtUtc.Should().Be(Now.AddMinutes(10));
        EmailAddress.TryCreate("other@example.com", out var otherEmail).Should().BeTrue();
        EmailOtpCodeHasher.VerifyCode(
            HashingKey,
            store.ChallengeId,
            store.EmailAddress,
            sender.Messages[0].Code,
            store.CodeHash).Should().BeTrue();
        EmailOtpCodeHasher.VerifyCode(
            HashingKey,
            store.ChallengeId,
            otherEmail!,
            sender.Messages[0].Code,
            store.CodeHash).Should().BeFalse();
        EmailOtpCodeHasher.VerifyCode(
            HashingKey,
            store.ChallengeId,
            store.EmailAddress,
            sender.Messages[0].Code == "000000" ? "000001" : "000000",
            store.CodeHash).Should().BeFalse();
        EmailOtpCodeHasher.VerifyCode(
            HashingKey,
            Guid.NewGuid(),
            store.EmailAddress,
            sender.Messages[0].Code,
            store.CodeHash).Should().BeFalse();
        EmailOtpCodeHasher.VerifyCode(
            Encoding.UTF8.GetBytes("abcdef0123456789abcdef0123456789"),
            store.ChallengeId,
            store.EmailAddress,
            sender.Messages[0].Code,
            store.CodeHash).Should().BeFalse();
    }

    [Fact]
    public async Task RequestAsync_returns_the_same_public_status_for_different_addresses()
    {
        var store = new CapturingAuthenticationStore();
        var sender = new CapturingEmailSender();
        var service = CreateService(store, sender);
        EmailAddress.TryCreate("known@example.com", out var knownAddress).Should().BeTrue();
        EmailAddress.TryCreate("unknown@example.com", out var unknownAddress).Should().BeTrue();

        var knownResponse = await service.RequestAsync(knownAddress!);
        var unknownResponse = await service.RequestAsync(unknownAddress!);

        knownResponse.Status.Should().Be(unknownResponse.Status);
        knownResponse.Status.Should().Be(EmailOtpRequestStatuses.PendingVerification);
        knownResponse.ChallengeId.Should().NotBeNull();
        unknownResponse.ChallengeId.Should().NotBeNull();
        knownResponse.ChallengeId!.Value.Should().NotBe(unknownResponse.ChallengeId!.Value);
        sender.Messages.Should().HaveCount(2);
        store.RequestedAddresses.Should().BeEquivalentTo(new[] { "known@example.com", "unknown@example.com" });
    }

    [Fact]
    public async Task RequestAsync_returns_retry_state_without_sending_when_throttled()
    {
        var retryAfterUtc = Now.AddMinutes(5);
        var store = new CapturingAuthenticationStore
        {
            Result = new OtpChallengeCreationResult.Throttled(retryAfterUtc),
        };
        var sender = new CapturingEmailSender();
        var service = CreateService(store, sender);
        EmailAddress.TryCreate("player@example.com", out var emailAddress).Should().BeTrue();

        var response = await service.RequestAsync(emailAddress!);

        response.Status.Should().Be(EmailOtpRequestStatuses.Retry);
        response.ChallengeId.Should().BeNull();
        response.ExpiresAtUtc.Should().BeNull();
        response.RetryAfterUtc.Should().Be(retryAfterUtc);
        sender.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task RequestAsync_records_delivery_failure_and_returns_the_generic_pending_state()
    {
        var store = new CapturingAuthenticationStore();
        var sender = new CapturingEmailSender
        {
            Failure = new EmailDeliveryException(new IOException("Mailjet delivery unavailable.")),
        };
        var service = CreateService(store, sender);
        EmailAddress.TryCreate("player@example.com", out var emailAddress).Should().BeTrue();

        var response = await service.RequestAsync(emailAddress!);

        response.Status.Should().Be(EmailOtpRequestStatuses.PendingVerification);
        response.ChallengeId.Should().Be(store.ChallengeId);
        response.ExpiresAtUtc.Should().Be(Now.AddMinutes(10));
        store.DeliveryFailedChallengeId.Should().Be(store.ChallengeId);
        store.DeliveryFailedAtUtc.Should().Be(Now);
        sender.FailedCode.Should().MatchRegex("^[0-9]{6}$");
        System.Text.Json.JsonSerializer.Serialize(response).Should().NotContain(sender.FailedCode);
    }

    private static RequestEmailOtpService CreateService(
        CapturingAuthenticationStore store,
        CapturingEmailSender sender)
    {
        var options = Options.Create(new AccountAuthenticationOptions
        {
            OtpHashingKey = Convert.ToBase64String(HashingKey),
        });

        return new RequestEmailOtpService(store, sender, options, new FixedTimeProvider(Now));
    }

    private sealed class CapturingAuthenticationStore : IAccountAuthenticationStore
    {
        public OtpChallengeCreationResult Result { get; init; } = new OtpChallengeCreationResult.Created();

        public OtpChallengeVerificationResult VerificationResult { get; init; }
            = new OtpChallengeVerificationResult.Rejected();

        public Guid ChallengeId { get; private set; }

        public EmailAddress? EmailAddress { get; private set; }

        public byte[] CodeHash { get; private set; } = [];

        public List<string> RequestedAddresses { get; } = [];

        public Guid? DeliveryFailedChallengeId { get; private set; }

        public DateTimeOffset? DeliveryFailedAtUtc { get; private set; }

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
            ChallengeId = challengeId;
            EmailAddress = emailAddress;
            CodeHash = codeHash;
            RequestedAddresses.Add(emailAddress.Value);
            return Task.FromResult(Result);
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
            return Task.FromResult(VerificationResult);
        }

        public Task MarkOtpDeliveryFailedAsync(
            Guid challengeId,
            DateTimeOffset deliveryFailedAtUtc,
            CancellationToken cancellationToken = default)
        {
            DeliveryFailedChallengeId = challengeId;
            DeliveryFailedAtUtc = deliveryFailedAtUtc;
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

    private sealed class CapturingEmailSender : IEmailSender
    {
        public List<SentOtp> Messages { get; } = [];

        public EmailDeliveryException? Failure { get; init; }

        public string? FailedCode { get; private set; }

        public Task SendOtpAsync(
            EmailAddress recipient,
            string code,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            if (Failure is not null)
            {
                FailedCode = code;
                throw Failure;
            }

            Messages.Add(new SentOtp(recipient, code, expiresAtUtc));
            return Task.CompletedTask;
        }
    }

    private sealed record SentOtp(EmailAddress Recipient, string Code, DateTimeOffset ExpiresAtUtc);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
