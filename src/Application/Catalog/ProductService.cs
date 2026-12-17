using Application.Common;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Catalog;

public interface IProductService
{
    Task<PagedResult<ProductListItemDto>> ListAsync(string? search, Guid? categoryId, bool lowStockOnly, int page, int pageSize, CancellationToken ct);
    Task<ProductDto> GetAsync(Guid id, CancellationToken ct);
    Task<ProductDto> CreateAsync(SaveProductRequest request, CancellationToken ct);
    Task<ProductDto> UpdateAsync(Guid id, SaveProductRequest request, CancellationToken ct);
    Task<IReadOnlyList<CounterProductDto>> LookupAsync(string? q, CancellationToken ct);

    /// <summary>"Did you mean": up to 3 active products whose name is most like q (trigram word similarity).</summary>
    Task<IReadOnlyList<CounterProductDto>> SuggestAsync(string? q, CancellationToken ct);
    Task<BarcodeLookupDto> ByBarcodeAsync(string code, CancellationToken ct);
    Task<GeneratedBarcodeDto> GenerateBarcodeAsync(CancellationToken ct);

    /// <summary>Products for barcode labels, in the order asked for; unknown ids are skipped. At most 200 ids.</summary>
    Task<IReadOnlyList<LabelProductDto>> ByIdsAsync(string? ids, CancellationToken ct);

    Task<BulkResultDto> SetCategoryAsync(BulkCategoryRequest request, CancellationToken ct);
}

public sealed class ProductService(
    IAppDbContext db,
    IPermissionService permissions,
    ICurrentUser currentUser,
    IValidator<SaveProductRequest> validator,
    IValidator<BulkCategoryRequest> bulkCategoryValidator,
    ICatalogVersion catalogVersion,
    TimeProvider clock) : IProductService
{
    public const int LookupLimit = 20;
    public const int MaxPageSize = 200;
    public const int MaxLabelIds = 200;
    public const int SuggestLimit = 3;
    public const int SuggestMinLength = 3;

    /// <summary>
    /// Lowest word_similarity(q, name) that counts as a suggestion. "chilimansi 80g" vs "Pancit Canton Chilimansi 60g"
    /// scores about 0.8; unrelated names score well under 0.3.
    /// </summary>
    public const double SuggestThreshold = 0.45;

    public async Task<PagedResult<ProductListItemDto>> ListAsync(
        string? search, Guid? categoryId, bool lowStockOnly, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = SearchPatterns.Contains(search);
            query = query.Where(p => EF.Functions.ILike(p.Name, pattern, SearchPatterns.Escape)
                                     || EF.Functions.ILike(p.Sku, pattern, SearchPatterns.Escape)
                                     || (p.Barcode != null && EF.Functions.ILike(p.Barcode, pattern, SearchPatterns.Escape)));
        }

        if (categoryId is { } cid)
        {
            query = query.Where(p => p.CategoryId == cid);
        }

        if (lowStockOnly)
        {
            query = query.Where(p => p.StockOnHand <= p.ReorderLevel);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new ProductListItemDto(
                p.Id, p.Name, p.Sku, p.Barcode, p.CategoryId, p.Category != null ? p.Category.Name : null,
                p.BaseUnit, p.StockOnHand, p.ReorderLevel, p.RetailPrice, p.CostPrice,
                p.Tiers.Count, p.Tiers.Min(t => (decimal?)t.Price), p.IsActive))
            .ToListAsync(ct);

        return new PagedResult<ProductListItemDto>(items, total, page, pageSize);
    }

    public async Task<ProductDto> GetAsync(Guid id, CancellationToken ct)
    {
        var product = await LoadAsync(id, tracking: false, ct) ?? throw new NotFoundException("Product not found.");
        return ToDto(product);
    }

    public async Task<ProductDto> CreateAsync(SaveProductRequest request, CancellationToken ct)
    {
        await permissions.AuthorizeAsync(PermissionKey.EditProducts, null, ct);
        await validator.ValidateAndThrowAsync(request, ct);
        await ProductRules.EnsureReferencesExistAsync(db, request, ct);
        await ProductRules.EnsureUniqueAsync(db, request, productId: null, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var product = new Product { Id = Guid.CreateVersion7(), CreatedAt = now };
        ProductRules.Apply(product, request, now);
        product.Units = request.Units.Select(ProductRules.ToUnit).ToList();
        product.Tiers = request.Tiers.Select(ProductRules.ToTier).ToList();

        var opening = request.OpeningStock ?? 0m;
        product.StockOnHand = opening;
        product.CatalogVersion = await catalogVersion.BumpAsync(ct);
        db.Products.Add(product);

        if (opening != 0)
        {
            db.StockMovements.Add(ProductRules.OpeningMovement(product.Id, opening, currentUser.UserId, now));
        }

        await SaveUniqueAsync(ct);
        return ToDto(product);
    }

    public async Task<ProductDto> UpdateAsync(Guid id, SaveProductRequest request, CancellationToken ct)
    {
        await permissions.AuthorizeAsync(PermissionKey.EditProducts, null, ct);
        await validator.ValidateAndThrowAsync(request, ct);

        var product = await LoadAsync(id, tracking: true, ct) ?? throw new NotFoundException("Product not found.");
        await ProductRules.EnsureReferencesExistAsync(db, request, ct);
        await ProductRules.EnsureUniqueAsync(db, request, id, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        ProductRules.Apply(product, request, now);
        product.CatalogVersion = await catalogVersion.BumpAsync(ct);

        // Replace units and tiers. Delete first so unique barcodes can move between rows.
        db.ProductUnits.RemoveRange(product.Units);
        db.PriceTiers.RemoveRange(product.Tiers);
        await db.SaveChangesAsync(ct);

        foreach (var unit in request.Units.Select(ProductRules.ToUnit))
        {
            unit.ProductId = product.Id;
            db.ProductUnits.Add(unit);
        }

        foreach (var tier in request.Tiers.Select(ProductRules.ToTier))
        {
            tier.ProductId = product.Id;
            db.PriceTiers.Add(tier);
        }

        await SaveUniqueAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<IReadOnlyList<CounterProductDto>> LookupAsync(string? q, CancellationToken ct)
    {
        var query = db.Products.AsNoTracking().Include(p => p.Tiers).Where(p => p.IsActive);
        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            var pattern = SearchPatterns.Contains(term);
            var code = Ean13.Normalize(term); // a typed 12-digit UPC-A matches its stored EAN-13
            query = query.Where(p => EF.Functions.ILike(p.Name, pattern, SearchPatterns.Escape)
                                     || EF.Functions.ILike(p.Sku, pattern, SearchPatterns.Escape)
                                     || p.Barcode == code || p.Units.Any(u => u.Barcode == code));
        }

        var products = await query.OrderBy(p => p.Name).Take(LookupLimit).AsSplitQuery().ToListAsync(ct);
        return products.Select(ToCounterDto).ToList();
    }

    public async Task<IReadOnlyList<CounterProductDto>> SuggestAsync(string? q, CancellationToken ct)
    {
        var term = q?.Trim() ?? "";
        if (term.Length < SuggestMinLength)
        {
            return [];
        }

        var products = await db.Products.AsNoTracking().Include(p => p.Tiers)
            .Where(p => p.IsActive && EF.Functions.TrigramsWordSimilarity(term, p.Name) > SuggestThreshold)
            .OrderByDescending(p => EF.Functions.TrigramsWordSimilarity(term, p.Name)).ThenBy(p => p.Name)
            .Take(SuggestLimit)
            .AsSplitQuery()
            .ToListAsync(ct);
        return products.Select(ToCounterDto).ToList();
    }

    public async Task<BarcodeLookupDto> ByBarcodeAsync(string code, CancellationToken ct)
    {
        // A scanned UPC-A arrives as 12 digits; products store its EAN-13 form (leading 0).
        code = Ean13.Normalize(code) ?? "";
        var product = await db.Products.AsNoTracking().Include(p => p.Tiers)
            .FirstOrDefaultAsync(p => p.IsActive && p.Barcode == code, ct);
        if (product is not null)
        {
            return new BarcodeLookupDto(ToCounterDto(product), product.BaseUnit, 1m);
        }

        var unit = await db.ProductUnits.AsNoTracking().FirstOrDefaultAsync(u => u.Barcode == code && u.Sellable, ct);
        if (unit is not null)
        {
            product = await db.Products.AsNoTracking().Include(p => p.Tiers)
                .FirstOrDefaultAsync(p => p.IsActive && p.Id == unit.ProductId, ct);
            if (product is not null)
            {
                return new BarcodeLookupDto(ToCounterDto(product), unit.Name, unit.QtyInBase);
            }
        }

        throw new NotFoundException($"No product has barcode {code}.");
    }

    public async Task<GeneratedBarcodeDto> GenerateBarcodeAsync(CancellationToken ct)
    {
        var prefix = Ean13.InStorePrefix + "%";
        var productCodes = await db.Products.AsNoTracking()
            .Where(p => p.Barcode != null && EF.Functions.Like(p.Barcode, prefix)).Select(p => p.Barcode!).ToListAsync(ct);
        var unitCodes = await db.ProductUnits.AsNoTracking()
            .Where(u => u.Barcode != null && EF.Functions.Like(u.Barcode, prefix)).Select(u => u.Barcode!).ToListAsync(ct);

        var used = productCodes.Concat(unitCodes).ToHashSet();
        var max = used
            .Where(c => c.Length == 13 && long.TryParse(c.AsSpan(3, 9), out _))
            .Select(c => long.Parse(c.AsSpan(3, 9)))
            .DefaultIfEmpty(0)
            .Max();

        var next = max + 1;
        while (used.Contains(Ean13.InStore(next)))
        {
            next++;
        }

        return new GeneratedBarcodeDto(Ean13.InStore(next));
    }

    public async Task<IReadOnlyList<LabelProductDto>> ByIdsAsync(string? ids, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.EditProducts, PermissionKey.ManageStock], allowPin: true, ct);

        var parsed = new List<Guid>();
        foreach (var part in (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Guid.TryParse(part, out var id))
            {
                throw new BadRequestException("ids", $"\"{part}\" is not a product id.");
            }

            if (!parsed.Contains(id))
            {
                parsed.Add(id);
            }
        }

        if (parsed.Count > MaxLabelIds)
        {
            throw new BadRequestException("ids", $"Ask for at most {MaxLabelIds} products at a time.");
        }

        if (parsed.Count == 0)
        {
            return [];
        }

        var products = await db.Products.AsNoTracking().Include(p => p.Tiers)
            .Where(p => parsed.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        return parsed
            .Where(products.ContainsKey)
            .Select(id => products[id])
            .Select(p => new LabelProductDto(p.Id, p.Name, p.Barcode, p.BaseUnit, p.RetailPrice,
                p.Tiers.OrderBy(t => t.Position).Select(ToTierDto).ToList()))
            .ToList();
    }

    public async Task<BulkResultDto> SetCategoryAsync(BulkCategoryRequest request, CancellationToken ct)
    {
        await permissions.AuthorizeAsync(PermissionKey.EditProducts, null, ct);
        await bulkCategoryValidator.ValidateAndThrowAsync(request, ct);

        if (request.CategoryId is { } categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
        {
            throw new BadRequestException("categoryId", "Category not found.");
        }

        var ids = request.ProductIds.Distinct().ToList();
        var now = clock.GetUtcNow().UtcDateTime;
        var version = await catalogVersion.BumpAsync(ct);
        var updated = await db.Products.Where(p => ids.Contains(p.Id)).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.CategoryId, request.CategoryId)
            .SetProperty(p => p.CatalogVersion, version)
            .SetProperty(p => p.UpdatedAt, now), ct);
        return new BulkResultDto(updated);
    }

    public static CounterProductDto ToCounterDto(Product p) => new(
        p.Id, p.Name, p.Sku, p.Barcode, p.BaseUnit, p.RetailPrice, p.ScPwdEligible, p.BasicNecessity, p.VatExempt,
        p.StockOnHand, p.Tiers.OrderBy(t => t.Position).Select(ToTierDto).ToList());

    public static PriceTierDto ToTierDto(PriceTier t) => new(t.Id, t.Position, t.Name, t.Mode, t.MinQty, t.Price);

    public static ProductDto ToDto(Product p) => new(
        p.Id, p.Name, p.Sku, p.Barcode, p.CategoryId, p.BaseUnit, p.CostPrice, p.RetailPrice, p.ReorderLevel, p.ReorderQty,
        p.TrackExpiry, p.ScPwdEligible, p.BasicNecessity, p.VatExempt, p.IsActive, p.StockOnHand,
        p.Units.OrderBy(u => u.QtyInBase).Select(u => new ProductUnitDto(u.Id, u.Name, u.QtyInBase, u.Barcode, u.Sellable)).ToList(),
        p.Tiers.OrderBy(t => t.Position).Select(ToTierDto).ToList(),
        p.PreferredSupplierId);

    private async Task<Product?> LoadAsync(Guid id, bool tracking, CancellationToken ct)
    {
        var query = db.Products.Include(p => p.Units).Include(p => p.Tiers).AsSplitQuery();
        if (!tracking)
        {
            query = query.AsNoTracking();
        }

        return await query.FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    /// <summary>Saves; a unique-index race on sku or barcode becomes a 409.</summary>
    private async Task SaveUniqueAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.GetType().Name == "PostgresException"
                                           && ex.InnerException.Message.Contains("23505"))
        {
            throw new ConflictException("The SKU or a barcode is already used by another product.");
        }
    }
}
