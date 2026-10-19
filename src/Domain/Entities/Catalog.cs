using Contracts.Common;

namespace Domain.Entities;

public class Category
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class Product
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Sku { get; set; } = "";
    public string? Barcode { get; set; }
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public string BaseUnit { get; set; } = "pc";
    public decimal CostPrice { get; set; }
    public decimal RetailPrice { get; set; }
    public decimal ReorderLevel { get; set; }
    public decimal ReorderQty { get; set; }
    public bool TrackExpiry { get; set; }
    public bool ScPwdEligible { get; set; } = true;
    public bool BasicNecessity { get; set; }
    public bool VatExempt { get; set; }
    public bool IsActive { get; set; } = true;
    public decimal StockOnHand { get; set; }

    /// <summary>The store-wide catalog version at the time this product last changed, for offline delta syncs.</summary>
    public long CatalogVersion { get; set; }

    public Guid? PreferredSupplierId { get; set; }
    public Supplier? PreferredSupplier { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<ProductUnit> Units { get; set; } = [];
    public List<PriceTier> Tiers { get; set; } = [];
}

/// <summary>A pack size, e.g. 1 box = 72 pcs.</summary>
public class ProductUnit
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public string Name { get; set; } = "";
    public decimal QtyInBase { get; set; }
    public string? Barcode { get; set; }
    public bool Sellable { get; set; } = true;
}

public class PriceTier
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public int Position { get; set; }
    public string Name { get; set; } = "";
    public TierMode Mode { get; set; }
    public decimal? MinQty { get; set; }
    public decimal Price { get; set; }
}

public class Customer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public CustomerType Type { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

/// <summary>Stored as text; names match Contracts.Inventory.MovementType.</summary>
public enum StockMovementType
{
    Opening,
    Sale,
    Adjust,
    StockIn,
    CountVariance,
    WriteOff,

    /// <summary>Refunded items put back on the shelf (untracked: no lot).</summary>
    Return,
}

public class StockMovement
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public StockMovementType Type { get; set; }
    public string RefType { get; set; } = "";
    public Guid? RefId { get; set; }

    /// <summary>What the movement history shows: "SI 00000418", "PO-0229", "ADJ-0087 found", "COUNT #12", "OPENING".</summary>
    public string RefNo { get; set; } = "";

    public decimal QtyIn { get; set; }
    public decimal QtyOut { get; set; }
    public decimal BalanceAfter { get; set; }
    public Guid? UserId { get; set; }
    public DateTime CreatedAt { get; set; }
}
