using Contracts.Sales;
using Contracts.Shifts;

namespace UI.Platform;

/// <summary>
/// Records counter operations locally and queues them for sync, returning the result built from the local cache.
/// Only ever used when <see cref="IOfflineCapability.IsOfflineCapable"/> is true (the desktop). The web host does
/// not register this, and the counter routes through the normal online clients instead, so the web flow is unchanged.
/// Each method assigns the terminal's own gap-free number, persists the operation durably, and returns at once;
/// whether the network is up only affects when the background sync drains the queue.
/// </summary>
public interface IOfflineSales
{
    /// <summary>Builds the receipt from the cached catalog, assigns the SI number, queues the sale. Idempotent on request.Id.</summary>
    Task<ReceiptDto> RecordSaleAsync(CreateSaleRequest request, CancellationToken cancellationToken = default);

    /// <summary>Assigns the shift number, queues the open, returns the local shift.</summary>
    Task<ShiftDto> OpenShiftAsync(OpenShiftRequest request, CancellationToken cancellationToken = default);

    /// <summary>The open local shift, or null.</summary>
    Task<ShiftDto?> GetCurrentShiftAsync(CancellationToken cancellationToken = default);

    /// <summary>An X-reading computed from the local store's own sales for this shift (marked provisional until synced).</summary>
    Task<XReadingDto> GetLocalXReadingAsync(Guid shiftId, CancellationToken cancellationToken = default);

    /// <summary>Queues the close, returns the locally-computed reconciliation. The server finalises the reading on sync.</summary>
    Task<CloseShiftResponse> CloseShiftAsync(Guid shiftId, CloseShiftRequest request, CancellationToken cancellationToken = default);

    Task<HeldSaleDto> HoldSaleAsync(HoldSaleRequest request, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HeldSaleDto>> GetHeldSalesAsync(CancellationToken cancellationToken = default);

    Task DeleteHeldSaleAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>The last sale rung up on this terminal (for reprint), from the local store.</summary>
    Task<ReceiptDto?> GetLastReceiptAsync(CancellationToken cancellationToken = default);
}
