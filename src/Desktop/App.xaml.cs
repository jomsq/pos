using Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using UI.Platform;
using UI.Services.Api;
using IAppInfo = UI.Platform.IAppInfo;

namespace Desktop;

public partial class App : Application
{
    private readonly IServiceProvider _services;
    private readonly ILogger<App> _logger;

    public App(IServiceProvider services)
    {
        _services = services;
        _logger = services.GetRequiredService<ILogger<App>>();
        InitializeComponent();

        // Failures that never reach Blazor's error handling; without these they leave no trace at all.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            _logger.LogCritical(e.ExceptionObject as Exception, "Unhandled exception (terminating: {Terminating})", e.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, e) =>
            _logger.LogError(e.Exception, "Unobserved task exception");

        _logger.LogInformation("Counter app {Version} starting", services.GetRequiredService<IAppInfo>().Version);

        // Start offline sync and run a soft update check once, without blocking startup.
        _ = StartBackgroundWorkAsync();
    }

    protected override Window CreateWindow(IActivationState? activationState) =>
        new(new MainPage())
        {
            Title = "Mini Grocery POS",
            // The counter screens are designed at 1366 × 768.
            Width = 1366,
            Height = 768,
            MinimumWidth = 1024,
            MinimumHeight = 640,
        };

    private async Task StartBackgroundWorkAsync()
    {
        try
        {
            await _services.GetRequiredService<BackgroundSyncService>().StartAsync();
        }
        catch (Exception ex)
        {
            // The background loop retries on its own; never crash the app on a startup sync hiccup.
            _logger.LogWarning(ex, "Starting background sync failed");
        }

        await CheckForUpdateAsync();
    }

    /// <summary>
    /// GET /api/meta/client-version and show a non-blocking notice when this install is behind. An installed app may
    /// run for weeks between updates, so this is advisory only; it never blocks selling.
    /// </summary>
    private async Task CheckForUpdateAsync()
    {
        try
        {
            await using var scope = _services.CreateAsyncScope();
            var settings = scope.ServiceProvider.GetRequiredService<ISettingsClient>();
            var info = scope.ServiceProvider.GetRequiredService<IAppInfo>();
            var result = await settings.GetClientVersionAsync();
            if (!result.IsOk || result.Value is not { } versions)
            {
                return;
            }

            if (IsBelow(info.Version, versions.LatestVersion)
                && Current?.Windows.FirstOrDefault()?.Page is { } page)
            {
                await page.DisplayAlert(
                    "Update available",
                    $"Version {versions.LatestVersion} is available (you have {info.Version}). Please update when convenient.",
                    "OK");
            }
        }
        catch (Exception ex)
        {
            // Offline or unreachable: skip; the check runs again next launch.
            _logger.LogWarning(ex, "Update check failed");
        }
    }

    /// <summary>True when <paramref name="current"/> is an older version than <paramref name="latest"/>.</summary>
    private static bool IsBelow(string current, string latest) =>
        Version.TryParse(current, out var c) && Version.TryParse(latest, out var l) && c < l;
}
