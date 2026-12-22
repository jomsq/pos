using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;
using UI.Services.Auth;
using UI.Services.Counter;

namespace UI;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the shared UI. Hosts register their Platform services (ITokenStore and ITerminalStore as singletons,
    /// IReceiptPrinter, IDocumentPrinter, IFileSaver, IHotkeyService, INetworkStatus, IHardwareStatus, IAppInfo, IPreferences) before calling this.
    /// </summary>
    public static IServiceCollection AddUi(this IServiceCollection services, string apiBaseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiBaseUrl);
        var baseUri = new Uri(apiBaseUrl.EndsWith('/') ? apiBaseUrl : apiBaseUrl + "/", UriKind.Absolute);

        services.AddLocalization();
        services.AddAuthorizationCore();
        services.AddCascadingAuthenticationState();

        services.AddSingleton<ApiHealth>();
        services.AddSingleton(sp => new ApiReconnector(sp.GetRequiredService<ApiHealth>(), sp.GetRequiredService<IHttpClientFactory>()));
        services.AddSingleton<TokenService>();
        services.AddTransient<AuthHandler>();
        services.AddTransient<TerminalKeyHandler>();

        services.AddHttpClient(ApiClients.Anonymous, c => c.BaseAddress = baseUri)
            .AddHttpMessageHandler<TerminalKeyHandler>();
        services.AddHttpClient(ApiClients.Default, c => c.BaseAddress = baseUri)
            .AddHttpMessageHandler<TerminalKeyHandler>()
            .AddHttpMessageHandler<AuthHandler>();

        AddClient<IAuthClient>(services, (http, health) => new AuthClient(http, health));
        AddClient<ITerminalClient>(services, (http, health) => new TerminalClient(http, health));
        AddClient<IApprovalClient>(services, (http, health) => new ApprovalClient(http, health));
        AddClient<ICatalogClient>(services, (http, health) => new CatalogClient(http, health));
        AddClient<IShiftClient>(services, (http, health) => new ShiftClient(http, health));
        AddClient<ISalesClient>(services, (http, health) => new SalesClient(http, health));
        AddClient<ISettingsClient>(services, (http, health) => new SettingsClient(http, health));
        AddClient<ISupplierClient>(services, (http, health) => new SupplierClient(http, health));
        AddClient<IPurchaseOrderClient>(services, (http, health) => new PurchaseOrderClient(http, health));
        AddClient<IInventoryClient>(services, (http, health) => new InventoryClient(http, health));
        AddClient<IReportClient>(services, (http, health) => new ReportClient(http, health));
        AddClient<IEServiceClient>(services, (http, health) => new EServiceClient(http, health));
        AddClient<ISyncClient>(services, (http, health) => new SyncClient(http, health));

        // Offline defaults: online-only (web and tests). The desktop host registers the real engine and a
        // capability that reflects its terminal before calling AddUi, so these TryAdds do not overwrite them.
        services.TryAddSingleton<IOfflineCapability, OnlineOnlyCapability>();
        services.TryAddSingleton<ISyncService, NoOpSyncService>();
        services.TryAddSingleton<IOfflineSession, NoOpOfflineSession>();
        // Note: IOfflineSales is deliberately not registered by default; components resolve it with
        // GetService<IOfflineSales>() and only use it when IOfflineCapability.IsOfflineCapable is true.

        services.AddScoped<PosAuthStateProvider>();
        services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<PosAuthStateProvider>());
        services.AddScoped<AuthSession>();
        services.AddScoped<AccessState>();
        services.AddScoped<InventoryState>();
        services.AddScoped<CounterSession>();
        services.AddScoped<CartState>();
        services.AddScoped<ThemeState>();
        services.AddScoped<StoreBrand>();
        services.AddScoped<ConnectionState>();
        services.AddScoped<ReceiptLayout>();
        services.AddScoped<ReceiptPrinting>();
        services.AddScoped<DocumentLayout>();

        return services;
    }

    private static void AddClient<T>(IServiceCollection services, Func<HttpClient, ApiHealth, T> create)
        where T : class =>
        services.AddScoped(sp => create(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(ApiClients.Default),
            sp.GetRequiredService<ApiHealth>()));
}
