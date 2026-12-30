using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Configuration;
using CommandSynergy.Domain.Accounts;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Endpoints;

/// <summary>
/// Maps passwordless account-authentication endpoints.
/// </summary>
public static class AccountAuthenticationEndpoints
{
    /// <summary>
    /// Registers email OTP request and verification endpoints.
    /// </summary>
    public static IEndpointRouteBuilder MapAccountAuthenticationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/email-otp/request", async (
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

        endpoints.MapPost("/api/auth/email-otp/verify", async (
            VerifyEmailOtpRequestContract request,
            VerifyEmailOtpService verificationService,
            IOptions<AccountCookieOptions> cookieOptions,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            if (!EmailAddress.TryCreate(request.Email, out var emailAddress))
            {
                return Unauthorized(httpContext);
            }

            var result = await verificationService.VerifyAsync(
                request.ChallengeId,
                emailAddress!,
                request.Code,
                cancellationToken).ConfigureAwait(false);

            if (result is not OtpChallengeVerificationResult.Authenticated authenticated)
            {
                return Unauthorized(httpContext);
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

        return endpoints;
    }

    private static IResult Unauthorized(HttpContext httpContext)
    {
        var statusCodePages = httpContext.Features.Get<IStatusCodePagesFeature>();
        if (statusCodePages is not null)
        {
            statusCodePages.Enabled = false;
        }

        return Results.Unauthorized();
    }
}
