using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Settings;
using Contracts.Shifts;
using Contracts.Sync;

namespace Offline;

/// <summary>The cashier currently signed in at the counter (set on PIN login), stamped onto local shifts and holds.</summary>
public sealed record CashierRef(Guid Id, string Name);

/// <summary>A manager/owner the counter can offer as an approver, WITHOUT the PIN hash (safe for the picker UI).</summary>
public sealed record ApproverInfo(Guid Id, string DisplayName, UserRole Role);

/// <summary>A queued operation as it lives in the local store, with its pending-list label and amount.</summary>
public sealed record QueuedOp(SyncOperationDto Operation, string Label, decimal Amount, DateTime CreatedAt);

/// <summary>The terminal's gap-free sequence state: the next number each counter will hand out.</summary>
public sealed record CounterState(long NextSiNumber, int NextShiftNumber);

/// <summary>Where the store last synced to: the catalog version it holds and when it last drained/pulled.</summary>
public sealed record SyncMark(long Version, DateTime? LastSyncAt);

/// <summary>
/// Durable local persistence for an offline-capable counter. Everything the terminal needs to sell, number its
/// sales gap-free, and queue operations for later sync lives here. All members are async and honour the token.
/// </summary>
public interface ILocalStore
{
    // --- Catalog snapshot ---------------------------------------------------

    /// <summary>
    /// Saves a catalog snapshot. A full snapshot (<see cref="CatalogSnapshotDto.Full"/>) replaces products,
    /// barcodes, customers, approvers, settings, permissions and the terminal. A delta upserts the changed
    /// products/barcodes and drops <see cref="CatalogSnapshotDto.RemovedProductIds"/>. The stored version is set
    /// to the snapshot's version either way.
    /// </summary>
    Task SaveCatalogAsync(CatalogSnapshotDto snapshot, CancellationToken cancellationToken = default);

    Task<CounterProductDto?> GetProductAsync(Guid productId, CancellationToken cancellationToken = default);

    /// <summary>Resolves a scanned code to its product, unit name and pack size, or null when unknown.</summary>
    Task<BarcodeLookupDto?> GetProductByBarcodeAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>Case-insensitive name/SKU contains search, capped.</summary>
    Task<IReadOnlyList<CounterProductDto>> LookupByNameAsync(string term, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CustomerDto>> GetCustomersAsync(CancellationToken cancellationToken = default);

    Task<StoreSettingsDto?> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken cancellationToken = default);

    Task<TerminalDto?> GetTerminalAsync(CancellationToken cancellationToken = default);

    Task<ApproverPinDto?> GetApproverAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>The cached managers/owners for the approver picker — id, name and role only, never the PIN hash.</summary>
    Task<IReadOnlyList<ApproverInfo>> GetApproversAsync(CancellationToken cancellationToken = default);

    Task<long> GetCatalogVersionAsync(CancellationToken cancellationToken = default);

    // --- Per-terminal counters ----------------------------------------------

    /// <summary>
    /// Seeds the local SI/shift counters from the server's current high-water marks the first time the terminal
    /// registers. No-op once the counters already exist, so a reseed can never move a counter backwards.
    /// </summary>
    Task SeedCountersAsync(long nextSiNumber, int nextShiftNumber, CancellationToken cancellationToken = default);

    Task<CounterState> GetCountersAsync(CancellationToken cancellationToken = default);

    /// <summary>Atomically hands out the next SI number and advances the counter (gap-free).</summary>
    Task<long> NextSiNumberAsync(CancellationToken cancellationToken = default);

    /// <summary>Atomically hands out the next shift number and advances the counter (gap-free).</summary>
    Task<int> NextShiftNumberAsync(CancellationToken cancellationToken = default);

    // --- Operation queue ----------------------------------------------------

    /// <summary>
    /// Enqueues an operation, assigning it the next FIFO <c>Seq</c>, and returns the stored op (with its Seq set).
    /// </summary>
    Task<QueuedOp> EnqueueAsync(SyncOperationDto operation, string label, decimal amount, DateTime createdAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Enqueues a sale and commits it before returning, so the caller may print the receipt knowing the sale will
    /// not be lost on a crash. Equivalent to <see cref="EnqueueAsync"/> but with an explicit durable commit.
    /// </summary>
    Task<QueuedOp> EnqueueSaleAsync(SyncOperationDto operation, string label, decimal amount, DateTime createdAt, CancellationToken cancellationToken = default);

    /// <summary>Operations not yet accepted and not rejected, in <c>Seq</c> order.</summary>
    Task<IReadOnlyList<QueuedOp>> GetPendingAsync(CancellationToken cancellationToken = default);

    /// <summary>Marks an op done (Accepted or AlreadyApplied); it drops out of the pending list.</summary>
    Task MarkDoneAsync(Guid clientId, CancellationToken cancellationToken = default);

    /// <summary>Marks an op permanently rejected and records the reason for the owner.</summary>
    Task MarkRejectedAsync(Guid clientId, string message, CancellationToken cancellationToken = default);

    /// <summary>The messages of all rejected ops, for the banner.</summary>
    Task<IReadOnlyList<string>> GetRejectedMessagesAsync(CancellationToken cancellationToken = default);

    // --- Sync mark -----------------------------------------------------------

    Task<SyncMark> GetSyncMarkAsync(CancellationToken cancellationToken = default);

    Task SetSyncMarkAsync(long version, DateTime lastSyncAt, CancellationToken cancellationToken = default);

    // --- Unacknowledged price changes ---------------------------------------

    /// <summary>Appends price changes to the unacknowledged list shown on the "print new shelf labels" notice.</summary>
    Task AddPriceChangesAsync(IReadOnlyList<PriceChangeDto> changes, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PriceChangeDto>> GetPriceChangesAsync(CancellationToken cancellationToken = default);

    Task ClearPriceChangesAsync(CancellationToken cancellationToken = default);

    // --- Current cashier (session) ------------------------------------------

    /// <summary>Records who is signed in at the counter; stamped onto local shifts and held sales.</summary>
    Task SetCashierAsync(Guid userId, string name, CancellationToken cancellationToken = default);

    Task<CashierRef?> GetCashierAsync(CancellationToken cancellationToken = default);

    // --- Open local shift ---------------------------------------------------

    Task SetOpenShiftAsync(ShiftDto shift, CancellationToken cancellationToken = default);

    Task<ShiftDto?> GetOpenShiftAsync(CancellationToken cancellationToken = default);

    /// <summary>Clears the open shift and resets the per-shift held-sale numbering.</summary>
    Task ClearOpenShiftAsync(CancellationToken cancellationToken = default);

    // --- Stored receipts (for idempotency, reprint and local readings) ------

    /// <summary>Stores a completed sale's receipt, keyed by sale id and tagged with the shift it belongs to.</summary>
    Task SaveReceiptAsync(ReceiptDto receipt, Guid shiftId, CancellationToken cancellationToken = default);

    Task<ReceiptDto?> GetReceiptAsync(Guid saleId, CancellationToken cancellationToken = default);

    Task<ReceiptDto?> GetLastReceiptAsync(CancellationToken cancellationToken = default);

    /// <summary>All receipts recorded for a shift, in sale order.</summary>
    Task<IReadOnlyList<ReceiptDto>> GetShiftReceiptsAsync(Guid shiftId, CancellationToken cancellationToken = default);

    // --- Held sales ---------------------------------------------------------

    /// <summary>Hands out the next per-shift hold number (resets when the shift changes).</summary>
    Task<int> NextHeldNumberAsync(Guid shiftId, CancellationToken cancellationToken = default);

    Task SaveHeldSaleAsync(HeldSaleDto held, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<HeldSaleDto>> GetHeldSalesAsync(CancellationToken cancellationToken = default);

    Task DeleteHeldSaleAsync(Guid id, CancellationToken cancellationToken = default);

    Task ClearHeldSalesAsync(CancellationToken cancellationToken = default);
}
