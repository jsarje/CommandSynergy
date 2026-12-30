using CommandSynergy.Application.Abstractions;
using CommandSynergy.Domain.Accounts;
using CommandSynergy.Infrastructure.Email;
using FluentAssertions;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure.Tests.Email;

public sealed class SmtpEmailSenderTests
{
    [Fact]
    public async Task SendOtpAsync_builds_a_plain_text_code_message_for_the_configured_relay()
    {
        var transport = new CapturingSmtpTransport();
        var options = new SmtpOptions
        {
            Host = "smtp.example.com",
            Port = 587,
            FromAddress = "signin@example.com",
            EnableSsl = true,
            UserName = "relay-user",
            Password = "relay-password",
        };
        var sender = new SmtpEmailSender(Options.Create(options), transport);
        EmailAddress.TryCreate("Player@Example.com", out var recipient).Should().BeTrue();
        var expiresAtUtc = DateTimeOffset.Parse("2026-04-20T00:10:00Z");

        await sender.SendOtpAsync(recipient!, "482915", expiresAtUtc);

        transport.Options.Should().BeSameAs(options);
        transport.Message.Should().Be(new SmtpEmailMessage(
            "signin@example.com",
            "player@example.com",
            "Your CommandSynergy sign-in code",
            $"Your sign-in code is 482915.{Environment.NewLine}{Environment.NewLine}" +
            "It expires at 2026-04-20T00:10:00.0000000+00:00. If you did not request this code, you can ignore this email."));
        transport.Message!.Body.Should().NotContain("http");
    }

    [Fact]
    public async Task SendOtpAsync_propagates_a_transport_delivery_failure()
    {
        var failure = new EmailDeliveryException(new IOException("SMTP relay refused the message."));
        var sender = new SmtpEmailSender(
            Options.Create(new SmtpOptions()),
            new FailingSmtpTransport(failure));
        EmailAddress.TryCreate("player@example.com", out var recipient).Should().BeTrue();

        var act = () => sender.SendOtpAsync(recipient!, "482915", DateTimeOffset.UtcNow);

        await act.Should().ThrowAsync<EmailDeliveryException>();
    }

    private sealed class CapturingSmtpTransport : ISmtpTransport
    {
        public SmtpOptions? Options { get; private set; }

        public SmtpEmailMessage? Message { get; private set; }

        public Task SendAsync(
            SmtpOptions options,
            SmtpEmailMessage message,
            CancellationToken cancellationToken = default)
        {
            Options = options;
            Message = message;
            return Task.CompletedTask;
        }
    }

    private sealed class FailingSmtpTransport(EmailDeliveryException failure) : ISmtpTransport
    {
        public Task SendAsync(
            SmtpOptions options,
            SmtpEmailMessage message,
            CancellationToken cancellationToken = default)
        {
            return Task.FromException(failure);
        }
    }
}
