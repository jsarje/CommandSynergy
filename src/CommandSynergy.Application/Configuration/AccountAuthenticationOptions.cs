namespace CommandSynergy.Application.Configuration;

/// <summary>
/// Defines the origin and server-side limits for email-based account authentication.
/// </summary>
/// <remarks>
/// <see cref="PublicOrigin"/> must be an HTTPS origin, and <see cref="OtpHashingKey"/> must contain 32 bytes encoded as base64.
/// </remarks>
public sealed class AccountAuthenticationOptions
{
    public const string SectionName = "AccountAuthentication";

    public string? PublicOrigin { get; set; }

    public string? OtpHashingKey { get; set; }

    public int OtpLifetimeMinutes { get; set; } = 10;

    public int OtpMaxAttempts { get; set; } = 5;

    public int OtpMaxRequestsPerEmail { get; set; } = 3;

    public int OtpRequestWindowMinutes { get; set; } = 15;

    public int SessionLifetimeDays { get; set; } = 14;
}
