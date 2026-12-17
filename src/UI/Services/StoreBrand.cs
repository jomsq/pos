using UI.Platform;
using UI.Services.Api;
using UI.Services.Auth;

namespace UI.Services;

/// <summary>
/// The store name from Settings › Store info, for the sign-in screens, sidebar and checkout header.
/// The last known name is kept in preferences so it shows instantly and on an offline counter.
/// </summary>
public sealed class StoreBrand(ISettingsClient settings, IPreferences preferences)
{
    public const string PreferenceKey = "pos.storeName";

    private Task? _load;
    private bool _loaded;

    /// <summary>The store name, or null until one is known (show the App.StoreShort fallback then).</summary>
    public string? Name { get; private set; }

    /// <summary>Badge letters for the name: "Aling Nena Store" becomes "AN". Null until a name is known.</summary>
    public string? Initials => Name is null ? null : JwtClaims.Initials(Name);

    public event Action? Changed;

    /// <summary>
    /// Loads the cached name, then the current one from the API, once per app session. Not cancellable: the load is
    /// shared by every screen, so one screen closing must not cancel it for the others.
    /// </summary>
    public Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return Task.CompletedTask;
        }

        // A finished-but-failed load (offline) is retried by the next screen that shows the name.
        if (_load is null || _load.IsCompleted)
        {
            _load = LoadAsync();
        }

        return _load;
    }

    /// <summary>Shows a newly saved store name right away.</summary>
    public async Task SetAsync(string name)
    {
        if (Apply(name))
        {
            await preferences.SetAsync(PreferenceKey, Name);
        }
    }

    private async Task LoadAsync()
    {
        Apply(await preferences.GetAsync(PreferenceKey));

        var result = await settings.GetBrandingAsync();
        if (!result.IsOk)
        {
            // Offline or failed: keep the cached name; EnsureLoadedAsync tries again on the next screen.
            return;
        }

        _loaded = true;
        if (Apply(result.Value!.StoreName))
        {
            await preferences.SetAsync(PreferenceKey, Name);
        }
    }

    /// <summary>Sets the name; returns true when it changed.</summary>
    private bool Apply(string? name)
    {
        var trimmed = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        if (trimmed is null || trimmed == Name)
        {
            return false;
        }

        Name = trimmed;
        Changed?.Invoke();
        return true;
    }
}
