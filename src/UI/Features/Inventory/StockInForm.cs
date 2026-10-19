using Contracts.Catalog;
using Contracts.Inventory;
using Pricing;

namespace UI.Features.Inventory;

/// <summary>
/// Editable state of a stock receipt. Property names match <see cref="SaveStockReceiptRequest"/> so DataAnnotations
/// on the DTO (ContractValidator) and server field errors ("lines[2].expiryDate") land on the right inputs.
/// </summary>
public sealed class StockInForm
{
    public Guid? SupplierId { get; set; }

    public Guid? PurchaseOrderId { get; set; }

    public string? SupplierInvoiceNo { get; set; }

    public DateOnly ReceivedDate { get; set; } = DateOnly.FromDateTime(DateTime.Now);

    public List<ReceiptRow> Lines { get; } = [];

    public decimal Total => Lines.Sum(l => l.LineCost);

    public IEnumerable<ReceiptRow> ShortLines => Lines.Where(l => l.ShortQty > 0);

    /// <summary>Posting needs at least one line with something received (the API returns 400 otherwise).</summary>
    public bool HasReceivedQty => Lines.Any(l => l.ReceivedQty > 0);

    public SaveStockReceiptRequest ToRequest(bool post) => new()
    {
        SupplierId = SupplierId ?? Guid.Empty,
        PurchaseOrderId = PurchaseOrderId,
        SupplierInvoiceNo = string.IsNullOrWhiteSpace(SupplierInvoiceNo) ? null : SupplierInvoiceNo.Trim(),
        ReceivedDate = ReceivedDate,
        Post = post,
        Lines = Lines.Select(l => new SaveStockReceiptLineRequest(
            l.ProductId, l.PurchaseOrderLineId, l.UnitName, l.OrderedInLineUnit, l.ReceivedQty, l.CostPerUnit, l.TrackExpiry ? l.ExpiryDate : null)).ToList(),
    };

    /// <summary>Checks DataAnnotations can't express: a supplier, and an expiry date on tracked products being posted.</summary>
    public IEnumerable<(string Field, object Model, string Key)> Problems(bool post)
    {
        if (SupplierId is null || SupplierId == Guid.Empty)
        {
            yield return (nameof(SupplierId), this, "StockIn.SupplierRequired");
        }

        foreach (var line in Lines)
        {
            if (line.ReceivedQty < 0)
            {
                yield return (nameof(ReceiptRow.ReceivedQty), line, "StockIn.QtyInvalid");
            }

            if (line.CostPerUnit < 0)
            {
                yield return (nameof(ReceiptRow.CostPerUnit), line, "StockIn.CostInvalid");
            }

            if (post && line.TrackExpiry && line.ReceivedQty > 0 && line.ExpiryDate is null)
            {
                yield return (nameof(ReceiptRow.ExpiryDate), line, "StockIn.ExpiryRequired");
            }
        }
    }
}

/// <summary>
/// One product on the receipt. Received quantity and cost are per purchase unit (e.g. box of 72). A line linked to a
/// PO keeps the PO's unit for "Ordered" and "short"; it may be received in another pack size (the API converts it).
/// </summary>
public sealed class ReceiptRow
{
    public Guid Key { get; } = Guid.NewGuid();

    public Guid ProductId { get; init; }

    public string ProductName { get; init; } = "";

    public string BaseUnit { get; init; } = "pc";

    public Guid? PurchaseOrderLineId { get; init; }

    /// <summary>Unit of the PO line (OrderedQty is in this unit).</summary>
    public string? PoUnitName { get; init; }

    public decimal PoQtyInBase { get; init; } = 1;

    /// <summary>Pack sizes the product can be received in (besides the base unit).</summary>
    public IReadOnlyList<ProductUnitDto> Units { get; set; } = [];

    public bool TrackExpiry { get; set; }

    public string UnitName { get; set; } = "pc";

    public decimal QtyInBase { get; set; } = 1;

    /// <summary>Still to come on the PO, in <see cref="PoUnitName"/>; 0 for lines not on the PO.</summary>
    public decimal OrderedQty { get; set; }

    public decimal ReceivedQty { get; set; }

    public decimal CostPerUnit { get; set; }

    public DateOnly? ExpiryDate { get; set; }

    public bool IsFromPo => PurchaseOrderLineId is not null;

    public decimal BaseQty => ReceivedQty * QtyInBase;

    public decimal LineCost => CartCalculator.LineTotal(ReceivedQty, CostPerUnit);

    public string OrderedUnit => PoUnitName ?? UnitName;

    /// <summary>The received quantity expressed in the PO's unit (e.g. 36 bottles = 3 cases).</summary>
    public decimal ReceivedInPoUnits => IsFromPo && PoQtyInBase > 0 && PoQtyInBase != QtyInBase
        ? Math.Round(ReceivedQty * QtyInBase / PoQtyInBase, 3, MidpointRounding.AwayFromZero)
        : ReceivedQty;

    /// <summary>Ordered but not delivered, in the PO's unit; the PO stays open for it.</summary>
    public decimal ShortQty => IsFromPo ? Math.Max(0, OrderedQty - ReceivedInPoUnits) : 0;

    /// <summary>What was ordered, in this line's unit (sent with the line; the API stores it as given).</summary>
    public decimal OrderedInLineUnit => IsFromPo && QtyInBase > 0 && PoQtyInBase != QtyInBase
        ? Math.Round(OrderedQty * PoQtyInBase / QtyInBase, 3, MidpointRounding.AwayFromZero)
        : OrderedQty;

    /// <summary>
    /// Switches the purchase unit. The quantity keeps its meaning (4 cases → 48 bottles) and the cost per base unit
    /// stays the same.
    /// </summary>
    public void SetUnit(string unitName)
    {
        var size = unitName == BaseUnit ? 1m : Units.FirstOrDefault(u => u.Name == unitName)?.QtyInBase ?? 0;
        if (size <= 0 || unitName == UnitName || QtyInBase <= 0)
        {
            return;
        }

        ReceivedQty = Math.Round(ReceivedQty * QtyInBase / size, 3, MidpointRounding.AwayFromZero);
        CostPerUnit = Math.Round(CostPerUnit / QtyInBase * size, 2, MidpointRounding.AwayFromZero);
        UnitName = unitName;
        QtyInBase = size;
    }
}
