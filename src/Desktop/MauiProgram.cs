using Contracts.Sync;
using Desktop.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.Storage;
using Offline;
using UI;
using UI.Platform;
using UI.Services.Api;
using UI.Services.Auth;
using IAppInfo = UI.Platform.IAppInfo;
using IPreferences = UI.Platform.IPreferences;

namespace Desktop;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        // Embedded config: appsettings.json (Release, HTTPS) overridden by appsettings.Development.json in Debug.
        AddEmbeddedJson(builder, "Desktop.appsettings.json");
#if WINDOWS
        // Windows counters talk to the API running in Docker on the same PC (http://localhost:5000).
        AddEmbeddedJson(builder, "Desktop.appsettings.Windows.json");
#endif
#if DEBUG
        AddEmbeddedJson(builder, "Desktop.appsettings.Development.json");
#endif
        var apiUrl = builder.Configuration["ApiUrl"];
        if (string.IsNullOrWhiteSpace(apiUrl))
        {
            throw new InvalidOperationException("ApiUrl is missing from the embedded appsettings.json.");
        }

        builder.Services.AddMauiBlazorWebView();

        // In Release too: an installed counter has no other record of why it failed. Warnings and errors from
        // everything (Blazor logs a component crash here), plus this app's own Information entries.
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddFilter("Desktop", LogLevel.Information);
        builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(FileSystem.AppDataDirectory, "logs")));
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        // Desktop implementations of the UI platform services; register before AddUi.
        // Token and terminal stores are singletons because the HTTP handlers resolve them outside the page scope.
        builder.Services.AddSingleton(new DesktopOptions(builder.Configuration["TerminalKey"]));
        builder.Services.AddSingleton<ITokenStore, SecureTokenStore>();
        builder.Services.AddSingleton<ITerminalStore, SecureTerminalStore>();
        builder.Services.AddSingleton<IPreferences, MauiPreferences>();
        // The API on this same PC (the one-computer install): the network and internet state don't matter, only
        // whether the API answers. A counter pointed at a remote server keeps the real connectivity check.
        if (LocalServerNetworkStatus.IsLoopback(apiUrl))
        {
            builder.Services.AddSingleton<INetworkStatus, LocalServerNetworkStatus>();
        }
        else
        {
            builder.Services.AddSingleton<INetworkStatus, MauiNetworkStatus>();
        }

        builder.Services.AddSingleton<IAppInfo, DesktopAppInfo>();
        builder.Services.AddSingleton<IHardwareStatus, DesktopHardwareStatus>();
        builder.Services.AddSingleton<IFileSaver, DesktopFileSaver>();
#if WINDOWS
        builder.Services.AddSingleton<IReceiptPrinter, Desktop.Printing.EscPosPrinter>();
#else
        builder.Services.AddSingleton<IReceiptPrinter, UnsupportedReceiptPrinter>();
#endif
        // IJSRuntime is per BlazorWebView, so the hotkey bridge and the HTML printer are scoped.
        builder.Services.AddScoped<IHotkeyService, WebViewHotkeyService>();
        builder.Services.AddScoped<IDocumentPrinter, WebViewDocumentPrinter>();

        // Offline selling (src/Offline). The local store, clock and sales/approval services are singletons; the
        // sync engine is a singleton that reaches the scoped SyncClient through a scope per call (the HTTP handlers
        // run outside the page scope the same way). Registered before AddUi so its TryAdd defaults do not override.
        var dbPath = Path.Combine(FileSystem.AppDataDirectory, "pos-offline.db3");
        builder.Services.AddSingleton<ILocalStore>(_ => new SqliteLocalStore(dbPath));
        builder.Services.AddSingleton<IOfflineClock, SystemOfflineClock>();
        builder.Services.AddSingleton<OfflinePin>();
        builder.Services.AddSingleton<IOfflineSales>(sp =>
            new OfflineSales(sp.GetRequiredService<ILocalStore>(), sp.GetRequiredService<IOfflineClock>()));
        builder.Services.AddSingleton<IOfflineSession, DesktopOfflineSession>();
        builder.Services.AddSingleton<IOfflineCatalog, DesktopOfflineCatalog>();
        builder.Services.AddSingleton<IOfflineApprovals, DesktopOfflineApprovals>();

        builder.Services.AddSingleton<DesktopOfflineCapability>();
        builder.Services.AddSingleton<IOfflineCapability>(sp => sp.GetRequiredService<DesktopOfflineCapability>());

        builder.Services.AddSingleton<ISyncService>(sp =>
        {
            var scopeFactory = sp.GetRequiredService<IServiceScopeFactory>();
            var network = sp.GetRequiredService<INetworkStatus>();
            var health = sp.GetRequiredService<ApiHealth>();

            // Catalog pulls work with the terminal key alone (before login); the Default client sends it.
            async Task<CatalogSnapshotDto?> PullCatalog(string since, CancellationToken ct)
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var client = scope.ServiceProvider.GetRequiredService<ISyncClient>();
                var version = long.TryParse(since, out var parsed) ? parsed : 0;
                var result = await client.GetCatalogAsync(version, ct);
                return result.IsOk ? result.Value : null;
            }

            // Draining the queue needs the cashier's Bearer token (the server takes each op's cashier from the
            // authenticated user); without a token leave the ops pending until someone signs in. Benign, no reject.
            async Task<SyncBatchResultDto?> PostBatch(SyncBatchRequest request, CancellationToken ct)
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var tokens = scope.ServiceProvider.GetRequiredService<TokenService>();
                var stored = await tokens.GetAsync(ct);
                if (stored?.RefreshToken is null)
                {
                    return null;
                }

                var client = scope.ServiceProvider.GetRequiredService<ISyncClient>();
                var result = await client.PostOperationsAsync(request, ct);
                return result.IsOk ? result.Value : null;
            }

            Task<bool> IsOnline(CancellationToken ct) => Task.FromResult(network.IsOnline && health.IsReachable);

            return new SyncEngine(
                sp.GetRequiredService<ILocalStore>(),
                PullCatalog,
                PostBatch,
                sp.GetRequiredService<IOfflineClock>(),
                IsOnline);
        });

        builder.Services.AddSingleton<BackgroundSyncService>();

        builder.Services.AddUi(apiUrl);

        return builder.Build();
    }

    private static void AddEmbeddedJson(MauiAppBuilder builder, string resourceName)
    {
        using var stream = typeof(MauiProgram).Assembly.GetManifestResourceStream(resourceName);
        if (stream is not null)
        {
            // ConfigurationManager reads the stream immediately, so it can be disposed afterwards.
            builder.Configuration.AddJsonStream(stream);
        }
    }
}
