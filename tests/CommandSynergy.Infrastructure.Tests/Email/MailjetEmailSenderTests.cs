using System.Net;
using System.Text;
using System.Text.Json;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Domain.Accounts;
using CommandSynergy.Infrastructure.Email;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure.Tests.Email;

public sealed class MailjetEmailSenderTests
{
    [Fact]
    public async Task SendOtpAsync_posts_the_basic_auth_payload_to_mailjet()
    {
        var handler = new CapturingMailjetHandler(
            CreateJsonResponse(HttpStatusCode.OK,
            """
            {
              "Messages": [
                { "Status": "success" }
              ]
            }
            """));
        var options = new MailjetOptions
        {
            PublicApiKey = "public-key",
            PrivateApiKey = "private-key",
            FromAddress = "signin@example.com",
            FromName = "CommandSynergy",
            BaseUrl = "https://api.mailjet.com/",
        };
        var sender = new MailjetEmailSender(
            Options.Create(options),
            new HttpClient(handler));
        EmailAddress.TryCreate("Player@Example.com", out var recipient).Should().BeTrue();
        var expiresAtUtc = DateTimeOffset.Parse("2026-04-20T00:10:00Z");

        await sender.SendOtpAsync(recipient!, "482915", expiresAtUtc);

        handler.RequestUri.Should().Be("https://api.mailjet.com/v3.1/send");
        handler.AuthorizationScheme.Should().Be("Basic");
        handler.AuthorizationParameter.Should().Be(
            Convert.ToBase64String(Encoding.UTF8.GetBytes("public-key:private-key")));

        using var payload = JsonDocument.Parse(handler.RequestBody);
        var message = payload.RootElement.GetProperty("Messages")[0];
        message.GetProperty("From").GetProperty("Email").GetString().Should().Be("signin@example.com");
        message.GetProperty("From").GetProperty("Name").GetString().Should().Be("CommandSynergy");
        message.GetProperty("To")[0].GetProperty("Email").GetString().Should().Be("player@example.com");
        message.GetProperty("Subject").GetString().Should().Be("Your CommandSynergy sign-in code");
        message.GetProperty("TextPart").GetString().Should().Contain("482915");
        handler.RequestBody.Should().NotContain("http");
    }

    [Fact]
    public async Task SendOtpAsync_propagates_a_mailjet_delivery_failure()
    {
        var handler = new CapturingMailjetHandler(
            CreateJsonResponse(HttpStatusCode.OK,
            """
            {
              "Messages": [
                { "Status": "error" }
              ]
            }
            """));
        var sender = new MailjetEmailSender(
            Options.Create(new MailjetOptions
            {
                PublicApiKey = "public-key",
                PrivateApiKey = "private-key",
                FromAddress = "signin@example.com",
                BaseUrl = "https://api.mailjet.com/",
            }),
            new HttpClient(handler));
        EmailAddress.TryCreate("player@example.com", out var recipient).Should().BeTrue();

        var act = () => sender.SendOtpAsync(recipient!, "482915", DateTimeOffset.UtcNow);

        await act.Should().ThrowAsync<EmailDeliveryException>();
    }

    [Fact]
    public async Task SendOtpAsync_wraps_a_non_success_http_status()
    {
        var handler = new CapturingMailjetHandler(
            new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            });
        var sender = new MailjetEmailSender(
            Options.Create(new MailjetOptions
            {
                PublicApiKey = "public-key",
                PrivateApiKey = "private-key",
                FromAddress = "signin@example.com",
                BaseUrl = "https://api.mailjet.com/",
            }),
            new HttpClient(handler));
        EmailAddress.TryCreate("player@example.com", out var recipient).Should().BeTrue();

        var act = () => sender.SendOtpAsync(recipient!, "482915", DateTimeOffset.UtcNow);

        await act.Should().ThrowAsync<EmailDeliveryException>();
    }

    private static HttpResponseMessage CreateJsonResponse(HttpStatusCode statusCode, string json)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
    }

    private sealed class CapturingMailjetHandler(HttpResponseMessage response) : HttpMessageHandler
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
