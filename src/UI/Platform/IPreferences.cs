namespace UI.Platform;

/// <summary>Small non-secret settings such as the theme (browser localStorage, MAUI Preferences).</summary>
public interface IPreferences
{
    ValueTask<string?> GetAsync(string key);

    ValueTask SetAsync(string key, string? value);
}
