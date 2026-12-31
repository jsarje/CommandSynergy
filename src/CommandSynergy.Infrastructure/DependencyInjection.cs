using CommandSynergy.Application.Abstractions;
using CommandSynergy.Application.Analysis;
using CommandSynergy.Application.Cards;
using CommandSynergy.Application.Decks;
using CommandSynergy.Infrastructure.Analysis;
using CommandSynergy.Infrastructure.CardMetadata;
using CommandSynergy.Infrastructure.CommanderSpellbook;
using CommandSynergy.Infrastructure.Edhrec;
using CommandSynergy.Infrastructure.Email;
using CommandSynergy.Infrastructure.Observability;
using CommandSynergy.Infrastructure.Scryfall;
using CommandSynergy.Infrastructure.AccountStorage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CommandSynergy.Infrastructure;

/// <summary>
/// Registers infrastructure-layer integrations and adapters.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Adds infrastructure-layer services, typed clients, and metadata adapters.
    /// </summary>
    public static IServiceCollection AddCommandSynergyInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddDistributedMemoryCache();
        services.AddOptions<AccountStorageOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString("Accounts") ?? string.Empty);
        services.AddOptions<MailjetOptions>()
            .Bind(configuration.GetSection(MailjetOptions.SectionName));
        services
            .AddHttpClient<IEmailSender, MailjetEmailSender>(client =>
            {
                var baseUrl = configuration[$"{MailjetOptions.SectionName}:BaseUrl"]
                    ?? "https://api.mailjet.com/";
                client.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(10);
                client.DefaultRequestHeaders.Accept.Add(
                    new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            })
            .AddStandardResilienceHandler();
        services.AddDbContextFactory<AccountStorageDbContext>((serviceProvider, options) =>
            options.UseNpgsql(serviceProvider.GetRequiredService<IOptions<AccountStorageOptions>>().Value.ConnectionString));
        services.AddScoped<IAccountAuthenticationStore, EfAccountAuthenticationStore>();
        services.AddScoped<IAccountDeckStore, EfAccountDeckStore>();
        services.AddScryfallClient(configuration);
        services.AddEdhrecClient(configuration);
        services.AddCommanderSpellbookClient(configuration);
        services.AddSingleton<IParquetCardMetadataStore, ParquetCardMetadataStore>();
        services.AddSingleton<ISearchIndexSnapshotBuilder, SearchIndexSnapshotBuilder>();
        services.AddSingleton<IScryfallCardMapper, ScryfallCardMapper>();
        services.AddScoped<ICardMetadataBulkImportService, CardMetadataBulkImportService>();
        services.AddSingleton<IDeckAnalysisCache, DeckAnalysisCache>();
        services.AddSingleton<IAnalysisTelemetry, AnalysisTelemetry>();
        services.AddScoped<ICardSearchCoreService, CardSearchService>();
        services.AddScoped<IDeckValidationCoreService, DeckValidationService>();
        services.AddScoped<IDeckAnalysisCoreService, DeckAnalysisService>();
        services.AddScoped<ICommanderSpellbookClient, CommanderSpellbookClient>();
        services.AddScoped<IEdhrecClient, EdhrecClient>();
        services.AddScoped<ICardCatalogGateway, CardMetadataQueryService>();
        services.AddScoped<ICardSearchService>(serviceProvider => new CardSearchLoggingDecorator(
            serviceProvider.GetRequiredService<ICardSearchCoreService>(),
            serviceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<CardSearchLoggingDecorator>>()));
        services.AddScoped<IDeckValidationService>(serviceProvider => new DeckValidationLoggingDecorator(
            serviceProvider.GetRequiredService<IDeckValidationCoreService>(),
            serviceProvider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<DeckValidationLoggingDecorator>>()));
        services.AddScoped<IDeckAnalysisService>(serviceProvider => new CachedDeckAnalysisService(
            serviceProvider.GetRequiredService<IDeckAnalysisCoreService>(),
            serviceProvider.GetRequiredService<IDeckAnalysisCache>(),
            serviceProvider.GetRequiredService<ICardCatalogGateway>(),
            serviceProvider.GetRequiredService<IAnalysisTelemetry>()));

        return services;
    }
}
