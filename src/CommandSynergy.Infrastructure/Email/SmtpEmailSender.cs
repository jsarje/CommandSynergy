using System.Globalization;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Domain.Accounts;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure.Email;

/// <summary>
/// Creates plain-text sign-in messages and sends them through the configured SMTP relay.
/// </summary>
public sealed class SmtpEmailSender(
    IOptions<SmtpOptions> options,
    ISmtpTransport transport) : IEmailSender
{
    private readonly SmtpOptions options = options.Value;

    /// <inheritdoc />
    public Task SendOtpAsync(
        EmailAddress recipient,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        var message = new SmtpEmailMessage(
            options.FromAddress,
            recipient.Value,
            "Your CommandSynergy sign-in code",
            $"Your sign-in code is {code}.{Environment.NewLine}{Environment.NewLine}" +
            $"It expires at {expiresAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)}. " +
            "If you did not request this code, you can ignore this email.");

        return transport.SendAsync(options, message, cancellationToken);
    }
}
