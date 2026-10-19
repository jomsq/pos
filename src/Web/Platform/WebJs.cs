using Microsoft.JSInterop;

namespace Web.Platform;

/// <summary>Lazily imported JS modules of the web host.</summary>
public sealed class WebJs(IJSRuntime js) : IAsyncDisposable
{
    private Task<IJSObjectReference>? _web;
    private Task<IJSObjectReference>? _hotkeys;

    public Task<IJSObjectReference> Web => _web ??= js.InvokeAsync<IJSObjectReference>("import", "./js/pos-web.js").AsTask();

    public Task<IJSObjectReference> Hotkeys => _hotkeys ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/UI/js/hotkeys.js").AsTask();

    public async ValueTask DisposeAsync()
    {
        if (_web is { IsCompletedSuccessfully: true })
        {
            await (await _web).DisposeAsync();
        }

        if (_hotkeys is { IsCompletedSuccessfully: true })
        {
            await (await _hotkeys).DisposeAsync();
        }
    }
}
