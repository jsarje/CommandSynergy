using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Domain.Accounts;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Application.Accounts;

/// <summary>
/// Verifies an email OTP and requests atomic account-session issuance.
/// </summary>
public sealed class VerifyEmailOtpService
{
    private readonly IAccountAuthenticationStore authenticationStore;
    private readonly AccountAuthenticationOptions options;
    private readonly TimeProvider timeProvider;
    private readonly byte[] otpHashingKey;

    /// <summary>
    /// Creates a verifier using the configured OTP and session policy.
    /// </summary>
    /// <param name="authenticationStore">The persistence port for challenges and sessions.</param>
    /// <param name="options">The validated OTP hashing and session settings.</param>
    /// <param name="timeProvider">The clock used for verification and session timestamps.</param>
    public VerifyEmailOtpService(
        IAccountAuthenticationStore authenticationStore,
        IOptions<AccountAuthenticationOptions> options,
        TimeProvider timeProvider)
    {
        this.authenticationStore = authenticationStore;
        this.options = options.Value;
        this.timeProvider = timeProvider;
        otpHashingKey = Convert.FromBase64String(this.options.OtpHashingKey
            ?? throw new InvalidOperationException("AccountAuthentication:OtpHashingKey is required."));
    }

    /// <summary>
    /// Verifies the submitted code and returns a generic rejection or the authenticated session.
    /// </summary>
    /// <param name="challengeId">The challenge identifier.</param>
    /// <param name="emailAddress">The normalized email address associated with the challenge.</param>
    /// <param name="code">The submitted one-time code.</param>
    /// <param name="cancellationToken">The token used to cancel verification.</param>
    /// <returns>The verification result, including a cookie credential only on success.</returns>
    public async Task<OtpChallengeVerificationResult> VerifyAsync(
        Guid challengeId,
        EmailAddress emailAddress,
        string code,
        CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var sessionId = Guid.NewGuid();
        var sessionExpiresAtUtc = nowUtc.AddDays(options.SessionLifetimeDays);
        var candidateCodeHash = EmailOtpCodeHasher.ComputeHash(otpHashingKey, challengeId, emailAddress, code);

        return await authenticationStore.VerifyOtpAndCreateSessionAsync(
            challengeId,
            emailAddress,
            candidateCodeHash,
            sessionId,
            nowUtc,
            sessionExpiresAtUtc,
            options.OtpMaxAttempts,
            cancellationToken).ConfigureAwait(false);
    }
}
