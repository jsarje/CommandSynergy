using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Domain.Accounts;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Application.Accounts;

/// <summary>
/// Creates and delivers short-lived sign-in challenges unless the address is throttled.
/// </summary>
public sealed class RequestEmailOtpService
{
    private readonly IAccountAuthenticationStore authenticationStore;
    private readonly IEmailSender emailSender;
    private readonly AccountAuthenticationOptions options;
    private readonly TimeProvider timeProvider;
    private readonly byte[] otpHashingKey;

    /// <summary>
    /// Creates a service that stores challenges and delivers accepted one-time codes.
    /// </summary>
    /// <param name="authenticationStore">The persistence port for OTP challenges.</param>
    /// <param name="emailSender">The email delivery port.</param>
    /// <param name="options">The validated OTP policy and hashing key.</param>
    /// <param name="timeProvider">The clock used for challenge timestamps.</param>
    public RequestEmailOtpService(
        IAccountAuthenticationStore authenticationStore,
        IEmailSender emailSender,
        IOptions<AccountAuthenticationOptions> options,
        TimeProvider timeProvider)
    {
        this.authenticationStore = authenticationStore;
        this.emailSender = emailSender;
        this.options = options.Value;
        this.timeProvider = timeProvider;
        otpHashingKey = Convert.FromBase64String(this.options.OtpHashingKey
            ?? throw new InvalidOperationException("AccountAuthentication:OtpHashingKey is required."));
    }

    /// <summary>
    /// Creates a challenge for a validated address and returns its pending or retry state.
    /// </summary>
    /// <param name="emailAddress">The normalized address that will receive the code.</param>
    /// <param name="cancellationToken">The token used to cancel persistence or delivery.</param>
    /// <returns>The generic public response for a created or throttled challenge.</returns>
    public async Task<RequestEmailOtpResponseContract> RequestAsync(
        EmailAddress emailAddress,
        CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var challengeId = Guid.NewGuid();
        var expiresAtUtc = now.AddMinutes(options.OtpLifetimeMinutes);
        var code = EmailOtpCodeGenerator.GenerateCode();
        var codeHash = EmailOtpCodeHasher.ComputeHash(otpHashingKey, challengeId, emailAddress, code);
        var result = await authenticationStore.CreateOtpChallengeAsync(
            challengeId,
            emailAddress,
            codeHash,
            now,
            expiresAtUtc,
            options.OtpMaxRequestsPerEmail,
            TimeSpan.FromMinutes(options.OtpRequestWindowMinutes),
            cancellationToken).ConfigureAwait(false);

        switch (result)
        {
            case OtpChallengeCreationResult.Created:
                try
                {
                    await emailSender.SendOtpAsync(emailAddress, code, expiresAtUtc, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (EmailDeliveryException)
                {
                    await authenticationStore.MarkOtpDeliveryFailedAsync(
                        challengeId,
                        timeProvider.GetUtcNow(),
                        cancellationToken).ConfigureAwait(false);
                }

                return new RequestEmailOtpResponseContract
                {
                    ChallengeId = challengeId,
                    ExpiresAtUtc = expiresAtUtc,
                    Status = EmailOtpRequestStatuses.PendingVerification,
                };
            case OtpChallengeCreationResult.Throttled throttled:
                return new RequestEmailOtpResponseContract
                {
                    RetryAfterUtc = throttled.RetryAfterUtc,
                    Status = EmailOtpRequestStatuses.Retry,
                };
            default:
                throw new InvalidOperationException($"Unexpected OTP challenge creation result: {result.GetType().Name}.");
        }
    }
}
