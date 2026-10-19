using Microsoft.JSInterop;
using UI.Platform;

namespace Web.Platform;

/// <summary>localStorage access; failures (blocked storage) read as "nothing stored".</summary>
public sealed class BrowserStorage(WebJs js)
{
    public async ValueTask<string?> GetAsync(string key)
    {
        try
        {
            var module = await js.Web;
            return await module.InvokeAsync<string?>("storageGet", key);
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async ValueTask SetAsync(string key, string? value)
    {
        try
        {
            var module = await js.Web;
            await module.InvokeVoidAsync("storageSet", key, value);
        }
        catch (JSException)
        {
            // storage blocked: the value lives for this page only
        }
    }
}

/// <summary>Theme and other small preferences in localStorage.</summary>
public sealed class BrowserPreferences(BrowserStorage storage, WebJs js) : IPreferences
{
    public ValueTask<string?> GetAsync(string key) => storage.GetAsync(key);

    public async ValueTask SetAsync(string key, string? value)
    {
        await storage.SetAsync(key, value);
        if (key == UI.Services.ThemeState.PreferenceKey)
        {
            var module = await js.Web;
            await module.InvokeVoidAsync("setTheme", value);
        }
    }
}
