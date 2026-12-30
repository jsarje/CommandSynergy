using System.Net.Mail;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Infrastructure.AccountStorage;
using CommandSynergy.Infrastructure.Email;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CommandSynergy.Configuration;

internal sealed class AccountAuthenticationOptionsValidator : IValidateOptions<AccountAuthenticationOptions>
{
    public ValidateOptionsResult Validate(string? name, AccountAuthenticationOptions options)
    {
        var failures = new List<string>();

        if (!Uri.TryCreate(options.PublicOrigin, UriKind.Absolute, out var origin)
            || origin.Scheme != Uri.UriSchemeHttps
            || origin.AbsolutePath != "/"
            || origin.Query.Length != 0
            || origin.Fragment.Length != 0
            || origin.UserInfo.Length != 0)
        {
            failures.Add("AccountAuthentication:PublicOrigin must be an HTTPS origin without a path, query, or fragment.");
        }

        if (!HasValidOtpHashingKey(options.OtpHashingKey))
        {
            failures.Add("AccountAuthentication:OtpHashingKey must be base64-encoded key material of exactly 32 bytes.");
        }

        if (options.OtpLifetimeMinutes is < 1 or > 30)
        {
            failures.Add("AccountAuthentication:OtpLifetimeMinutes must be between 1 and 30.");
        }

        if (options.OtpMaxAttempts is < 1 or > 10)
        {
            failures.Add("AccountAuthentication:OtpMaxAttempts must be between 1 and 10.");
        }

        if (options.OtpMaxRequestsPerEmail is < 1 or > 10)
        {
            failures.Add("AccountAuthentication:OtpMaxRequestsPerEmail must be between 1 and 10.");
        }

        if (options.OtpRequestWindowMinutes is < 1 or > 60)
        {
            failures.Add("AccountAuthentication:OtpRequestWindowMinutes must be between 1 and 60.");
        }

        if (options.SessionLifetimeDays is < 1 or > 30)
        {
            failures.Add("AccountAuthentication:SessionLifetimeDays must be between 1 and 30.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static bool HasValidOtpHashingKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            return Convert.FromBase64String(value).Length == 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

internal sealed class AccountCookieOptionsValidator : IValidateOptions<AccountCookieOptions>
{
    public ValidateOptionsResult Validate(string? name, AccountCookieOptions options)
    {
        var failures = new List<string>();

        if (!options.Name.StartsWith("__Host-", StringComparison.Ordinal)
            || options.Name.Any(static character =>
                !(char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-.^_`|~".Contains(character))))
        {
            failures.Add("AccountAuthentication:Cookie:Name must be a valid __Host- cookie name.");
        }

        if (!options.Secure)
        {
            failures.Add("AccountAuthentication:Cookie:Secure must be true.");
        }

        if (!options.HttpOnly)
        {
            failures.Add("AccountAuthentication:Cookie:HttpOnly must be true.");
        }

        if (!string.Equals(options.SameSite, "Strict", StringComparison.OrdinalIgnoreCase))
        {
            failures.Add("AccountAuthentication:Cookie:SameSite must be Strict.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}

internal sealed class AccountStorageOptionsValidator(bool requireSsl) : IValidateOptions<AccountStorageOptions>
{
    public ValidateOptionsResult Validate(string? name, AccountStorageOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return ValidateOptionsResult.Fail("ConnectionStrings:Accounts is required.");
        }

        NpgsqlConnectionStringBuilder connection;
        try
        {
            connection = new NpgsqlConnectionStringBuilder(options.ConnectionString);
        }
        catch (ArgumentException)
        {
            return ValidateOptionsResult.Fail("ConnectionStrings:Accounts is not a valid PostgreSQL connection string.");
        }

        var failures = new List<string>();
        if (!connection.ContainsKey("Host") || string.IsNullOrWhiteSpace(connection.Host))
        {
            failures.Add("ConnectionStrings:Accounts must include a host.");
        }

        if (!connection.ContainsKey("Database") || string.IsNullOrWhiteSpace(connection.Database))
        {
            failures.Add("ConnectionStrings:Accounts must include a database.");
        }

        if (!connection.ContainsKey("Username") || string.IsNullOrWhiteSpace(connection.Username))
        {
            failures.Add("ConnectionStrings:Accounts must include a username.");
        }

        if (requireSsl && connection.SslMode is not (SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull))
        {
            failures.Add("ConnectionStrings:Accounts must require TLS outside Development.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

}

internal sealed class SmtpOptionsValidator(bool requireSsl) : IValidateOptions<SmtpOptions>
{
    public ValidateOptionsResult Validate(string? name, SmtpOptions options)
    {
        var failures = new List<string>();

        if (Uri.CheckHostName(options.Host) == UriHostNameType.Unknown)
        {
            failures.Add("Smtp:Host must be a valid DNS name or IP address.");
        }

        if (options.Port is < 1 or > 65535)
        {
            failures.Add("Smtp:Port must be between 1 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(options.FromAddress))
        {
            failures.Add("Smtp:FromAddress must be a valid email address.");
        }
        else
        {
            try
            {
                var fromAddress = new MailAddress(options.FromAddress);
                if (!string.Equals(fromAddress.Address, options.FromAddress, StringComparison.OrdinalIgnoreCase))
                {
                    failures.Add("Smtp:FromAddress must contain a single email address without a display name.");
                }
            }
            catch (FormatException)
            {
                failures.Add("Smtp:FromAddress must be a valid email address.");
            }
        }

        if (requireSsl && !options.EnableSsl)
        {
            failures.Add("Smtp:EnableSsl must be true outside Development.");
        }

        if (string.IsNullOrWhiteSpace(options.UserName) != string.IsNullOrWhiteSpace(options.Password))
        {
            failures.Add("Smtp:UserName and Smtp:Password must either both be configured or both be empty.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
