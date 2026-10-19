using Microsoft.JSInterop;
using UI.Platform;

namespace Web.Platform;

/// <summary>Keyboard shortcuts through _content/UI/js/hotkeys.js; scope stacking is the shared HotkeyRegistry.</summary>
public sealed class BrowserHotkeyService : IHotkeyService, IAsyncDisposable
{
    private readonly WebJs _js;
    private readonly HotkeyRegistry _registry = new();
    private DotNetObjectReference<BrowserHotkeyService>? _ref;

    public BrowserHotkeyService(WebJs js)
    {
        _js = js;
        _registry.ChordsChanged += () => _ = SyncAsync();
    }

    public async ValueTask<IAsyncDisposable> RegisterAsync(IReadOnlyCollection<string> chords, Func<string, Task> onPressed)
    {
        var registration = _registry.Add(chords, onPressed);
        if (_ref is null)
        {
            _ref = DotNetObjectReference.Create(this);
            var module = await _js.Hotkeys;
            await module.InvokeVoidAsync("start", _ref, _registry.ActiveChords);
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
            var module = await _js.Hotkeys;
            await module.InvokeVoidAsync("update", _registry.ActiveChords);
        }
        catch (JSDisconnectedException)
        {
            // page is going away
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_ref is not null)
        {
            try
            {
                var module = await _js.Hotkeys;
                await module.InvokeVoidAsync("stop");
            }
            catch (JSDisconnectedException)
            {
                // page is going away
            }

            _ref.Dispose();
        }
    }
}
