using System.ComponentModel.DataAnnotations;

namespace Contracts.Inventory;

/// <summary>
/// Quantities are in purchase units (e.g. 4 box). QtyInBase is the pack size of that unit (1 for the base unit).
/// CostPerUnit is per purchase unit.
/// </summary>
public sealed record PurchaseOrderLineDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    string Sku,
    string UnitName,
    decimal QtyInBase,
    decimal OrderedQty,
    decimal ReceivedQty,
    decimal CostPerUnit,
    decimal LineTotal,
    decimal StockOnHand,
    decimal ReorderLevel,
    string? Note);

public sealed record PurchaseOrderDto(
    Guid Id,
    string Number,
    Guid SupplierId,
    string SupplierName,
    string? SupplierEmail,
    string? PaymentTerms,
    PoStatus Status,
    DateOnly? ExpectedDate,
    string? Note,
    decimal Total,
    DateTime CreatedAt,
    string CreatedByName,
    DateTime? SentAt,
    IReadOnlyList<PurchaseOrderLineDto> Lines);

public sealed record PurchaseOrderListItemDto(
    Guid Id,
    string Number,
    Guid SupplierId,
    string SupplierName,
    PoStatus Status,
    DateOnly? ExpectedDate,
    decimal Total,
    int LineCount,
    DateTime CreatedAt);

public sealed record SavePurchaseOrderLineRequest(
    [property: Required] Guid ProductId,
    [property: Required, StringLength(20)] string UnitName,
    [property: Range(0.001, 999_999)] decimal OrderedQty,
    [property: Range(0, 9_999_999)] decimal CostPerUnit,
    [property: StringLength(120)] string? Note);

public sealed record SavePurchaseOrderRequest
{
    [Required] public Guid SupplierId { get; init; }
    public DateOnly? ExpectedDate { get; init; }
    [StringLength(500)] public string? Note { get; init; }
    public IReadOnlyList<SavePurchaseOrderLineRequest> Lines { get; init; } = [];
}

public sealed record SendPurchaseOrderRequest(bool Email);

/// <summary>A low-stock product that usually comes from this supplier, sized to reach its reorder quantity.</summary>
public sealed record PoSuggestionDto(
    Guid ProductId,
    string ProductName,
    string UnitName,
    decimal QtyInBase,
    decimal SuggestedQty,
    decimal CostPerUnit,
    decimal StockOnHand,
    decimal ReorderLevel);

public sealed record PurchasingSummaryDto(int SupplierCount, int OpenPoCount, decimal OnOrderValue);

public sealed record StockReceiptLineDto(
    Guid Id,
    Guid ProductId,
    string ProductName,
    Guid? PurchaseOrderLineId,
    string UnitName,
    decimal QtyInBase,
    decimal OrderedQty,
    decimal ReceivedQty,
    decimal BaseQty,
    decimal CostPerUnit,
    DateOnly? ExpiryDate,
    decimal LineCost);

public sealed record StockReceiptDto(
    Guid Id,
    string Number,
    Guid SupplierId,
    string SupplierName,
    Guid? PurchaseOrderId,
    string? PurchaseOrderNumber,
    string? SupplierInvoiceNo,
    DateOnly ReceivedDate,
    ReceiptStatus Status,
    decimal Total,
    DateTime CreatedAt,
    string CreatedByName,
    DateTime? PostedAt,
    IReadOnlyList<StockReceiptLineDto> Lines);

public sealed record SaveStockReceiptLineRequest(
    [property: Required] Guid ProductId,
    Guid? PurchaseOrderLineId,
    [property: Required, StringLength(20)] string UnitName,
    [property: Range(0, 999_999)] decimal OrderedQty,
    [property: Range(0, 999_999)] decimal ReceivedQty,
    [property: Range(0, 9_999_999)] decimal CostPerUnit,
    DateOnly? ExpiryDate);

public sealed record SaveStockReceiptRequest
{
    [Required] public Guid SupplierId { get; init; }
    public Guid? PurchaseOrderId { get; init; }
    [StringLength(60)] public string? SupplierInvoiceNo { get; init; }
    public DateOnly ReceivedDate { get; init; }
    [Required, MinLength(1)] public IReadOnlyList<SaveStockReceiptLineRequest> Lines { get; init; } = [];

    /// <summary>True posts the receipt to stock immediately; false saves a draft.</summary>
    public bool Post { get; init; }
}
