using System.ComponentModel.DataAnnotations;
using Contracts.Common;

namespace Contracts.Catalog;

public sealed record CategoryDto(Guid Id, string Name);

public sealed record SaveCategoryRequest([property: Required, StringLength(60)] string Name);

/// <summary>Price per base unit. Manual tiers have no minimum and are only applied by customer type or override.</summary>
public sealed record PriceTierDto(Guid? Id, int Position, string Name, TierMode Mode, decimal? MinQty, decimal Price);

/// <summary>A pack size, e.g. 1 box = 72 pcs, optionally with its own barcode.</summary>
public sealed record ProductUnitDto(Guid? Id, string Name, decimal QtyInBase, string? Barcode, bool Sellable);

public sealed record ProductListItemDto(
    Guid Id,
    string Name,
    string Sku,
    string? Barcode,
    Guid? CategoryId,
    string? CategoryName,
    string BaseUnit,
    decimal StockOnHand,
    decimal ReorderLevel,
    decimal RetailPrice,
    decimal CostPrice,
    int TierCount,
    decimal? LowestTierPrice,
    bool IsActive);

public sealed record ProductDto(
    Guid Id,
    string Name,
    string Sku,
    string? Barcode,
    Guid? CategoryId,
    string BaseUnit,
    decimal CostPrice,
    decimal RetailPrice,
    decimal ReorderLevel,
    decimal ReorderQty,
    bool TrackExpiry,
    bool ScPwdEligible,
    bool BasicNecessity,
    bool VatExempt,
    bool IsActive,
    decimal StockOnHand,
    IReadOnlyList<ProductUnitDto> Units,
    IReadOnlyList<PriceTierDto> Tiers,
    Guid? PreferredSupplierId = null);

public sealed record SaveProductRequest
{
    [Required, StringLength(120)]
    public string Name { get; init; } = "";

    [Required, StringLength(40)]
    public string Sku { get; init; } = "";

    [StringLength(14)]
    public string? Barcode { get; init; }

    public Guid? CategoryId { get; init; }

    [Required, StringLength(20)]
    public string BaseUnit { get; init; } = "pc";

    [Range(0, 9_999_999)]
    public decimal CostPrice { get; init; }

    [Range(0.01, 9_999_999)]
    public decimal RetailPrice { get; init; }

    [Range(0, 9_999_999)]
    public decimal ReorderLevel { get; init; }

    [Range(0, 9_999_999)]
    public decimal ReorderQty { get; init; }

    public bool TrackExpiry { get; init; }
    public bool ScPwdEligible { get; init; } = true;
    public bool BasicNecessity { get; init; }
    public bool VatExempt { get; init; }
    public bool IsActive { get; init; } = true;

    public Guid? PreferredSupplierId { get; init; }

    /// <summary>Only used when creating; stock is changed from Inventory afterwards.</summary>
    [Range(0, 9_999_999)]
    public decimal? OpeningStock { get; init; }

    public IReadOnlyList<ProductUnitDto> Units { get; init; } = [];

    [MaxLength(5)]
    public IReadOnlyList<PriceTierDto> Tiers { get; init; } = [];
}

/// <summary>What the counter needs to price a product.</summary>
public sealed record CounterProductDto(
    Guid Id,
    string Name,
    string Sku,
    string? Barcode,
    string BaseUnit,
    decimal RetailPrice,
    bool ScPwdEligible,
    bool BasicNecessity,
    bool VatExempt,
    decimal StockOnHand,
    IReadOnlyList<PriceTierDto> Tiers);

/// <summary>Result of a scan. QtyInBase is 1 for the piece barcode, or the pack size for a unit barcode.</summary>
public sealed record BarcodeLookupDto(CounterProductDto Product, string UnitName, decimal QtyInBase);

public sealed record GeneratedBarcodeDto(string Barcode);

public sealed record CustomerDto(Guid Id, string Name, CustomerType Type);

public sealed record BulkCategoryRequest(
    [property: Required, MinLength(1)] IReadOnlyList<Guid> ProductIds,
    Guid? CategoryId);
