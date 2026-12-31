using System.Net;
using System.Net.Http.Json;
using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Domain.Accounts;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CommandSynergy.WebUI.Tests.Endpoints;

public sealed class AccountAuthenticationEndpointTests : IClassFixture<TestApplicationFactory>
{
    private const string AccountOrigin = "https://localhost:7181";

    private readonly TestApplicationFactory factory;

    public AccountAuthenticationEndpointTests(TestApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Fact]
    public async Task Verify_endpoint_sets_a_secure_cookie_and_returns_no_cookie_credential_in_json()
    {
        var store = new AuthenticationStoreStub();
        using var client = CreateClient(store);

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
        using var client = CreateClient(store);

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

    [Fact]
    public async Task Session_endpoint_requires_a_server_session_and_uses_its_account_owner()
    {
        var sessionId = Guid.NewGuid();
        var expectedSession = CreateSession(Guid.NewGuid(), "owner@example.com");
        var store = new AuthenticationStoreStub();
        store.Sessions.Add(sessionId, expectedSession);
        using var client = CreateClient(store);

        var unauthenticatedResponse = await client.GetAsync("/api/auth/session");

        unauthenticatedResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-CommandSynergy.Session={sessionId:N}");
        var response = await client.GetAsync($"/api/auth/session?accountId={Guid.NewGuid():D}");
        var actualSession = await response.Content.ReadFromJsonAsync<AccountSessionContract>();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        actualSession.Should().BeEquivalentTo(expectedSession);
    }

    [Fact]
    public async Task Sign_out_revokes_the_session_and_returns_cache_separation_instructions()
    {
        var sessionId = Guid.NewGuid();
        var store = new AuthenticationStoreStub();
        store.Sessions.Add(sessionId, CreateSession(Guid.NewGuid(), "owner@example.com"));
        using var client = CreateClient(store);
        client.DefaultRequestHeaders.Add("Cookie", $"__Host-CommandSynergy.Session={sessionId:N}");

        var response = await client.PostAsync("/api/auth/sign-out", content: null);
        var payload = await response.Content.ReadFromJsonAsync<AccountSignOutResponseContract>();
        var cookie = response.Headers.GetValues("Set-Cookie").Single();
        var sessionResponse = await client.GetAsync("/api/auth/session");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        store.RevokedSessions.Should().ContainSingle().Which.Should().Be(sessionId);
        cookie.Should().Contain("__Host-CommandSynergy.Session=");
        cookie.Should().Contain("expires=Thu, 01 Jan 1970 00:00:00 GMT");
        cookie.Should().Contain("secure");
        cookie.Should().Contain("httponly");
        payload.Should().BeEquivalentTo(new AccountSignOutResponseContract
        {
            ClearAccountScopedCache = true,
            PreserveLocalDeckLibrary = true,
            PreserveUnsentMutations = true,
        });
        sessionResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Request_endpoint_rejects_a_cross_origin_post_before_creating_a_challenge()
    {
        var store = new AuthenticationStoreStub();
        using var client = CreateClient(store);
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example");

        var response = await client.PostAsJsonAsync("/api/auth/email-otp/request", new RequestEmailOtpRequestContract
        {
            Email = "player@example.com",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        store.CreateChallengeCallCount.Should().Be(0);

        client.DefaultRequestHeaders.Remove("Origin");
        var missingOriginResponse = await client.PostAsJsonAsync(
            "/api/auth/email-otp/request",
            new RequestEmailOtpRequestContract
            {
                Email = "player@example.com",
            });

        missingOriginResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        store.CreateChallengeCallCount.Should().Be(0);
    }

    [Fact]
    public async Task Request_endpoint_accepts_plain_http_from_same_origin_in_development()
    {
        var store = new AuthenticationStoreStub();
        using var client = CreateClient(
            store,
            "http://localhost:7181",
            allowAutoRedirect: false,
            origin: "http://localhost:7181",
            environmentName: "Development");

        var response = await client.PostAsJsonAsync("/api/auth/email-otp/request", new RequestEmailOtpRequestContract
        {
            Email = "player@example.com",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        store.CreateChallengeCallCount.Should().Be(1);
    }

    [Fact]
    public async Task Request_endpoint_rejects_plain_http_cross_origin_in_development()
    {
        var store = new AuthenticationStoreStub();
        using var client = CreateClient(
            store,
            "http://localhost:7181",
            allowAutoRedirect: false,
            origin: "http://attacker.example",
            environmentName: "Development");

        var response = await client.PostAsJsonAsync("/api/auth/email-otp/request", new RequestEmailOtpRequestContract
        {
            Email = "player@example.com",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        store.CreateChallengeCallCount.Should().Be(0);
    }

    [Fact]
    public async Task Request_endpoint_rejects_plain_http_in_production()
    {
        var store = new AuthenticationStoreStub();
        using var client = CreateClient(
            store,
            "http://localhost:7181",
            allowAutoRedirect: false,
            origin: "http://localhost:7181",
            environmentName: "Production");

        var response = await client.PostAsJsonAsync("/api/auth/email-otp/request", new RequestEmailOtpRequestContract
        {
            Email = "player@example.com",
        });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        store.CreateChallengeCallCount.Should().Be(0);
    }

    [Fact]
    public async Task Request_endpoint_accepts_https_forwarded_by_a_non_loopback_proxy()
    {
        var store = new AuthenticationStoreStub();
        using var client = CreateClient(
            store,
            "http://localhost:7181",
            allowAutoRedirect: false,
            remoteIpAddress: IPAddress.Parse("172.28.0.2"));
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");

        var response = await client.PostAsJsonAsync("/api/auth/email-otp/request", new RequestEmailOtpRequestContract
        {
            Email = "player@example.com",
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        store.CreateChallengeCallCount.Should().Be(1);
    }

    private HttpClient CreateClient(
        AuthenticationStoreStub store,
        string baseAddress = AccountOrigin,
        bool allowAutoRedirect = true,
        IPAddress? remoteIpAddress = null,
        string origin = AccountOrigin,
        string environmentName = "Development")
    {
        var client = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            if (environmentName == "Production")
            {
                builder.ConfigureAppConfiguration((_, configuration) =>
                {
                    configuration.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Accounts"] = "Host=localhost;Port=5432;Database=commandsynergy;Username=test;Password=test;SSL Mode=Require;Trust Server Certificate=true",
                        ["AccountAuthentication:PublicOrigin"] = AccountOrigin,
                        ["AccountAuthentication:OtpHashingKey"] = Convert.ToBase64String(new byte[32]),
                        ["AccountAuthentication:Cookie:Name"] = "__Host-CommandSynergy.Session",
                        ["AccountAuthentication:Cookie:Secure"] = "true",
                        ["AccountAuthentication:Cookie:HttpOnly"] = "true",
                        ["AccountAuthentication:Cookie:SameSite"] = "Strict",
                        ["Bird:ApiKey"] = "test",
                        ["Bird:FromAddress"] = "sender@example.com",
                        ["Bird:BaseUrl"] = "https://example.com/",
                    });
                });
            }
            builder.ConfigureServices(services =>
            {
                if (remoteIpAddress is not null)
                {
                    services.AddSingleton<IStartupFilter>(new RemoteIpAddressStartupFilter(remoteIpAddress));
                }

                services.RemoveAll<IAccountAuthenticationStore>();
                services.AddSingleton<IAccountAuthenticationStore>(store);
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender, EmailSenderStub>();
            });
        }).CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(baseAddress),
            AllowAutoRedirect = allowAutoRedirect,
        });
        client.DefaultRequestHeaders.Add("Origin", origin);
        return client;
    }

    private sealed class RemoteIpAddressStartupFilter(IPAddress remoteIpAddress) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    context.Connection.RemoteIpAddress = remoteIpAddress;
                    await nextMiddleware(context);
                });
                next(app);
            };
        }
    }

    private static AccountSessionContract CreateSession(Guid accountId, string email)
    {
        var createdAtUtc = DateTimeOffset.Parse("2026-04-20T00:00:00Z");
        return new AccountSessionContract
        {
            Account = new AccountIdentityContract
            {
                AccountId = accountId,
                Email = email,
                CreatedAtUtc = createdAtUtc,
            },
            ExpiresAtUtc = createdAtUtc.AddDays(14),
        };
    }

    private sealed class AuthenticationStoreStub : IAccountAuthenticationStore
    {
        public bool RejectVerification { get; init; }

        public Dictionary<Guid, AccountSessionContract> Sessions { get; } = [];

        public List<Guid> RevokedSessions { get; } = [];

        public int CreateChallengeCallCount { get; private set; }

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
            CreateChallengeCallCount++;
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
            Sessions[sessionId] = session;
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
            return Task.FromResult(Sessions.TryGetValue(sessionId, out var session) ? session : null);
        }

        public Task<bool> RevokeAccountSessionAsync(
            Guid sessionId,
            DateTimeOffset revokedAtUtc,
            CancellationToken cancellationToken = default)
        {
            RevokedSessions.Add(sessionId);
            return Task.FromResult(Sessions.Remove(sessionId));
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
