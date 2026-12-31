using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Authentication;
using CommandSynergy.Configuration;
using CommandSynergy.Domain.Accounts;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Endpoints;

/// <summary>
/// Maps passwordless account-authentication endpoints.
/// </summary>
public static class AccountAuthenticationEndpoints
{
    /// <summary>
    /// Registers email OTP, session, and sign-out endpoints.
    /// </summary>
    public static IEndpointRouteBuilder MapAccountAuthenticationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var authGroup = endpoints.MapGroup("/api/auth")
            .AddEndpointFilter<AccountRequestOriginFilter>();

        authGroup.MapPost("/email-otp/request", async (
            RequestEmailOtpRequestContract request,
            RequestEmailOtpService requestService,
            CancellationToken cancellationToken) =>
        {
            if (!EmailAddress.TryCreate(request.Email, out var emailAddress))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    [nameof(request.Email)] = ["Enter a valid email address."],
                });
            }

            var response = await requestService.RequestAsync(emailAddress!, cancellationToken).ConfigureAwait(false);
            return Results.Ok(response);
        });

        authGroup.MapPost("/email-otp/verify", async (
            VerifyEmailOtpRequestContract request,
            VerifyEmailOtpService verificationService,
            IOptions<AccountCookieOptions> cookieOptions,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!EmailAddress.TryCreate(request.Email, out var emailAddress))
            {
                return Results.Unauthorized();
            }

            var result = await verificationService.VerifyAsync(
                request.ChallengeId,
                emailAddress!,
                request.Code,
                cancellationToken).ConfigureAwait(false);

            if (result is not OtpChallengeVerificationResult.Authenticated authenticated)
            {
                return Results.Unauthorized();
            }

            var options = cookieOptions.Value;
            httpContext.Response.Cookies.Append(
                options.Name,
                authenticated.SessionId.ToString("N"),
                new CookieOptions
                {
                    Path = "/",
                    HttpOnly = options.HttpOnly,
                    Secure = options.Secure,
                    SameSite = Enum.Parse<SameSiteMode>(options.SameSite, ignoreCase: true),
                    Expires = authenticated.Session.ExpiresAtUtc,
                });

            return Results.Ok(authenticated.Session);
        });

        authGroup.MapGet("/session", (HttpContext httpContext) =>
        {
            var session = httpContext.Features.Get<AccountSessionFeature>()
                ?? throw new InvalidOperationException("The authenticated account session was not available.");
            return Results.Ok(session.Session);
        }).RequireAuthorization();

        authGroup.MapPost("/sign-out", async (
            HttpContext httpContext,
            IAccountAuthenticationStore authenticationStore,
            IOptions<AccountCookieOptions> cookieOptions,
            TimeProvider timeProvider,
            CancellationToken cancellationToken) =>
        {
            var options = cookieOptions.Value;
            if (httpContext.Request.Cookies.TryGetValue(options.Name, out var cookieValue)
                && Guid.TryParseExact(cookieValue, "N", out var sessionId))
            {
                await authenticationStore.RevokeAccountSessionAsync(
                    sessionId,
                    timeProvider.GetUtcNow(),
                    cancellationToken).ConfigureAwait(false);
            }

            httpContext.Response.Cookies.Delete(
                options.Name,
                new CookieOptions
                {
                    Path = "/",
                    HttpOnly = options.HttpOnly,
                    Secure = options.Secure,
                    SameSite = Enum.Parse<SameSiteMode>(options.SameSite, ignoreCase: true),
                });

            return Results.Ok(new AccountSignOutResponseContract
            {
                ClearAccountScopedCache = true,
                PreserveLocalDeckLibrary = true,
                PreserveUnsentMutations = true,
            });
        });

        return endpoints;
    }
}
