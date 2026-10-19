using Microsoft.JSInterop;
using UI.Platform;

namespace Desktop.Services;

/// <summary>
/// Keyboard shortcuts inside the BlazorWebView (WebView2 / WKWebView) through _content/UI/js/hotkeys.js.
/// Scope stacking is the shared HotkeyRegistry from src/UI.
/// </summary>
public sealed class WebViewHotkeyService : IHotkeyService, IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private readonly HotkeyRegistry _registry = new();
    private Task<IJSObjectReference>? _module;
    private DotNetObjectReference<WebViewHotkeyService>? _ref;

    public WebViewHotkeyService(IJSRuntime js)
    {
        _js = js;
        _registry.ChordsChanged += () => _ = SyncAsync();
    }

    private Task<IJSObjectReference> Module => _module ??= _js.InvokeAsync<IJSObjectReference>("import", "./_content/UI/js/hotkeys.js").AsTask();

    public async ValueTask<IAsyncDisposable> RegisterAsync(IReadOnlyCollection<string> chords, Func<string, Task> onPressed)
    {
        var registration = _registry.Add(chords, onPressed);
        if (_ref is null)
        {
            _ref = DotNetObjectReference.Create(this);
            await (await Module).InvokeVoidAsync("start", _ref, _registry.ActiveChords);
        }

        return registration;
    }

    [JSInvokable]
    public Task OnHotkey(string chord) => _registry.DispatchAsync(chord);

    private async Task SyncAsync()
    {
        if (_ref is null)
        {
            return;
        }

        try
        {
            await (await Module).InvokeVoidAsync("update", _registry.ActiveChords);
        }
        catch (JSDisconnectedException)
        {
            // web view closing
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_ref is null)
        {
            return;
        }

        try
        {
            var module = await Module;
            await module.InvokeVoidAsync("stop");
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            // web view closing
        }

        _ref.Dispose();
    }
}
