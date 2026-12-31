using System.Security.Cryptography;
using CommandSynergy.Application.Configuration;
using CommandSynergy.Infrastructure.AccountStorage;
using CommandSynergy.Infrastructure.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Configuration;

/// <summary>
/// Registers and validates account authentication configuration for the web host.
/// </summary>
public static class AccountConfigurationExtensions
{
    public static IServiceCollection AddAccountConfiguration(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IValidateOptions<AccountAuthenticationOptions>, AccountAuthenticationOptionsValidator>();
        services.AddSingleton<IValidateOptions<AccountCookieOptions>, AccountCookieOptionsValidator>();
        services.AddSingleton<IValidateOptions<AccountStorageOptions>>(new AccountStorageOptionsValidator(!isDevelopment));
        services.AddSingleton<IValidateOptions<MailjetOptions>>(new MailjetOptionsValidator(!isDevelopment));

        services.AddOptions<AccountAuthenticationOptions>()
            .Bind(configuration.GetSection(AccountAuthenticationOptions.SectionName))
            .ValidateOnStart();

        if (isDevelopment)
        {
            services.PostConfigure<AccountAuthenticationOptions>(options =>
            {
                if (string.IsNullOrWhiteSpace(options.OtpHashingKey))
                {
                    options.OtpHashingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
                }
            });
        }

        services.AddOptions<AccountCookieOptions>()
            .Bind(configuration.GetSection(AccountCookieOptions.SectionName))
            .ValidateOnStart();
        services.AddOptions<AccountStorageOptions>().ValidateOnStart();
        services.AddOptions<MailjetOptions>()
            .Bind(configuration.GetSection(MailjetOptions.SectionName))
            .ValidateOnStart();

        return services;
    }
}
