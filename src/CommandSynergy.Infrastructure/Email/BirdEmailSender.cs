using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Domain.Accounts;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure.Email;

/// <summary>
/// Creates plain-text sign-in messages and sends them through the Bird email API.
/// </summary>
public sealed class BirdEmailSender(
    IOptions<BirdOptions> options,
    HttpClient httpClient) : IEmailSender
{
    private readonly BirdOptions options = options.Value;
    private readonly HttpClient httpClient = httpClient;

    /// <inheritdoc />
    public async Task SendOtpAsync(
        EmailAddress recipient,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.ApiKey)
            || string.IsNullOrWhiteSpace(options.FromAddress))
        {
            throw new EmailDeliveryException(
                new InvalidOperationException("Bird delivery is not configured."));
        }

        ConfigureHttpClient();

        var payload = new BirdSendRequest(
            new BirdEmailAddress(options.FromAddress, options.FromName),
            [recipient.Value],
            "Your CommandSynergy sign-in code",
            $"<p>Your sign-in code is <strong>{WebUtility.HtmlEncode(code)}</strong>.</p>" +
            $"<p>It expires at {WebUtility.HtmlEncode(expiresAtUtc.ToUniversalTime().ToString("O"))}. " +
            "If you did not request this code, you can ignore this email.</p>",
            $"Your sign-in code is {code}.{Environment.NewLine}{Environment.NewLine}" +
            $"It expires at {expiresAtUtc.ToUniversalTime():O}. " +
            "If you did not request this code, you can ignore this email.",
            "transactional");

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                "v1/email/messages",
                payload,
                cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new HttpRequestException(
                    $"Bird returned HTTP {(int)response.StatusCode} ({response.StatusCode}): {responseBody}",
                    null,
                    response.StatusCode);
            }
        }
        catch (EmailDeliveryException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EmailDeliveryException(new TimeoutException("The Bird request timed out."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException exception)
        {
            throw new EmailDeliveryException(exception);
        }
    }

    private void ConfigureHttpClient()
    {
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var baseAddress)
            || baseAddress.Scheme != Uri.UriSchemeHttps)
        {
            throw new EmailDeliveryException(
                new InvalidOperationException("Bird:BaseUrl must be an HTTPS URL."));
        }

        httpClient.BaseAddress = baseAddress;
        httpClient.Timeout = TimeSpan.FromSeconds(10);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", options.ApiKey);
        if (httpClient.DefaultRequestHeaders.Accept.Count == 0)
        {
            httpClient.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        }
    }
}

internal sealed record BirdSendRequest(
    [property: System.Text.Json.Serialization.JsonPropertyName("from")]
    BirdEmailAddress From,
    [property: System.Text.Json.Serialization.JsonPropertyName("to")]
    IReadOnlyList<string> To,
    [property: System.Text.Json.Serialization.JsonPropertyName("subject")]
    string Subject,
    [property: System.Text.Json.Serialization.JsonPropertyName("html")]
    string Html,
    [property: System.Text.Json.Serialization.JsonPropertyName("text")]
    string Text,
    [property: System.Text.Json.Serialization.JsonPropertyName("category")]
    string Category);

internal sealed record BirdEmailAddress(
    [property: System.Text.Json.Serialization.JsonPropertyName("email")]
    string Email,
    [property: System.Text.Json.Serialization.JsonPropertyName("name")]
    string Name);
