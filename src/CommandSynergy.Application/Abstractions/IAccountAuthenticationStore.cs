using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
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

    /// <summary>
    /// Records that delivery failed and prevents a pending challenge from being used.
    /// </summary>
    /// <param name="challengeId">The challenge whose delivery failed.</param>
    /// <param name="deliveryFailedAtUtc">The UTC time delivery failed.</param>
    /// <param name="cancellationToken">The token used to cancel persistence.</param>
    Task MarkOtpDeliveryFailedAsync(
        Guid challengeId,
        DateTimeOffset deliveryFailedAtUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies and consumes a challenge while creating its account and server-side session atomically.
    /// </summary>
    /// <param name="challengeId">The challenge identifier.</param>
    /// <param name="emailAddress">The normalized address submitted for verification.</param>
    /// <param name="candidateCodeHash">The keyed digest for the submitted code.</param>
    /// <param name="sessionId">The opaque identifier to persist for the session cookie.</param>
    /// <param name="nowUtc">The current UTC time used for challenge and session checks.</param>
    /// <param name="sessionExpiresAtUtc">The expiration time for a successful session.</param>
    /// <param name="maxAttempts">The maximum number of failed attempts for the challenge.</param>
    /// <param name="cancellationToken">The token used to cancel persistence.</param>
    /// <returns>Whether verification was rejected or created an authenticated session.</returns>
    Task<OtpChallengeVerificationResult> VerifyOtpAndCreateSessionAsync(
        Guid challengeId,
        EmailAddress emailAddress,
        byte[] candidateCodeHash,
        Guid sessionId,
        DateTimeOffset nowUtc,
        DateTimeOffset sessionExpiresAtUtc,
        int maxAttempts,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads an active account session for authentication.
    /// </summary>
    /// <param name="sessionId">The opaque server-side session identifier.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="cancellationToken">The token used to cancel persistence.</param>
    /// <returns>The account session when it is active, or <see langword="null"/> otherwise.</returns>
    Task<AccountSessionContract?> GetAccountSessionAsync(
        Guid sessionId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes an active server-side account session.
    /// </summary>
    /// <param name="sessionId">The opaque server-side session identifier.</param>
    /// <param name="revokedAtUtc">The UTC revocation time.</param>
    /// <param name="cancellationToken">The token used to cancel persistence.</param>
    /// <returns><see langword="true"/> when this call revoked the session.</returns>
    Task<bool> RevokeAccountSessionAsync(
        Guid sessionId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken = default);
}
