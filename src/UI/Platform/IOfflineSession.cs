namespace UI.Platform;

/// <summary>
/// Records who is signed in at the counter so the offline store can stamp local shifts and held sales with the
/// cashier. Only used when <see cref="IOfflineCapability.IsOfflineCapable"/> is true (the desktop, over its local
/// store). The web host registers <see cref="NoOpOfflineSession"/> so the counter login path is unchanged.
/// </summary>
public interface IOfflineSession
{
    Task SetCashierAsync(Guid userId, string name, CancellationToken cancellationToken = default);
}

/// <summary>Does nothing; the online-only web host has no local store to stamp.</summary>
public sealed class NoOpOfflineSession : IOfflineSession
{
    public Task SetCashierAsync(Guid userId, string name, CancellationToken cancellationToken = default) => Task.CompletedTask;
}
