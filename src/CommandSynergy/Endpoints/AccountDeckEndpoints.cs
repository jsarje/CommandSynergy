using CommandSynergy.Application.Accounts;
using CommandSynergy.Application.Contracts;
using CommandSynergy.Authentication;

namespace CommandSynergy.Endpoints;

/// <summary>
/// Maps authenticated account deck library endpoints.
/// </summary>
public static class AccountDeckEndpoints
{
    /// <summary>
    /// Registers account deck library read and mutation endpoints.
    /// </summary>
    public static IEndpointRouteBuilder MapAccountDeckEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var deckGroup = endpoints.MapGroup("/api/account/decks")
            .AddEndpointFilter<AccountRequestOriginFilter>()
            .RequireAuthorization();

        deckGroup.MapGet("/", async (
            HttpContext httpContext,
            AccountDeckService accountDeckService,
            CancellationToken cancellationToken) =>
        {
            var session = httpContext.Features.Get<AccountSessionFeature>()
                ?? throw new InvalidOperationException("The authenticated account session was not available.");
            var library = await accountDeckService.LoadAsync(
                session.Session.Account.AccountId,
                cancellationToken).ConfigureAwait(false);
            return Results.Ok(library);
        });

        deckGroup.MapPost("/mutations", async (
            AccountDeckMutationBatchRequestContract batch,
            HttpContext httpContext,
            AccountDeckService accountDeckService,
            CancellationToken cancellationToken) =>
        {
            var session = httpContext.Features.Get<AccountSessionFeature>()
                ?? throw new InvalidOperationException("The authenticated account session was not available.");

            try
            {
                var response = await accountDeckService.ApplyMutationsAsync(
                    session.Session.Account.AccountId,
                    batch,
                    cancellationToken).ConfigureAwait(false);
                return Results.Ok(response);
            }
            catch (AccountDeckMutationValidationException exception)
            {
                return Results.ValidationProblem(exception.Errors);
            }
            catch (AccountDeckMutationIdReuseException)
            {
                return Results.Problem(
                    title: "Mutation ID conflict",
                    detail: "A mutation ID cannot be reused for a different request.",
                    statusCode: StatusCodes.Status409Conflict);
            }
        });

        return endpoints;
    }
}
