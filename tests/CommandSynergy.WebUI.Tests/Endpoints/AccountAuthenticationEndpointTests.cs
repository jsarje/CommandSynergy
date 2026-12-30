using System.Net;
using System.Net.Http.Json;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Domain.Accounts;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CommandSynergy.WebUI.Tests.Endpoints;

public sealed class AccountAuthenticationEndpointTests : IClassFixture<TestApplicationFactory>
{
    private readonly TestApplicationFactory factory;

    public AccountAuthenticationEndpointTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task Verify_endpoint_sets_a_secure_cookie_and_returns_no_cookie_credential_in_json()
    {
        var store = new AuthenticationStoreStub();
        using var client = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAccountAuthenticationStore>();
                services.AddSingleton<IAccountAuthenticationStore>(store);
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender, EmailSenderStub>();
            });
        }).CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/email-otp/verify", new VerifyEmailOtpRequestContract
        {
            ChallengeId = Guid.NewGuid(),
            Email = "player@example.com",
            Code = "482915",
        });
        var payload = await response.Content.ReadFromJsonAsync<AccountSessionContract>();
        var cookie = response.Headers.GetValues("Set-Cookie").Single();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        payload.Should().NotBeNull();
        payload!.Account.Email.Should().Be("player@example.com");
        cookie.Should().Contain("__Host-CommandSynergy.Session=");
        cookie.Should().Contain("path=/");
        cookie.Should().Contain("secure");
        cookie.Should().Contain("httponly");
        cookie.Should().Contain("samesite=strict");
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var json = await response.Content.ReadAsStringAsync();
        json.Should().NotContain("sessionId");
        json.Should().NotContain("token");
        store.CandidateCodeHash.Should().HaveCount(32);
        store.SessionId.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Verify_endpoint_does_not_set_a_cookie_for_a_rejected_challenge()
    {
        var store = new AuthenticationStoreStub { RejectVerification = true };
        using var client = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IAccountAuthenticationStore>();
                services.AddSingleton<IAccountAuthenticationStore>(store);
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender, EmailSenderStub>();
            });
        }).CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/email-otp/verify", new VerifyEmailOtpRequestContract
        {
            ChallengeId = Guid.NewGuid(),
            Email = "player@example.com",
            Code = "482915",
        });
        var responseBody = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "response body was {0}", responseBody);
        response.Headers.Contains("Set-Cookie").Should().BeFalse();
    }

    private sealed class AuthenticationStoreStub : IAccountAuthenticationStore
    {
        public bool RejectVerification { get; init; }

        public byte[] CandidateCodeHash { get; private set; } = [];

        public Guid SessionId { get; private set; }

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
            if (RejectVerification)
            {
                return Task.FromResult<OtpChallengeVerificationResult>(new OtpChallengeVerificationResult.Rejected());
            }

            var session = new AccountSessionContract
            {
                Account = new AccountIdentityContract
                {
                    AccountId = Guid.NewGuid(),
                    Email = emailAddress.Value,
                    CreatedAtUtc = nowUtc,
                },
                ExpiresAtUtc = sessionExpiresAtUtc,
            };
            return Task.FromResult<OtpChallengeVerificationResult>(
                new OtpChallengeVerificationResult.Authenticated(sessionId, session));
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

    private sealed class EmailSenderStub : IEmailSender
    {
        public Task SendOtpAsync(
            EmailAddress recipient,
            string code,
            DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken = default)
        {
            return Task.CompletedTask;
        }
    }
}
