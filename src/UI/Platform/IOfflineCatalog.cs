using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Settings;
using Contracts.Shifts;

namespace UI.Platform;

/// <summary>
/// Reads the cached catalog an offline-capable counter needs to open without the network: the terminal, store
/// settings, the permission matrix and the open local shift. The desktop implements this over its local store (kept
/// fresh by the background sync engine). The web host does not register it and loads everything online as before.
/// </summary>
public interface IOfflineCatalog
{
    Task<TerminalDto?> GetTerminalAsync(CancellationToken cancellationToken = default);

    Task<StoreSettingsDto?> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default);

    Task<ShiftDto?> GetOpenShiftAsync(CancellationToken cancellationToken = default);

    /// <summary>The cached product the counter needs to price a line, or null when it is not in the local catalog.
    /// Used to rebuild a held sale's lines when resuming offline.</summary>
    Task<CounterProductDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken = default);
}
