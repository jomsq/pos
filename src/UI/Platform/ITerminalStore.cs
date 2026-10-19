namespace UI.Platform;

/// <summary>
/// The counter this app runs on. The key is issued when an owner registers the counter and is sent
/// as the X-Terminal-Key header for PIN login. Register as a singleton.
/// </summary>
public interface ITerminalStore
{
    ValueTask<TerminalIdentity?> GetAsync(CancellationToken cancellationToken = default);

    ValueTask SaveAsync(TerminalIdentity identity, CancellationToken cancellationToken = default);

    ValueTask ClearAsync(CancellationToken cancellationToken = default);
}

public sealed record TerminalIdentity(string Key, Guid? TerminalId = null, string? Code = null);
