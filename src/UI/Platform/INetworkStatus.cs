namespace UI.Platform;

/// <summary>Whether the machine has a network connection (browser navigator.onLine, MAUI Connectivity).</summary>
public interface INetworkStatus
{
    bool IsOnline { get; }

    event Action<bool>? Changed;

    ValueTask InitializeAsync(CancellationToken cancellationToken = default);
}
