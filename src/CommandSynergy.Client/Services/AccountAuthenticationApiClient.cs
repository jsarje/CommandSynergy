using System.Text.Json;
using CommandSynergy.Application.Contracts;
using Microsoft.JSInterop;

namespace CommandSynergy.Client.Services;

/// <summary>
/// Calls the same-origin passwordless authentication endpoints from the browser.
/// </summary>
public interface IAccountAuthenticationApiClient
{
    /// <summary>
    /// Loads the current account session, or returns null when the browser is signed out.
    /// </summary>
    Task<AccountSessionContract?> GetCurrentSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Requests a one-time email sign-in code.
    /// </summary>
    Task<RequestEmailOtpResponseContract> RequestEmailOtpAsync(
        string email,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies an email sign-in challenge and returns the new account session.
    /// </summary>
    Task<AccountSessionContract> VerifyEmailOtpAsync(
        Guid challengeId,
        string email,
        string code,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Revokes the current account session and returns browser recovery instructions.
    /// </summary>
    Task<AccountSignOutResponseContract> SignOutAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Describes an expected failure returned by the browser authentication boundary.
/// </summary>
public enum AccountAuthenticationFailure
{
    InvalidEmail,
    InvalidCode,
    RateLimited,
    ServiceUnavailable,
    InvalidResponse,
}

/// <summary>
/// Reports an authentication request failure without exposing server response details.
/// </summary>
public sealed class AccountAuthenticationApiException : Exception
{
    /// <summary>
    /// Creates an authentication failure with its user-safe classification.
    /// </summary>
    public AccountAuthenticationApiException(
        AccountAuthenticationFailure failure,
        Exception? innerException = null)
        : base("The account authentication request could not be completed.", innerException)
    {
        Failure = failure;
    }

    /// <summary>
    /// Gets the user-safe failure classification.
    /// </summary>
    public AccountAuthenticationFailure Failure { get; }
}

/// <summary>
/// Uses same-origin browser fetch so authentication cookies are set in the user's browser.
/// </summary>
public sealed class BrowserAccountAuthenticationApiClient(IJSRuntime jsRuntime) : IAccountAuthenticationApiClient
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    /// <inheritdoc />
    public async Task<AccountSessionContract?> GetCurrentSessionAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendAsync("GET", "/api/auth/session", null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == 401)
        {
            return null;
        }

        EnsureSuccess(response.StatusCode);
        return Deserialize<AccountSessionContract>(response.Body);
    }

    /// <inheritdoc />
    public async Task<RequestEmailOtpResponseContract> RequestEmailOtpAsync(
        string email,
        CancellationToken cancellationToken = default)
    {
        var request = new RequestEmailOtpRequestContract { Email = email };
        var response = await SendAsync("POST", "/api/auth/email-otp/request", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == 400)
        {
            throw new AccountAuthenticationApiException(AccountAuthenticationFailure.InvalidEmail);
        }

        EnsureSuccess(response.StatusCode);
        return Deserialize<RequestEmailOtpResponseContract>(response.Body);
    }

    /// <inheritdoc />
    public async Task<AccountSessionContract> VerifyEmailOtpAsync(
        Guid challengeId,
        string email,
        string code,
        CancellationToken cancellationToken = default)
    {
        var request = new VerifyEmailOtpRequestContract
        {
            ChallengeId = challengeId,
            Email = email,
            Code = code,
        };
        var response = await SendAsync("POST", "/api/auth/email-otp/verify", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is 400 or 401)
        {
            throw new AccountAuthenticationApiException(AccountAuthenticationFailure.InvalidCode);
        }

        EnsureSuccess(response.StatusCode);
        return Deserialize<AccountSessionContract>(response.Body);
    }

    /// <inheritdoc />
    public async Task<AccountSignOutResponseContract> SignOutAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendAsync("POST", "/api/auth/sign-out", null, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response.StatusCode);
        return Deserialize<AccountSignOutResponseContract>(response.Body);
    }

    private async Task<BrowserResponse> SendAsync(
        string method,
        string path,
        object? request,
        CancellationToken cancellationToken)
    {
        var body = request is null ? null : JsonSerializer.Serialize(request, SerializerOptions);
        try
        {
            return await jsRuntime.InvokeAsync<BrowserResponse>(
                "commandSynergyAccountAuth.request",
                cancellationToken,
                method,
                path,
                body).ConfigureAwait(false);
        }
        catch (JSException exception)
        {
            throw new AccountAuthenticationApiException(
                AccountAuthenticationFailure.ServiceUnavailable,
                exception);
        }
    }

    private static TResponse Deserialize<TResponse>(string body)
    {
        try
        {
            return JsonSerializer.Deserialize<TResponse>(body, SerializerOptions)
                ?? throw new JsonException("The authentication endpoint returned an empty JSON response.");
        }
        catch (JsonException exception)
        {
            throw new AccountAuthenticationApiException(
                AccountAuthenticationFailure.InvalidResponse,
                exception);
        }
    }

    private static void EnsureSuccess(int statusCode)
    {
        if (statusCode is >= 200 and < 300)
        {
            return;
        }

        var failure = statusCode switch
        {
            429 => AccountAuthenticationFailure.RateLimited,
            _ => AccountAuthenticationFailure.ServiceUnavailable,
        };
        throw new AccountAuthenticationApiException(failure);
    }

    private sealed record BrowserResponse(int StatusCode, string Body);
}
