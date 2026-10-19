using Contracts.Catalog;
using Contracts.Common;
using Pricing;

namespace UI.Features.Products;

/// <summary>
/// Editable state of the product form. Property names match <see cref="SaveProductRequest"/> so the
/// DataAnnotations on the DTO (checked by ContractValidator) and server errors land on the right fields.
/// </summary>
public sealed class ProductForm
{
    public const int MaxTiers = 5;

    public string Name { get; set; } = "";

    public string Sku { get; set; } = "";

    public string? Barcode { get; set; }

    public Guid? CategoryId { get; set; }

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

    /// <summary>Supplier the product is usually bought from (PO suggestions).</summary>
    public Guid? PreferredSupplierId { get; set; }

    public decimal? OpeningStock { get; set; }

    public List<UnitRow> Units { get; } = [];

    public List<TierRow> Tiers { get; } = [];

    public static ProductForm From(ProductDto p)
    {
        var form = new ProductForm
        {
            Name = p.Name,
            Sku = p.Sku,
            Barcode = p.Barcode,
            CategoryId = p.CategoryId,
            BaseUnit = p.BaseUnit,
            CostPrice = Money(p.CostPrice),
            RetailPrice = Money(p.RetailPrice),
            ReorderLevel = Trim(p.ReorderLevel),
            ReorderQty = Trim(p.ReorderQty),
            TrackExpiry = p.TrackExpiry,
            ScPwdEligible = p.ScPwdEligible,
            BasicNecessity = p.BasicNecessity,
            VatExempt = p.VatExempt,
            IsActive = p.IsActive,
            PreferredSupplierId = p.PreferredSupplierId,
        };
        form.Units.AddRange(p.Units.Select(u => new UnitRow { Id = u.Id, Name = u.Name, QtyInBase = Trim(u.QtyInBase), Barcode = u.Barcode, Sellable = u.Sellable }));
        form.Tiers.AddRange(p.Tiers.OrderBy(t => t.Position).Select(t => new TierRow { Id = t.Id, Name = t.Name, Mode = t.Mode, MinQty = t.MinQty is { } m ? Trim(m) : null, Price = Money(t.Price) }));
        return form;
    }

    /// <summary>12.000 → 12 so inputs don't show the database scale.</summary>
    private static decimal Trim(decimal value) => value / 1.000000000000000000000000000000000m;

    /// <summary>
    /// Same value, friendlier scale for the input: 13.2000 shows as 13.20, a weighted-average 13.2417 keeps its
    /// 4 decimals. Never rounds, so an untouched field is saved back unchanged.
    /// </summary>
    public static decimal Money(decimal value) => decimal.Round(value, 2) == value ? decimal.Round(value, 2) : Trim(value);

    public SaveProductRequest ToRequest(bool isNew) => new()
    {
        Name = Name.Trim(),
        Sku = Sku.Trim(),
        Barcode = string.IsNullOrWhiteSpace(Barcode) ? null : Barcode.Trim(),
        CategoryId = CategoryId,
        BaseUnit = BaseUnit.Trim(),
        CostPrice = CostPrice,
        RetailPrice = RetailPrice,
        ReorderLevel = ReorderLevel,
        ReorderQty = ReorderQty,
        TrackExpiry = TrackExpiry,
        ScPwdEligible = ScPwdEligible,
        BasicNecessity = BasicNecessity,
        VatExempt = VatExempt,
        IsActive = IsActive,
        PreferredSupplierId = PreferredSupplierId,
        OpeningStock = isNew ? OpeningStock : null,
        Units = Units.Select(u => new ProductUnitDto(u.Id, u.Name.Trim(), u.QtyInBase, string.IsNullOrWhiteSpace(u.Barcode) ? null : u.Barcode.Trim(), u.Sellable)).ToList(),
        Tiers = Tiers.Select((t, i) => new PriceTierDto(t.Id, i + 1, t.Name.Trim(), t.Mode, t.Mode == TierMode.MinQty ? t.MinQty : null, t.Price)).ToList(),
    };

    /// <summary>Margin on the selling price: (price − cost) ÷ price.</summary>
    public static decimal? Margin(decimal price, decimal cost) => price > 0 ? (price - cost) / price : null;

    /// <summary>Client checks that DataAnnotations cannot express (EAN-13 check digit, tier rows).</summary>
    public IEnumerable<(string Field, object Model, string Key)> Problems()
    {
        if (!string.IsNullOrWhiteSpace(Barcode) && !Ean13.IsValid(Barcode.Trim()))
        {
            yield return (nameof(Barcode), this, "ProductEdit.BarcodeInvalid");
        }

        foreach (var unit in Units)
        {
            if (string.IsNullOrWhiteSpace(unit.Name))
            {
                yield return (nameof(UnitRow.Name), unit, "ProductEdit.UnitNameRequired");
            }

            if (unit.QtyInBase <= 0)
            {
                yield return (nameof(UnitRow.QtyInBase), unit, "ProductEdit.UnitQtyInvalid");
            }

            if (!string.IsNullOrWhiteSpace(unit.Barcode) && !Ean13.IsValid(unit.Barcode.Trim()) && !IsGtin14(unit.Barcode.Trim()))
            {
                yield return (nameof(UnitRow.Barcode), unit, "ProductEdit.BarcodeInvalid");
            }
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tier in Tiers)
        {
            if (string.IsNullOrWhiteSpace(tier.Name))
            {
                yield return (nameof(TierRow.Name), tier, "ProductEdit.TierNameRequired");
            }
            else if (!names.Add(tier.Name.Trim()) || string.Equals(tier.Name.Trim(), TierResolver.RetailOverride, StringComparison.OrdinalIgnoreCase))
            {
                yield return (nameof(TierRow.Name), tier, "ProductEdit.TierNameDuplicate");
            }

            if (tier.Price <= 0)
            {
                yield return (nameof(TierRow.Price), tier, "ProductEdit.TierPriceInvalid");
            }

            if (tier.Mode == TierMode.MinQty && (tier.MinQty is null || tier.MinQty <= 0))
            {
                yield return (nameof(TierRow.MinQty), tier, "ProductEdit.TierMinInvalid");
            }
        }
    }

    /// <summary>Case barcodes are often 14-digit GTIN-14 (same check digit rule).</summary>
    private static bool IsGtin14(string code)
    {
        if (code.Length != 14 || !code.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < 13; i++)
        {
            sum += (code[i] - '0') * (i % 2 == 0 ? 3 : 1);
        }

        return (10 - sum % 10) % 10 == code[13] - '0';
    }
}

public sealed class UnitRow
{
    public Guid Key { get; } = Guid.NewGuid();

    public Guid? Id { get; set; }

    public string Name { get; set; } = "";

    public decimal QtyInBase { get; set; } = 12;

    public string? Barcode { get; set; }

    public bool Sellable { get; set; } = true;
}

public sealed class TierRow
{
    public Guid Key { get; } = Guid.NewGuid();

    public Guid? Id { get; set; }

    public string Name { get; set; } = "";

    public TierMode Mode { get; set; } = TierMode.MinQty;

    public decimal? MinQty { get; set; }

    public decimal Price { get; set; }
}
