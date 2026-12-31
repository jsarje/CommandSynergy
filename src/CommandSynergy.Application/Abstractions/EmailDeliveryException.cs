namespace CommandSynergy.Application.Abstractions;

/// <summary>
/// Indicates that the email delivery provider could not deliver a message.
/// </summary>
public sealed class EmailDeliveryException(Exception innerException)
    : Exception("Email delivery failed.", innerException);
