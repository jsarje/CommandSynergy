using CommandSynergy.Application.Contracts;

namespace CommandSynergy.Application.Accounts;

/// <summary>
/// Reports whether an OTP challenge was rejected or established an account session.
/// </summary>
public abstract record OtpChallengeVerificationResult
{
    private OtpChallengeVerificationResult()
    {
    }

    /// <summary>
    /// Indicates that verification failed without establishing a session.
    /// </summary>
    public sealed record Rejected : OtpChallengeVerificationResult;

    /// <summary>
    /// Indicates that verification created a session.
    /// </summary>
    /// <param name="SessionId">The opaque identifier to set only in the session cookie.</param>
    /// <param name="Session">The public account identity and session expiry.</param>
    public sealed record Authenticated(Guid SessionId, AccountSessionContract Session) : OtpChallengeVerificationResult;
}
