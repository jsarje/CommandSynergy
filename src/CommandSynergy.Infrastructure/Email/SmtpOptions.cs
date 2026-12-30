namespace CommandSynergy.Infrastructure.Email;

/// <summary>
/// Defines the SMTP relay and sender settings used for account email.
/// </summary>
/// <remarks>
/// Non-development environments must enable TLS, and SMTP credentials must be configured as a pair.
/// </remarks>
public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 587;

    public string FromAddress { get; set; } = string.Empty;

    public bool EnableSsl { get; set; } = true;

    public string? UserName { get; set; }

    public string? Password { get; set; }
}
