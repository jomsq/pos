using System.Text.Json.Serialization;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Settings;
using Contracts.Shifts;

namespace Contracts.Sync;

/// <summary>A product's scannable codes, so an offline terminal can look up a scan without the server.</summary>
public sealed record CatalogBarcodeDto(string Code, Guid ProductId, string UnitName, decimal QtyInBase);

/// <summary>
/// A manager's or owner's PIN hash, cached so the terminal can verify an approval PIN offline.
/// The hash is produced by the same Identity hasher the server uses. Treat as sensitive: the local store is
/// in the app's private data; only approving roles are included.
/// </summary>
public sealed record ApproverPinDto(Guid UserId, string DisplayName, UserRole Role, string PinHash);

/// <summary>
/// Everything an offline-capable counter needs to sell without the server: the catalog, customers, rates,
/// permissions, the terminal, and approver PIN hashes. Version is monotonic; pass it back as `since` to pull a delta.
/// </summary>
public sealed record CatalogSnapshotDto(
    long Version,
    DateTime ServerTime,
    bool Full,
    TerminalDto Terminal,
    StoreSettingsDto Settings,
    IReadOnlyList<PermissionDto> Permissions,
    IReadOnlyList<CounterProductDto> Products,
    IReadOnlyList<CatalogBarcodeDto> Barcodes,
    IReadOnlyList<CustomerDto> Customers,
    IReadOnlyList<ApproverPinDto> Approvers,
    IReadOnlyList<Guid> RemovedProductIds);

[JsonConverter(typeof(JsonStringEnumConverter<SyncOpKind>))]
public enum SyncOpKind
{
    OpenShift,
    Sale,
    HoldSale,
    DeleteHeldSale,
    CloseShift,
}

/// <summary>
/// One queued operation. Exactly one payload is set, matching Kind. ClientId is the operation's idempotency key
/// (the sale/hold Id for those; a generated Guid for shift ops). Seq is the terminal's FIFO order.
/// </summary>
public sealed record SyncOperationDto(
    Guid ClientId,
    long Seq,
    SyncOpKind Kind,
    OpenShiftRequest? OpenShift = null,
    CreateSaleRequest? Sale = null,
    HoldSaleRequest? HoldSale = null,
    Guid? DeleteHeldSaleId = null,
    CloseShiftRequest? CloseShift = null);

public sealed record SyncBatchRequest(IReadOnlyList<SyncOperationDto> Operations);

[JsonConverter(typeof(JsonStringEnumConverter<SyncOpStatus>))]
public enum SyncOpStatus
{
    /// <summary>Applied for the first time.</summary>
    Accepted,

    /// <summary>A repeat of an op already applied; safe to mark done.</summary>
    AlreadyApplied,

    /// <summary>Permanently refused (a gap, a number clash, a validation failure). Needs attention; never retried.</summary>
    Rejected,
}

public sealed record SyncOpResultDto(Guid ClientId, SyncOpStatus Status, string? Message, string? SiNo);

public sealed record SyncBatchResultDto(IReadOnlyList<SyncOpResultDto> Results);

/// <summary>A catalog price that changed while the terminal was offline, for the "print new shelf labels" notice.</summary>
public sealed record PriceChangeDto(Guid ProductId, string Name, string Scope, decimal OldPrice, decimal NewPrice);
