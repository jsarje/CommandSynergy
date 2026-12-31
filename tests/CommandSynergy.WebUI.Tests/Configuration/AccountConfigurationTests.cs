using System.Text;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Configuration;
using CommandSynergy.Infrastructure.AccountStorage;
using CommandSynergy.Infrastructure.Email;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CommandSynergy.WebUI.Tests.Configuration;

public sealed class AccountConfigurationTests
{
    [Fact]
    public async Task Production_host_fails_when_required_account_settings_are_missing()
    {
        using var host = CreateHost(new Dictionary<string, string?>(), isDevelopment: false);

        var exception = await Assert.ThrowsAsync<AggregateException>(() => host.StartAsync());

        var failures = exception.Flatten().InnerExceptions
            .OfType<OptionsValidationException>()
            .SelectMany(validationException => validationException.Failures)
            .ToArray();

        failures.Should()
            .Contain(failure => failure.Contains("AccountAuthentication:PublicOrigin", StringComparison.Ordinal))
            .And.Contain(failure => failure.Contains("AccountAuthentication:OtpHashingKey", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Production_host_rejects_unsafe_account_settings()
    {
        var settings = CreateValidProductionSettings();
        settings["AccountAuthentication:Cookie:Secure"] = "false";

        using var host = CreateHost(settings, isDevelopment: false);

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());

        exception.Failures.Should().Contain(failure => failure.Contains("AccountAuthentication:Cookie:Secure", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("ConnectionStrings:Accounts", "Host=db.example.com;Database=commandsynergy;Username=app;Password=test;SSL Mode=Disable", "require TLS")]
    [InlineData("ConnectionStrings:Accounts", "Password=test;SSL Mode=Require", "include a host")]
    [InlineData("Mailjet:PublicApiKey", "", "Mailjet:PublicApiKey")]
    [InlineData("Mailjet:PrivateApiKey", "", "Mailjet:PrivateApiKey")]
    [InlineData("AccountAuthentication:OtpMaxAttempts", "0", "OtpMaxAttempts")]
    public async Task Production_host_rejects_invalid_transport_and_otp_limits(
        string setting,
        string value,
        string failureText)
    {
        var settings = CreateValidProductionSettings();
        settings[setting] = value;

        using var host = CreateHost(settings, isDevelopment: false);

        var exception = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());

        exception.Failures.Should().Contain(failure => failure.Contains(failureText, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Development_host_generates_otp_key_and_accepts_local_mailjet_settings()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Accounts"] = "Host=localhost;Port=5432;Database=commandsynergy;Username=commandsynergy;Password=commandsynergy;SSL Mode=Disable",
            ["AccountAuthentication:PublicOrigin"] = "https://localhost:7181",
            ["Mailjet:PublicApiKey"] = "",
            ["Mailjet:PrivateApiKey"] = "",
            ["Mailjet:FromAddress"] = "no-reply@commandsynergy.local",
            ["Mailjet:FromName"] = "CommandSynergy",
            ["Mailjet:BaseUrl"] = "https://api.mailjet.com/",
        };
        using var host = CreateHost(settings, isDevelopment: true);

        await host.StartAsync();

        var authentication = host.Services.GetRequiredService<IOptions<AccountAuthenticationOptions>>().Value;
        var cookie = host.Services.GetRequiredService<IOptions<AccountCookieOptions>>().Value;

        Convert.FromBase64String(authentication.OtpHashingKey!).Should().HaveCount(32);
        authentication.OtpLifetimeMinutes.Should().Be(10);
        cookie.Name.Should().Be("__Host-CommandSynergy.Session");
        cookie.Secure.Should().BeTrue();
        cookie.HttpOnly.Should().BeTrue();
        cookie.SameSite.Should().Be("Strict");

        await host.StopAsync();
    }

    private static IHost CreateHost(IDictionary<string, string?> settings, bool isDevelopment)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        return new HostBuilder()
            .ConfigureServices((_, services) =>
            {
                services.Configure<AccountStorageOptions>(options =>
                    options.ConnectionString = configuration.GetConnectionString("Accounts") ?? string.Empty);
                services.Configure<MailjetOptions>(configuration.GetSection(MailjetOptions.SectionName));
                services.AddAccountConfiguration(configuration, isDevelopment);
            })
            .Build();
    }

    private static Dictionary<string, string?> CreateValidProductionSettings()
    {
        var hashKey = Convert.ToBase64String(Encoding.UTF8.GetBytes("0123456789abcdef0123456789abcdef"));
        return new Dictionary<string, string?>
        {
            ["ConnectionStrings:Accounts"] = "Host=db.example.com;Database=commandsynergy;Username=app;Password=test;SSL Mode=Require",
            ["AccountAuthentication:PublicOrigin"] = "https://app.example.com",
            ["AccountAuthentication:OtpHashingKey"] = hashKey,
            ["AccountAuthentication:OtpLifetimeMinutes"] = "10",
            ["AccountAuthentication:OtpMaxAttempts"] = "5",
            ["AccountAuthentication:OtpMaxRequestsPerEmail"] = "3",
            ["AccountAuthentication:OtpRequestWindowMinutes"] = "15",
            ["AccountAuthentication:SessionLifetimeDays"] = "14",
            ["AccountAuthentication:Cookie:Name"] = "__Host-CommandSynergy.Session",
            ["AccountAuthentication:Cookie:Secure"] = "true",
            ["AccountAuthentication:Cookie:HttpOnly"] = "true",
            ["AccountAuthentication:Cookie:SameSite"] = "Strict",
            ["Mailjet:PublicApiKey"] = "public-api-key",
            ["Mailjet:PrivateApiKey"] = "private-api-key",
            ["Mailjet:FromAddress"] = "no-reply@example.com",
            ["Mailjet:FromName"] = "CommandSynergy",
            ["Mailjet:BaseUrl"] = "https://api.mailjet.com/",
        };
    }
}
