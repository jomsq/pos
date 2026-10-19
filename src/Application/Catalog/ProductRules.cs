using Application.Common;
using Contracts.Catalog;
using Contracts.Common;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Application.Catalog;

/// <summary>Mapping and database checks shared by product saves and the CSV import.</summary>
public static class ProductRules
{
    /// <summary>Copies the request's scalar fields onto the product (units and tiers are handled separately).</summary>
    public static void Apply(Product product, SaveProductRequest r, DateTime now)
    {
        product.Name = r.Name.Trim();
        product.Sku = r.Sku.Trim();
        product.Barcode = string.IsNullOrWhiteSpace(r.Barcode) ? null : r.Barcode.Trim();
        product.CategoryId = r.CategoryId;
        product.BaseUnit = r.BaseUnit.Trim();
        product.CostPrice = r.CostPrice;
        product.RetailPrice = r.RetailPrice;
        product.ReorderLevel = r.ReorderLevel;
        product.ReorderQty = r.ReorderQty;
        product.TrackExpiry = r.TrackExpiry;
        product.ScPwdEligible = r.ScPwdEligible;
        product.BasicNecessity = r.BasicNecessity;
        product.VatExempt = r.VatExempt;
        product.IsActive = r.IsActive;
        product.PreferredSupplierId = r.PreferredSupplierId;
        product.UpdatedAt = now;
    }

    public static ProductUnit ToUnit(ProductUnitDto u) => new()
    {
        Id = Guid.CreateVersion7(),
        Name = u.Name.Trim(),
        QtyInBase = u.QtyInBase,
        Barcode = string.IsNullOrWhiteSpace(u.Barcode) ? null : u.Barcode.Trim(),
        Sellable = u.Sellable,
    };

    public static PriceTier ToTier(PriceTierDto t) => new()
    {
        Id = Guid.CreateVersion7(),
        Position = t.Position,
        Name = t.Name.Trim(),
        Mode = t.Mode,
        MinQty = t.Mode == TierMode.MinQty ? t.MinQty : null,
        Price = t.Price,
    };

    /// <summary>The Opening movement for a new product's starting stock.</summary>
    public static StockMovement OpeningMovement(Guid productId, decimal qty, Guid? userId, DateTime now) => new()
    {
        Id = Guid.CreateVersion7(),
        ProductId = productId,
        Type = StockMovementType.Opening,
        RefType = "product",
        RefId = productId,
        RefNo = DocumentRefs.Opening,
        QtyIn = qty,
        BalanceAfter = qty,
        UserId = userId,
        CreatedAt = now,
    };

    /// <summary>400 categoryId / preferredSupplierId when the referenced row doesn't exist.</summary>
    public static async Task EnsureReferencesExistAsync(IAppDbContext db, SaveProductRequest request, CancellationToken ct)
    {
        if (request.CategoryId is { } categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
        {
            throw new BadRequestException("categoryId", "Category not found.");
        }

        if (request.PreferredSupplierId is { } supplierId && !await db.Suppliers.AnyAsync(s => s.Id == supplierId, ct))
        {
            throw new BadRequestException("preferredSupplierId", "Supplier not found.");
        }
    }

    /// <summary>True when another product already uses the SKU.</summary>
    public static Task<bool> SkuTakenAsync(IAppDbContext db, string sku, Guid? productId, CancellationToken ct)
    {
        var trimmed = sku.Trim();
        return db.Products.AnyAsync(p => p.Sku == trimmed && p.Id != productId, ct);
    }

    /// <summary>
    /// Which of the barcodes are already used, as a product barcode or a unit barcode, and by which products.
    /// Products whose id is <paramref name="excludeProductId"/> are ignored (the product being saved).
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, IReadOnlyList<Guid>>> TakenBarcodesAsync(
        IAppDbContext db, IReadOnlyCollection<string> codes, Guid? excludeProductId, CancellationToken ct)
    {
        if (codes.Count == 0)
        {
            return new Dictionary<string, IReadOnlyList<Guid>>();
        }

        var list = codes.Distinct().ToList();
        var rows = await db.Products.AsNoTracking()
            .Where(p => p.Id != excludeProductId && p.Barcode != null && list.Contains(p.Barcode))
            .Select(p => new { Code = p.Barcode!, p.Id })
            .Concat(db.ProductUnits.AsNoTracking()
                .Where(u => u.ProductId != excludeProductId && u.Barcode != null && list.Contains(u.Barcode))
                .Select(u => new { Code = u.Barcode!, Id = u.ProductId }))
            .ToListAsync(ct);

        return rows.GroupBy(r => r.Code).ToDictionary(g => g.Key, g => (IReadOnlyList<Guid>)g.Select(r => r.Id).Distinct().ToList());
    }

    /// <summary>409 when the SKU or a barcode of the request is used by another product.</summary>
    public static async Task EnsureUniqueAsync(IAppDbContext db, SaveProductRequest request, Guid? productId, CancellationToken ct)
    {
        if (await SkuTakenAsync(db, request.Sku, productId, ct))
        {
            throw new ConflictException($"Another product already uses SKU {request.Sku.Trim()}.");
        }

        var taken = await TakenBarcodesAsync(db, SaveProductRequestValidator.Barcodes(request), productId, ct);
        if (taken.Count > 0)
        {
            throw new ConflictException($"Barcode {taken.Keys.First()} is already used by another product.");
        }
    }
}
