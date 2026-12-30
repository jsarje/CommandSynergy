using System.Security.Claims;
using System.Text.Encodings.Web;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Authentication;

internal sealed class AccountSessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IAccountAuthenticationStore authenticationStore,
    IOptions<AccountCookieOptions> cookieOptions,
    TimeProvider timeProvider)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "AccountSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var cookieName = cookieOptions.Value.Name;
        if (!Request.Cookies.TryGetValue(cookieName, out var cookieValue)
            || !Guid.TryParseExact(cookieValue, "N", out var sessionId))
        {
            return AuthenticateResult.NoResult();
        }

        var session = await authenticationStore.GetAccountSessionAsync(
            sessionId,
            timeProvider.GetUtcNow(),
            Context.RequestAborted).ConfigureAwait(false);
        if (session is null)
        {
            return AuthenticateResult.NoResult();
        }

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, session.Account.AccountId.ToString("D")),
            new Claim(ClaimTypes.Email, session.Account.Email),
        ],
            SchemeName);
        var principal = new ClaimsPrincipal(identity);
        Context.Features.Set(new AccountSessionFeature(session));

        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }
}

internal sealed record AccountSessionFeature(AccountSessionContract Session);
