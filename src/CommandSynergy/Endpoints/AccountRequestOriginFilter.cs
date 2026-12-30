using CommandSynergy.Application.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Endpoints;

internal sealed class AccountRequestOriginFilter : IEndpointFilter
{
    private readonly Uri publicOrigin;

    public AccountRequestOriginFilter(IOptions<AccountAuthenticationOptions> options)
    {
        if (!Uri.TryCreate(options.Value.PublicOrigin, UriKind.Absolute, out var origin))
        {
            throw new InvalidOperationException("AccountAuthentication:PublicOrigin must be configured.");
        }

        publicOrigin = origin;
    }

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!request.IsHttps
            || (!IsSafeMethod(request.Method) && !HasAllowedOrigin(request)))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await next(context).ConfigureAwait(false);
    }

    private bool HasAllowedOrigin(HttpRequest request)
    {
        var values = request.Headers.Origin;
        if (values.Count != 1
            || !Uri.TryCreate(values[0], UriKind.Absolute, out var origin)
            || !IsOrigin(origin))
        {
            return false;
        }

        return string.Equals(
            origin.GetLeftPart(UriPartial.Authority),
            publicOrigin.GetLeftPart(UriPartial.Authority),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOrigin(Uri uri)
    {
        return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            && uri.AbsolutePath == "/"
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0
            && uri.UserInfo.Length == 0;
    }

    private static bool IsSafeMethod(string method)
    {
        return HttpMethods.IsGet(method)
            || HttpMethods.IsHead(method)
            || HttpMethods.IsOptions(method)
            || HttpMethods.IsTrace(method);
    }
}
