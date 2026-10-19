using UI.Platform;

namespace UI.Services;

public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>Light/dark theme. "System" follows prefers-color-scheme.</summary>
public sealed class ThemeState(IPreferences preferences)
{
    public const string PreferenceKey = "pos.theme";

    public ThemeChoice Choice { get; private set; } = ThemeChoice.System;

    public event Action? Changed;

    /// <summary>Value for the data-theme attribute; null follows the system.</summary>
    public string? DataTheme => Choice switch
    {
        ThemeChoice.Light => "light",
        ThemeChoice.Dark => "dark",
        _ => null,
    };

    public async Task LoadAsync()
    {
        var stored = await preferences.GetAsync(PreferenceKey);
        Choice = stored switch
        {
            "light" => ThemeChoice.Light,
            "dark" => ThemeChoice.Dark,
            _ => ThemeChoice.System,
        };
        Changed?.Invoke();
    }

    /// <summary>System → Dark → Light → System.</summary>
    public async Task ToggleAsync()
    {
        Choice = Choice switch
        {
            ThemeChoice.System => ThemeChoice.Dark,
            ThemeChoice.Dark => ThemeChoice.Light,
            _ => ThemeChoice.System,
        };
        await preferences.SetAsync(PreferenceKey, DataTheme);
        Changed?.Invoke();
    }
}
