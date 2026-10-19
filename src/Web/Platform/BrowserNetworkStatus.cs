using Microsoft.JSInterop;
using UI.Platform;

namespace Web.Platform;

/// <summary>navigator.onLine plus the online/offline events.</summary>
public sealed class BrowserNetworkStatus(WebJs js) : INetworkStatus, IDisposable
{
    private DotNetObjectReference<BrowserNetworkStatus>? _ref;

    public bool IsOnline { get; private set; } = true;

    public event Action<bool>? Changed;

    public async ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_ref is not null)
        {
            return;
        }

        _ref = DotNetObjectReference.Create(this);
        try
        {
            var module = await js.Web;
            IsOnline = await module.InvokeAsync<bool>("watchNetwork", cancellationToken, _ref);
        }
        catch (JSException)
        {
            IsOnline = true;
        }
    }

    [JSInvokable]
    public void OnNetworkChanged(bool online)
    {
        IsOnline = online;
        Changed?.Invoke(online);
    }

    public void Dispose() => _ref?.Dispose();
}
