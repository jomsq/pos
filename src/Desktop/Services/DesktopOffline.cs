using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Settings;
using Contracts.Shifts;
using Microsoft.Extensions.Logging;
using Offline;
using UI.Platform;
using UI.Services.Api;

namespace Desktop.Services;

/// <summary>
/// Reflects whether this desktop terminal owns its sequence (and may therefore sell local-first). Unknown until the
/// first catalog snapshot is cached, so it defaults to false: before the terminal is registered and synced the
/// counter uses the online path. <see cref="Prime"/> is called after every sync with the cached terminal.
/// </summary>
public sealed class DesktopOfflineCapability : IOfflineCapability
{
    private volatile bool _ownsSequence;

    public bool IsOfflineCapable => _ownsSequence;

    public void Prime(bool ownsSequence) => _ownsSequence = ownsSequence;
}

/// <summary>Records the signed-in cashier in the local store so local shifts and held sales carry their name.</summary>
public sealed class DesktopOfflineSession(ILocalStore store) : IOfflineSession
{
    public Task SetCashierAsync(Guid userId, string name, CancellationToken cancellationToken = default) =>
        store.SetCashierAsync(userId, name, cancellationToken);
}

/// <summary>Reads the cached terminal, settings, permissions and open shift so the counter opens with no network.</summary>
public sealed class DesktopOfflineCatalog(ILocalStore store) : IOfflineCatalog
{
    public Task<TerminalDto?> GetTerminalAsync(CancellationToken cancellationToken = default) =>
        store.GetTerminalAsync(cancellationToken);

    public Task<StoreSettingsDto?> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        store.GetSettingsAsync(cancellationToken);

    public Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default) =>
        store.GetPermissionsAsync(cancellationToken);

    public Task<ShiftDto?> GetOpenShiftAsync(CancellationToken cancellationToken = default) =>
        store.GetOpenShiftAsync(cancellationToken);

    public Task<CounterProductDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken = default) =>
        store.GetProductAsync(productId, cancellationToken);
}

/// <summary>
/// Verifies an approval PIN against the cached Identity hash when the counter is offline-capable. Only managers and
/// owners may approve; the server re-checks the full permission matrix when the offline approval later syncs.
/// </summary>
public sealed class DesktopOfflineApprovals(ILocalStore store, OfflinePin pin) : IOfflineApprovals
{
    public async Task<string?> VerifyAsync(ApprovalRequest request, CancellationToken cancellationToken = default)
    {
        var approver = await pin.VerifyAsync(request.ApproverId, request.Pin, cancellationToken);
        return approver is { Role: UserRole.Manager or UserRole.Owner } ? approver.DisplayName : null;
    }

    public async Task<IReadOnlyList<ApprovalApprover>> GetApproversAsync(CancellationToken cancellationToken = default)
    {
        var approvers = await store.GetApproversAsync(cancellationToken);
        return approvers
            .Where(a => a.Role is UserRole.Manager or UserRole.Owner)
            .Select(a => new ApprovalApprover(a.Id, a.DisplayName, a.Role))
            .ToList();
    }
}

/// <summary>
/// Drives the sync engine for the installed desktop app: starts its background loop on launch, triggers a sync when
/// the network returns or the server answers again, and primes <see cref="DesktopOfflineCapability"/> from the
/// cached terminal after each sync.
/// Started from <c>App</c> (MAUI has no generic host running hosted services here).
/// </summary>
public sealed class BackgroundSyncService(
    ISyncService sync,
    INetworkStatus network,
    ApiHealth health,
    ILocalStore store,
    DesktopOfflineCapability capability,
    ILogger<BackgroundSyncService> logger) : IAsyncDisposable
{
    private bool _started;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_started)
        {
            return;
        }

        _started = true;
        sync.Changed += OnSyncChanged;
        network.Changed += OnNetworkChanged;
        health.Changed += OnHealthChanged;
        await network.InitializeAsync(cancellationToken);

        try
        {
            await sync.InitializeAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Initial sync failed; the background loop will retry.");
        }

        await PrimeCapabilityAsync(cancellationToken);
    }

    private void OnNetworkChanged(bool online)
    {
        if (online)
        {
            _ = SyncNowAsync();
        }
    }

    // The server answers again (ApiReconnector or any API call): upload what was queued meanwhile now, not at
    // the next timer tick. With the API on this PC this is the only "reconnect" there is.
    private void OnHealthChanged()
    {
        if (health.IsReachable)
        {
            _ = SyncNowAsync();
        }
    }

    private void OnSyncChanged() => _ = PrimeCapabilityAsync(CancellationToken.None);

    private async Task SyncNowAsync()
    {
        try
        {
            await sync.SyncNowAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Sync-on-reconnect failed.");
        }
    }

    private async Task PrimeCapabilityAsync(CancellationToken cancellationToken)
    {
        try
        {
            var terminal = await store.GetTerminalAsync(cancellationToken);
            capability.Prime(terminal?.OwnsSequence ?? false);
        }
        catch
        {
            // Best effort; the capability stays at its last known value.
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_started)
        {
            sync.Changed -= OnSyncChanged;
            network.Changed -= OnNetworkChanged;
            health.Changed -= OnHealthChanged;
        }

        return ValueTask.CompletedTask;
    }
}
