using Blazored.LocalStorage;
using CommandSynergy.Application;
using CommandSynergy.Application.Decks;
using CommandSynergy.AccountStorage;
using CommandSynergy.Authentication;
using CommandSynergy.Client.Services;
using CommandSynergy.Components;
using CommandSynergy.Components.Decks;
using CommandSynergy.Configuration;
using CommandSynergy.Endpoints;
using CommandSynergy.Infrastructure;
using MudBlazor.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Components.Authorization;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents()
    .AddInteractiveWebAssemblyComponents();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    
    // Clear default loopback restrictions so headers passed from Caddy inside Docker network are accepted
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services
    .AddCommandSynergyApplication(builder.Configuration)
    .AddCommandSynergyInfrastructure(builder.Configuration);
builder.Services.AddAccountConfiguration(builder.Configuration, builder.Environment.IsDevelopment());
builder.Services
    .AddAuthentication(AccountSessionAuthenticationHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, AccountSessionAuthenticationHandler>(
        AccountSessionAuthenticationHandler.SchemeName,
        _ => { });
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AccountRequestOriginFilter>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddMudServices();
builder.Services.AddBlazoredLocalStorage();
builder.Services.AddScoped(static serviceProvider =>
{
    // Use IHttpContextAccessor to derive the base URI so this works for both
    // Blazor Server components and plain HTTP API requests, where NavigationManager
    // (RemoteNavigationManager) may not yet be initialized.
    var httpContextAccessor = serviceProvider.GetRequiredService<IHttpContextAccessor>();
    var request = httpContextAccessor.HttpContext?.Request;
    var baseUri = request is not null
        ? $"{request.Scheme}://{request.Host}/"
        : "http://localhost/";
    return new HttpClient { BaseAddress = new Uri(baseUri) };
});
builder.Services.AddScoped<IDeckWorkspaceStateFactory, DeckWorkspaceStateFactory>();
builder.Services.AddScoped<ICardSearchIndexClient, CardSearchIndexClient>();
builder.Services.AddScoped<IDeckWorkspaceClient, DeckWorkspaceClient>();
builder.Services.AddScoped<DeckWorkspaceViewModel>();
builder.Services.AddScoped<ILocalStorageStringStore, StreamingLocalStorageStringStore>();
builder.Services.AddScoped<IImportedDeckLibrarySerializer, ImportedDeckLibrarySerializer>();
builder.Services.AddScoped<IImportedDeckLibraryStore, ImportedDeckLibraryStore>();
builder.Services.AddScoped<IImportedDeckLibraryState, ImportedDeckLibraryState>();
builder.Services.AddScoped<IAccountDeckApiClient, ServerAccountDeckApiClient>();
builder.Services.AddScoped<IAccountAuthenticationApiClient, BrowserAccountAuthenticationApiClient>();
builder.Services.AddScoped<IAccountDeckSyncStore, AccountDeckSyncStore>();
builder.Services.AddScoped<IAccountDeckSyncState, AccountDeckSyncState>();

var app = builder.Build();

var disableHttpsRedirect = builder.Configuration.GetValue<bool>("DisableHttpsRedirection");

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.    
    app.UseHsts();    
}
app.UseWhen(
    context => !context.Request.Path.StartsWithSegments("/api"),
    branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

app.UseForwardedHeaders();

if (!disableHttpsRedirect)
{
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(CommandSynergy.Client._Imports).Assembly);
app.MapCardSearchEndpoints();
app.MapDeckValidationEndpoints();
app.MapDeckAnalysisEndpoints();
app.MapDeckSuggestionEndpoints();
app.MapAccountAuthenticationEndpoints();
app.MapAccountDeckEndpoints();

app.Run();

public partial class Program;
