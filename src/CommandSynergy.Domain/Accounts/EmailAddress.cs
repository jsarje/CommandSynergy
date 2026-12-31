using System.Net.Mail;

namespace CommandSynergy.Domain.Accounts;

/// <summary>
/// Represents an email address normalized for account identity comparisons.
/// </summary>
public sealed record EmailAddress
{
    private EmailAddress(string value)
    {
        Value = value;
    }

    /// <summary>
    /// Gets the trimmed, lowercase email address.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Validates and normalizes a raw email address.
    /// </summary>
    /// <param name="value">The submitted email address.</param>
    /// <param name="emailAddress">The normalized email address when the input is valid.</param>
    /// <returns><see langword="true"/> when the input is a single valid email address.</returns>
    public static bool TryCreate(string? value, out EmailAddress? emailAddress)
    {
        emailAddress = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > 254)
        {
            return false;
        }

        try
        {
            var parsed = new MailAddress(trimmed);
            if (!string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            emailAddress = new EmailAddress(parsed.Address.ToLowerInvariant());
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
