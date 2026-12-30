namespace CommandSynergy.Infrastructure.Email;

/// <summary>
/// Sends plain-text messages through an SMTP relay.
/// </summary>
public interface ISmtpTransport
{
    /// <summary>
    /// Sends one message using the configured relay settings.
    /// </summary>
    /// <param name="options">The SMTP relay settings.</param>
    /// <param name="message">The message to deliver.</param>
    /// <param name="cancellationToken">The token used to cancel delivery.</param>
    Task SendAsync(
        SmtpOptions options,
        SmtpEmailMessage message,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Contains a plain-text email message for the SMTP transport.
/// </summary>
public sealed record SmtpEmailMessage(
    string FromAddress,
    string Recipient,
    string Subject,
    string Body);
