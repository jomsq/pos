using UI.Platform;

namespace Desktop.Services;

/// <summary>MAUI Connectivity: online when the machine has internet or local network access.</summary>
public sealed class MauiNetworkStatus : INetworkStatus, IDisposable
{
    private bool _subscribed;

    public bool IsOnline => Connectivity.Current.NetworkAccess is NetworkAccess.Internet or NetworkAccess.ConstrainedInternet or NetworkAccess.Local;

    public event Action<bool>? Changed;

    public ValueTask InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!_subscribed)
        {
            _subscribed = true;
            Connectivity.Current.ConnectivityChanged += OnChanged;
        }

        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        if (_subscribed)
        {
            Connectivity.Current.ConnectivityChanged -= OnChanged;
        }
    }

    private void OnChanged(object? sender, ConnectivityChangedEventArgs e) => Changed?.Invoke(IsOnline);
}
