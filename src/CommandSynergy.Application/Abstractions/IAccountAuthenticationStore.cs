using CommandSynergy.Application.Accounts;
using CommandSynergy.Domain.Accounts;

namespace CommandSynergy.Application.Abstractions;

/// <summary>
/// Persists OTP challenges with atomic per-address throttling and challenge replacement.
/// </summary>
public interface IAccountAuthenticationStore
{
    /// <summary>
    /// Stores a challenge or returns when the address may request another code.
    /// </summary>
    /// <param name="challengeId">The unique challenge identifier.</param>
    /// <param name="emailAddress">The normalized address associated with the challenge.</param>
    /// <param name="codeHash">The keyed digest used to verify the code.</param>
    /// <param name="createdAtUtc">The challenge creation time.</param>
    /// <param name="expiresAtUtc">The challenge expiration time.</param>
    /// <param name="maxRequestsPerEmail">The maximum requests within the request window.</param>
    /// <param name="requestWindow">The rolling request window.</param>
    /// <param name="cancellationToken">The token used to cancel persistence.</param>
    /// <returns>Whether the challenge was created or the next allowed request time.</returns>
    Task<OtpChallengeCreationResult> CreateOtpChallengeAsync(
        Guid challengeId,
        EmailAddress emailAddress,
        byte[] codeHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        int maxRequestsPerEmail,
        TimeSpan requestWindow,
        CancellationToken cancellationToken = default);
}
