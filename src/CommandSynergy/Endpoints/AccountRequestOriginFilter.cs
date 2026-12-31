using CommandSynergy.Application.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using System.Net;

namespace CommandSynergy.Endpoints;

internal sealed class AccountRequestOriginFilter : IEndpointFilter
{
    private readonly Uri publicOrigin;
    private readonly bool isDevelopment;

    public AccountRequestOriginFilter(
        IOptions<AccountAuthenticationOptions> options,
        IHostEnvironment environment)
    {
        if (!Uri.TryCreate(options.Value.PublicOrigin, UriKind.Absolute, out var origin))
        {
            throw new InvalidOperationException("AccountAuthentication:PublicOrigin must be configured.");
        }

        publicOrigin = origin;
        isDevelopment = environment.IsDevelopment();
    }

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!request.IsHttps
            && !(isDevelopment
                && IsLoopbackHost(request.Host.Host)
                && (IsSafeMethod(request.Method) || HasDevelopmentSameOrigin(request))))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (!IsSafeMethod(request.Method)
            && !HasAllowedOrigin(request)
            && !(isDevelopment
                && !request.IsHttps
                && HasDevelopmentSameOrigin(request)))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await next(context).ConfigureAwait(false);
    }

    private static bool HasDevelopmentSameOrigin(HttpRequest request)
    {
        if (!IsLoopbackHost(request.Host.Host))
        {
            return false;
        }

        var values = request.Headers.Origin;
        if (values.Count != 1
            || !Uri.TryCreate(values[0], UriKind.Absolute, out var origin)
            || !IsOrigin(origin)
            || !string.Equals(origin.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(
            origin.GetLeftPart(UriPartial.Authority),
            $"{request.Scheme}://{request.Host}",
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLoopbackHost(string host)
    {
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address)
            && IPAddress.IsLoopback(address);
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
