namespace CommandSynergy.Application.Accounts;

/// <summary>
/// Reports whether an OTP challenge was stored or its request was throttled.
/// </summary>
public abstract record OtpChallengeCreationResult
{
    private OtpChallengeCreationResult()
    {
    }

    /// <summary>
    /// Indicates that the challenge was stored and can be delivered.
    /// </summary>
    public sealed record Created : OtpChallengeCreationResult;

    /// <summary>
    /// Indicates that the request limit was reached.
    /// </summary>
    /// <param name="RetryAfterUtc">The earliest time the address may request another code.</param>
    public sealed record Throttled(DateTimeOffset RetryAfterUtc) : OtpChallengeCreationResult;
}
