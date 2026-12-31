namespace CommandSynergy.Infrastructure.Email;

/// <summary>
/// Defines the Mailjet API settings used for account email.
/// </summary>
public sealed class MailjetOptions
{
    public const string SectionName = "Mailjet";

    public string PublicApiKey { get; set; } = string.Empty;

    public string PrivateApiKey { get; set; } = string.Empty;

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "CommandSynergy";

    public string BaseUrl { get; set; } = "https://api.mailjet.com/";
}
