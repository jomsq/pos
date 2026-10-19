using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;

namespace UI.Tests.Support;

/// <summary>Products, suppliers and POs from the Inventory and Suppliers designs.</summary>
public static class StockData
{
    public static readonly Guid SupplierId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    public static SupplierDto Luzon(int openPos = 2, string? email = "orders@luzon.example") =>
        new(SupplierId, "Luzon Grocery Distributors", "Noodles, canned, household", "0917 000 0000", email, "Tue + Fri", "30-day terms", null, true, openPos);

    /// <summary>Softdrink 1.5L: cost ₱63, 9 on hand, reorder level 24, sold by the case of 12.</summary>
    public static ProductDto Softdrink(bool trackExpiry = true) => Product("Softdrink 1.5L", "BEV-1500", "4801989111154", "bottle", 63m, 75m, 9, 24, 48,
        trackExpiry, new ProductUnitDto(Guid.NewGuid(), "case", 12, "4801989111222", true));

    public static ProductDto CornedBeef() => Product("Corned Beef 150g", "CAN-0150", "4800047010125", "can", 47.5m, 56m, 0, 24, 48,
        true, new ProductUnitDto(Guid.NewGuid(), "box", 24, null, false));

    public static ProductDto Product(string name, string sku, string? barcode, string unit, decimal cost, decimal retail, decimal stock,
        decimal reorderLevel, decimal reorderQty, bool trackExpiry, params ProductUnitDto[] units) =>
        new(Guid.NewGuid(), name, sku, barcode, null, unit, cost, retail, reorderLevel, reorderQty, trackExpiry, true, false, false, true, stock,
            units, [], SupplierId);

    public static CounterProductDto Counter(ProductDto p) =>
        new(p.Id, p.Name, p.Sku, p.Barcode, p.BaseUnit, p.RetailPrice, p.ScPwdEligible, p.BasicNecessity, p.VatExempt, p.StockOnHand, p.Tiers);

    public static StockAdjustmentDto Adjustment(ProductDto p, AdjustmentReason reason, decimal qty) =>
        new(Guid.NewGuid(), "ADJ-0088", p.Id, p.Name, p.BaseUnit, null, reason, qty, Math.Abs(qty) * p.CostPrice, null, DateTime.UtcNow, "Liza M.", "Liza M.");

    public static PriceTierDto MinQtyTier(int position, string name, decimal min, decimal price) => new(Guid.NewGuid(), position, name, TierMode.MinQty, min, price);

    public static PriceTierDto ManualTier(int position, string name, decimal price) => new(Guid.NewGuid(), position, name, TierMode.Manual, null, price);
}
