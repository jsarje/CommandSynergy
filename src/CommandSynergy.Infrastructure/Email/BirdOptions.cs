namespace CommandSynergy.Infrastructure.Email;

/// <summary>
/// Defines the Bird API settings used for account email.
/// </summary>
public sealed class BirdOptions
{
    public const string SectionName = "Bird";

    public string ApiKey { get; set; } = string.Empty;

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = "CommandSynergy";

    public string BaseUrl { get; set; } = "https://eu1.platform.bird.com/";
}
