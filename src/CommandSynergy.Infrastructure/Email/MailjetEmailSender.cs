using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CommandSynergy.Application.Abstractions;
using CommandSynergy.Domain.Accounts;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure.Email;

/// <summary>
/// Creates plain-text sign-in messages and sends them through the Mailjet Send API.
/// </summary>
public sealed class MailjetEmailSender(
    IOptions<MailjetOptions> options,
    HttpClient httpClient) : IEmailSender
{
    private readonly MailjetOptions options = options.Value;
    private readonly HttpClient httpClient = httpClient;

    /// <inheritdoc />
    public async Task SendOtpAsync(
        EmailAddress recipient,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.PublicApiKey)
            || string.IsNullOrWhiteSpace(options.PrivateApiKey)
            || string.IsNullOrWhiteSpace(options.FromAddress))
        {
            throw new EmailDeliveryException(
                new InvalidOperationException("Mailjet delivery is not configured."));
        }

        ConfigureHttpClient();

        var payload = new MailjetSendRequest(
            Messages:
            [
                new MailjetMessage(
                    new MailjetEmailAddress(options.FromAddress, options.FromName),
                    [new MailjetEmailAddress(recipient.Value)],
                    "Your CommandSynergy sign-in code",
                    $"Your sign-in code is {code}.{Environment.NewLine}{Environment.NewLine}" +
                    $"It expires at {expiresAtUtc.ToUniversalTime():O}. " +
                    "If you did not request this code, you can ignore this email."),
            ]);

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                "v3.1/send",
                payload,
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            var result = await response.Content.ReadFromJsonAsync<MailjetSendResponse>(
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (result?.Messages is null
                || result.Messages.Count == 0
                || result.Messages.Any(static message =>
                    !string.Equals(message.Status, "success", StringComparison.OrdinalIgnoreCase)))
            {
                throw new EmailDeliveryException(
                    new InvalidOperationException("Mailjet rejected the OTP delivery request."));
            }
        }
        catch (EmailDeliveryException)
        {
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new EmailDeliveryException(new TimeoutException("The Mailjet request timed out."));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is HttpRequestException
            or JsonException
            or NotSupportedException)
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
                new InvalidOperationException("Mailjet:BaseUrl must be an HTTPS URL."));
        }

        httpClient.BaseAddress = baseAddress;
        httpClient.Timeout = TimeSpan.FromSeconds(10);
        httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(
                Encoding.UTF8.GetBytes(
                    $"{options.PublicApiKey}:{options.PrivateApiKey}")));
        if (httpClient.DefaultRequestHeaders.Accept.Count == 0)
        {
            httpClient.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
        }
    }
}

internal sealed record MailjetSendRequest(
    [property: System.Text.Json.Serialization.JsonPropertyName("Messages")]
    IReadOnlyList<MailjetMessage> Messages);

internal sealed record MailjetMessage(
    [property: System.Text.Json.Serialization.JsonPropertyName("From")]
    MailjetEmailAddress From,
    [property: System.Text.Json.Serialization.JsonPropertyName("To")]
    IReadOnlyList<MailjetEmailAddress> To,
    [property: System.Text.Json.Serialization.JsonPropertyName("Subject")]
    string Subject,
    [property: System.Text.Json.Serialization.JsonPropertyName("TextPart")]
    string TextPart);

internal sealed record MailjetEmailAddress(
    [property: System.Text.Json.Serialization.JsonPropertyName("Email")]
    string Email,
    [property: System.Text.Json.Serialization.JsonPropertyName("Name")]
    string? Name = null);

internal sealed record MailjetSendResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("Messages")]
    IReadOnlyList<MailjetSendMessageResponse>? Messages);

internal sealed record MailjetSendMessageResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("Status")]
    string? Status);
