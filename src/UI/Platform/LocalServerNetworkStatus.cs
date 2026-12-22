namespace UI.Platform;

/// <summary>
/// Used when the API runs on this same computer: the machine's network or internet state is irrelevant, so this
/// always reports online and "online" comes down to whether the API answers (<see cref="Services.Api.ApiHealth"/>).
/// </summary>
public sealed class LocalServerNetworkStatus : INetworkStatus
{
    public bool IsOnline => true;

    // Never raised: there is no network change that matters when the server is local.
    public event Action<bool>? Changed
    {
        add { }
        remove { }
    }

    public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    /// <summary>True when the API address is this computer (localhost, 127.x.x.x, ::1 or *.localhost).</summary>
    public static bool IsLoopback(string? apiUrl)
    {
        if (!Uri.TryCreate(apiUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);
    }
}
