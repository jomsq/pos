using Desktop.Services;
using Microsoft.Extensions.DependencyInjection;
using UI.Platform;
using UI.Services.Api;

namespace Desktop;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();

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
        catch
        {
            // The background loop retries on its own; never crash the app on a startup sync hiccup.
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
        catch
        {
            // Offline or unreachable: skip silently; the check runs again next launch.
        }
    }

    /// <summary>True when <paramref name="current"/> is an older version than <paramref name="latest"/>.</summary>
    private static bool IsBelow(string current, string latest) =>
        Version.TryParse(current, out var c) && Version.TryParse(latest, out var l) && c < l;
}
