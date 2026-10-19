using UI.Platform;
using UI.Services.Api;

namespace UI.Services;

/// <summary>Online when the machine has a network and the last API call reached the server.</summary>
public sealed class ConnectionState : IDisposable
{
    private readonly INetworkStatus _network;
    private readonly ApiHealth _health;

    public ConnectionState(INetworkStatus network, ApiHealth health)
    {
        _network = network;
        _health = health;
        _network.Changed += OnNetworkChanged;
        _health.Changed += OnChanged;
    }

    public bool IsOnline => _network.IsOnline && _health.IsReachable;

    public bool HasNetwork => _network.IsOnline;

    public event Action? Changed;

    public ValueTask InitializeAsync(CancellationToken ct = default) => _network.InitializeAsync(ct);

    public void Dispose()
    {
        _network.Changed -= OnNetworkChanged;
        _health.Changed -= OnChanged;
    }

    private void OnNetworkChanged(bool online)
    {
        if (online)
        {
            // Give the API another chance once the network is back.
            _health.ReportReachable();
        }

        Changed?.Invoke();
    }

    private void OnChanged() => Changed?.Invoke();
}
