using UI.Platform;
using IPreferences = UI.Platform.IPreferences;

namespace Desktop.Services;

public sealed class MauiPreferences : IPreferences
{
    public ValueTask<string?> GetAsync(string key) => ValueTask.FromResult(Preferences.Default.Get<string?>(key, null));

    public ValueTask SetAsync(string key, string? value)
    {
        if (value is null)
        {
            Preferences.Default.Remove(key);
        }
        else
        {
            Preferences.Default.Set(key, value);
        }

        return ValueTask.CompletedTask;
    }
}
