namespace CommandSynergy.Configuration;

/// <summary>
/// Configures the authenticated account-session cookie.
/// </summary>
/// <remarks>
/// Validation requires a <c>__Host-</c> name, Secure and HttpOnly attributes, and SameSite Strict.
/// </remarks>
public sealed class AccountCookieOptions
{
    public const string SectionName = "AccountAuthentication:Cookie";

    public string Name { get; set; } = "__Host-CommandSynergy.Session";

    public bool Secure { get; set; } = true;

    public bool HttpOnly { get; set; } = true;

    public string SameSite { get; set; } = "Strict";
}
