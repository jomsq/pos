using System.ComponentModel.DataAnnotations;

namespace Contracts.Inventory;

public sealed record InventorySummaryDto(
    decimal StockValueAtCost,
    int ProductCount,
    int LowStockCount,
    int OutOfStockCount,
    int ExpiredLotCount,
    int ExpiringLotCount);

/// <summary>Qty is signed in base units: negative removes stock, positive adds it.</summary>
public sealed record StockAdjustmentDto(
    Guid Id,
    string Number,
    Guid ProductId,
    string ProductName,
    string BaseUnit,
    Guid? LotId,
    AdjustmentReason Reason,
    decimal Qty,
    decimal ValueAtCost,
    string? Note,
    DateTime CreatedAt,
    string CreatedByName,
    string? ApprovedByName);

public sealed record CreateAdjustmentRequest
{
    [Required] public Guid ProductId { get; init; }
    public Guid? LotId { get; init; }
    public AdjustmentReason Reason { get; init; }

    /// <summary>Signed, in base units. Damaged, Expired and LostStolen must be negative.</summary>
    [Range(-999_999, 999_999)] public decimal Qty { get; init; }

    [StringLength(300)] public string? Note { get; init; }

    /// <summary>Required unless the signed-in user is a Manager or Owner.</summary>
    public string? ApprovalToken { get; init; }
}

public sealed record StockCountLineDto(
    Guid ProductId,
    string ProductName,
    string Sku,
    string BaseUnit,
    decimal SystemQtyAtStart,
    decimal? CountedQty,
    DateTime? CountedAt,
    decimal? ExpectedAtCount,
    decimal? Variance,
    decimal? VarianceValue);

public sealed record StockCountDto(
    Guid Id,
    int Number,
    string Name,
    StockCountStatus Status,
    DateTime StartedAt,
    string StartedByName,
    DateTime? PostedAt,
    int LineCount,
    int CountedCount,
    IReadOnlyList<StockCountLineDto> Lines);

public sealed record StockCountListItemDto(
    Guid Id,
    int Number,
    string Name,
    StockCountStatus Status,
    DateTime StartedAt,
    string StartedByName,
    int LineCount,
    int CountedCount);

/// <summary>Pick products by category, by explicit ids, or both. Neither means every active product.</summary>
public sealed record StartStockCountRequest(
    [property: Required, StringLength(80)] string Name,
    Guid? CategoryId,
    IReadOnlyList<Guid>? ProductIds);

public sealed record RecordCountRequest([property: Range(0, 9_999_999)] decimal CountedQty);

public sealed record StockMovementDto(
    Guid Id,
    Guid ProductId,
    MovementType Type,
    string RefNo,
    decimal QtyIn,
    decimal QtyOut,
    decimal BalanceAfter,
    string? ByName,
    DateTime CreatedAt);

public sealed record LotDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    string BaseUnit,
    string? ReceiptNumber,
    string? PurchaseOrderNumber,
    DateOnly ReceivedDate,
    DateOnly? ExpiryDate,
    decimal QtyReceived,
    decimal QtyRemaining,
    decimal ValueAtCost,
    int? DaysToExpiry,
    ExpiryStatus Status,
    LotFlag Flag);

public sealed record ExpiryBucketDto(ExpiryStatus Status, int LotCount, decimal ValueAtCost);

/// <summary>Lots with stock left that are expired or expire within 30 days, soonest first.</summary>
public sealed record ExpirySummaryDto(IReadOnlyList<ExpiryBucketDto> Buckets, IReadOnlyList<LotDto> Lots);

public sealed record LotFlagRequest(LotFlag Flag);

public sealed record LotWriteOffRequest(
    [property: StringLength(300)] string? Note,
    string? ApprovalToken);

/// <summary>Query string for GET /api/stock-movements.</summary>
public sealed record StockMovementQuery(
    Guid? ProductId,
    MovementType? Type,
    DateOnly? From,
    DateOnly? To,
    int Page = 1,
    int PageSize = 50);

public sealed record LabelProductDto(
    Guid Id,
    string Name,
    string? Barcode,
    string BaseUnit,
    decimal RetailPrice,
    IReadOnlyList<Contracts.Catalog.PriceTierDto> Tiers);

/// <summary>Bulk change of category for the products list.</summary>
public sealed record BulkResultDto(int Updated);

