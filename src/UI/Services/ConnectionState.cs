using UI.Platform;
using UI.Services.Api;

namespace UI.Services;

/// <summary>
/// Online when the machine has a network and the last API call reached the server. When the API runs on this
/// computer the host registers <see cref="LocalServerNetworkStatus"/>, so only the server matters.
/// </summary>
public sealed class ConnectionState : IDisposable
{
    private readonly INetworkStatus _network;
    private readonly ApiHealth _health;

    public ConnectionState(INetworkStatus network, ApiHealth health, ApiReconnector reconnector)
    {
        // Taken only so the singleton exists from the first page on: it brings "online" back once the server
        // answers again, since nothing else calls the API while offline.
        _ = reconnector;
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
