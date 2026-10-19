using Contracts.Catalog;
using Contracts.Inventory;
using Pricing;

namespace UI.Features.Suppliers;

/// <summary>
/// Editable purchase order. Property names match <see cref="SavePurchaseOrderRequest"/> so DataAnnotations on the DTO
/// and server field errors ("lines[1].orderedQty") land on the right inputs.
/// </summary>
public sealed class PoForm
{
    public Guid? SupplierId { get; set; }

    public DateOnly? ExpectedDate { get; set; }

    public string? Note { get; set; }

    public List<PoRow> Lines { get; } = [];

    public decimal Total => Lines.Sum(l => l.LineTotal);

    public SavePurchaseOrderRequest ToRequest() => new()
    {
        SupplierId = SupplierId ?? Guid.Empty,
        ExpectedDate = ExpectedDate,
        Note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(),
        Lines = Lines.Select(l => new SavePurchaseOrderLineRequest(l.ProductId, l.UnitName, l.OrderedQty, l.CostPerUnit, l.Note)).ToList(),
    };

    public IEnumerable<(string Field, object Model, string Key)> Problems()
    {
        if (SupplierId is null || SupplierId == Guid.Empty)
        {
            yield return (nameof(SupplierId), this, "Po.SupplierRequired");
        }

        foreach (var line in Lines)
        {
            if (line.OrderedQty <= 0)
            {
                yield return (nameof(PoRow.OrderedQty), line, "Po.QtyInvalid");
            }

            if (line.CostPerUnit < 0)
            {
                yield return (nameof(PoRow.CostPerUnit), line, "Po.CostInvalid");
            }
        }
    }

    public static PoRow RowFor(ProductDto product, string unitName, decimal qtyInBase, decimal qty, string? note = null) => new()
    {
        ProductId = product.Id,
        ProductName = product.Name,
        Sku = product.Sku,
        BaseUnit = product.BaseUnit,
        Units = product.Units,
        UnitName = unitName,
        QtyInBase = qtyInBase,
        OrderedQty = qty,
        CostPerUnit = Math.Round(product.CostPrice * qtyInBase, 2, MidpointRounding.AwayFromZero),
        StockOnHand = product.StockOnHand,
        ReorderLevel = product.ReorderLevel,
        Note = note,
    };

    /// <summary>Largest pack the product comes in (the base unit when there is none), as suggestions use.</summary>
    public static (string Unit, decimal Size) LargestUnit(ProductDto product)
    {
        var biggest = product.Units.Where(u => u.QtyInBase > 1).OrderByDescending(u => u.QtyInBase).FirstOrDefault();
        return biggest is null ? (product.BaseUnit, 1) : (biggest.Name, biggest.QtyInBase);
    }

    /// <summary>Purchase units to reach the reorder qty (<see cref="ReorderMath"/>), at least one.</summary>
    public static decimal SuggestedQty(ProductDto product, decimal size) =>
        Math.Max(1, ReorderMath.SuggestPurchaseUnits(product.StockOnHand, product.ReorderLevel, product.ReorderQty, size));
}

/// <summary>One product on the PO; quantity and cost are per purchase unit.</summary>
public sealed class PoRow
{
    public Guid Key { get; } = Guid.NewGuid();

    public Guid ProductId { get; init; }

    public string ProductName { get; init; } = "";

    public string Sku { get; set; } = "";

    public string? BaseUnit { get; set; }

    public IReadOnlyList<ProductUnitDto> Units { get; set; } = [];

    public string UnitName { get; set; } = "pc";

    public decimal QtyInBase { get; set; } = 1;

    public decimal OrderedQty { get; set; }

    public decimal ReceivedQty { get; init; }

    public decimal CostPerUnit { get; set; }

    public decimal StockOnHand { get; set; }

    public decimal ReorderLevel { get; set; }

    public string? Note { get; set; }

    public decimal LineTotal => CartCalculator.LineTotal(OrderedQty, CostPerUnit);

    public bool IsOut => StockOnHand <= 0;

    public bool IsLow => !IsOut && StockOnHand < ReorderLevel;

    /// <summary>
    /// Switches the purchase unit. The quantity keeps its meaning (4 boxes → 288 pcs) and the cost per base unit
    /// stays the same.
    /// </summary>
    public void SetUnit(string unitName)
    {
        var size = unitName == BaseUnit ? 1m : Units.FirstOrDefault(u => u.Name == unitName)?.QtyInBase ?? 0;
        if (size <= 0 || unitName == UnitName || QtyInBase <= 0)
        {
            return;
        }

        OrderedQty = Math.Round(OrderedQty * QtyInBase / size, 3, MidpointRounding.AwayFromZero);
        CostPerUnit = Math.Round(CostPerUnit / QtyInBase * size, 2, MidpointRounding.AwayFromZero);
        UnitName = unitName;
        QtyInBase = size;
    }
}
