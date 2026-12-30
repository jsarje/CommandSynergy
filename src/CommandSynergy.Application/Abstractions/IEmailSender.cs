using CommandSynergy.Domain.Accounts;

namespace CommandSynergy.Application.Abstractions;

/// <summary>
/// Delivers one-time sign-in codes with their expiration time.
/// </summary>
public interface IEmailSender
{
    /// <summary>
    /// Sends the provided code to the recipient.
    /// </summary>
    /// <param name="recipient">The normalized email address.</param>
    /// <param name="code">The one-time authentication code.</param>
    /// <param name="expiresAtUtc">When the code stops being valid.</param>
    /// <param name="cancellationToken">The token used to cancel delivery.</param>
    Task SendOtpAsync(
        EmailAddress recipient,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);
}
