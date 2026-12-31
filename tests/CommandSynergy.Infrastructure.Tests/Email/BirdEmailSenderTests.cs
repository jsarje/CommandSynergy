using System.Net;
using System.Text;
using System.Text.Json;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Domain.Accounts;
using CommandSynergy.Infrastructure.Email;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure.Tests.Email;

public sealed class BirdEmailSenderTests
{
    [Fact]
    public async Task SendOtpAsync_posts_the_bearer_payload_to_bird()
    {
        var handler = new CapturingBirdHandler(
            CreateJsonResponse(HttpStatusCode.OK, "{}"));
        var options = new BirdOptions
        {
            ApiKey = "bk_test-key",
            FromAddress = "signin@example.com",
            FromName = "CommandSynergy",
            BaseUrl = "https://eu1.platform.bird.com/",
        };
        var sender = new BirdEmailSender(
            Options.Create(options),
            new HttpClient(handler));
        EmailAddress.TryCreate("Player@Example.com", out var recipient).Should().BeTrue();
        var expiresAtUtc = DateTimeOffset.Parse("2026-04-20T00:10:00Z");

        await sender.SendOtpAsync(recipient!, "482915", expiresAtUtc);

        handler.RequestUri.Should().Be("https://eu1.platform.bird.com/v1/email/messages");
        handler.AuthorizationScheme.Should().Be("Bearer");
        handler.AuthorizationParameter.Should().Be("bk_test-key");

        using var payload = JsonDocument.Parse(handler.RequestBody);
        payload.RootElement.GetProperty("from").GetProperty("email").GetString().Should().Be("signin@example.com");
        payload.RootElement.GetProperty("from").GetProperty("name").GetString().Should().Be("CommandSynergy");
        payload.RootElement.GetProperty("to")[0].GetString().Should().Be("player@example.com");
        payload.RootElement.GetProperty("subject").GetString().Should().Be("Your CommandSynergy sign-in code");
        payload.RootElement.GetProperty("html").GetString().Should().Contain("482915");
        payload.RootElement.GetProperty("text").GetString().Should().Contain("482915");
        payload.RootElement.GetProperty("category").GetString().Should().Be("transactional");
        handler.RequestBody.Should().NotContain("http");
    }

    [Fact]
    public async Task SendOtpAsync_preserves_bird_validation_details()
    {
        var handler = new CapturingBirdHandler(
            CreateJsonResponse(
                HttpStatusCode.UnprocessableEntity,
                """{"error":{"code":"E04001","message":"Sender address is not verified"}}"""));
        var sender = new BirdEmailSender(
            Options.Create(new BirdOptions
            {
                ApiKey = "bk_test-key",
                FromAddress = "signin@example.com",
                BaseUrl = "https://eu1.platform.bird.com/",
            }),
            new HttpClient(handler));
        EmailAddress.TryCreate("player@example.com", out var recipient).Should().BeTrue();

        var act = () => sender.SendOtpAsync(recipient!, "482915", DateTimeOffset.UtcNow);

        var exception = await act.Should().ThrowAsync<EmailDeliveryException>();
        exception.WithInnerException<HttpRequestException>()
            .Which.Message.Should().Contain("Sender address is not verified");
        exception.WithInnerException<HttpRequestException>()
            .Which.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    private static HttpResponseMessage CreateJsonResponse(HttpStatusCode statusCode, string json)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class CapturingBirdHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        public string? RequestUri { get; private set; }

        public string? AuthorizationScheme { get; private set; }

        public string? AuthorizationParameter { get; private set; }

        public string RequestBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri?.AbsoluteUri;
            AuthorizationScheme = request.Headers.Authorization?.Scheme;
            AuthorizationParameter = request.Headers.Authorization?.Parameter;
            if (request.Content is not null)
            {
                RequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return response;
        }
    }
}
