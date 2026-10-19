using Contracts.Common;
using Contracts.Sync;

namespace UI.Platform;

/// <summary>
/// Whether this host can sell offline. The web host returns false (online-only); the desktop returns true
/// once its terminal is registered as owning its sequence. The counter uses it to decide local-first behaviour.
/// </summary>
public interface IOfflineCapability
{
    bool IsOfflineCapable { get; }
}

/// <summary>Default online-only capability for hosts that can't persist locally (the web app).</summary>
public sealed class OnlineOnlyCapability : IOfflineCapability
{
    public bool IsOfflineCapable => false;
}

/// <summary>What the sync engine is doing right now, for the counter's banner and network chip.</summary>
public enum SyncPhase
{
    Idle,
    Syncing,
    Offline,
    Error,
}

public sealed record SyncState(
    SyncPhase Phase,
    int PendingCount,
    DateTime? LastSyncAt,
    bool CatalogReady,
    IReadOnlyList<string> RejectedMessages,
    IReadOnlyList<PriceChangeDto> PriceChanges);

/// <summary>
/// The offline sync facade the UI binds to. The web host registers a no-op implementation (never offline-capable,
/// zero pending). The desktop host registers the real engine from src/Offline.
/// </summary>
public interface ISyncService
{
    SyncState State { get; }

    event Action? Changed;

    /// <summary>Loads the cached catalog and starts the background loop. Pulls a fresh snapshot when online.</summary>
    ValueTask InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>Drains the queue and pulls the catalog now (e.g. the "Retry now" button).</summary>
    Task SyncNowAsync(CancellationToken cancellationToken = default);

    /// <summary>The queued operations not yet accepted, for the "View pending" list.</summary>
    Task<IReadOnlyList<PendingOp>> GetPendingAsync(CancellationToken cancellationToken = default);

    /// <summary>Clears the price-change notice once the user has acknowledged it.</summary>
    void AcknowledgePriceChanges();
}

/// <summary>A summary of one queued operation for the pending list.</summary>
public sealed record PendingOp(Guid ClientId, long Seq, SyncOpKind Kind, string Label, decimal Amount, DateTime CreatedAt);

/// <summary>A no-op sync service for online-only hosts; nothing is ever queued.</summary>
public sealed class NoOpSyncService : ISyncService
{
    public SyncState State { get; } = new(SyncPhase.Idle, 0, null, true, [], []);

    public event Action? Changed { add { } remove { } }

    public ValueTask InitializeAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

    public Task SyncNowAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<IReadOnlyList<PendingOp>> GetPendingAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PendingOp>>([]);

    public void AcknowledgePriceChanges() { }
}
