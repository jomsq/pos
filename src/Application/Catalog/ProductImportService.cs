using System.Globalization;
using Application.Common;
using Contracts.Catalog;
using Contracts.Common;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Application.Catalog;

public interface IProductImportService
{
    /// <summary>The header plus two example rows.</summary>
    CsvFile Template();

    /// <summary>Every product (active or not), sorted by name, in the template's columns. Needs EditProducts.</summary>
    Task<CsvFile> ExportAsync(CancellationToken ct);

    /// <summary>What an import of the file would do. Nothing is saved. Needs EditProducts.</summary>
    Task<ImportPreviewDto> PreviewAsync(Stream file, CancellationToken ct);

    /// <summary>Imports the file all-or-nothing: any file or row error is a 400 keyed "file" / "line N". Needs EditProducts.</summary>
    Task<ImportResultDto> ImportAsync(Stream file, CancellationToken ct);
}

public sealed class ProductImportService(
    IAppDbContext db,
    IPermissionService permissions,
    ICurrentUser currentUser,
    IValidator<SaveProductRequest> validator,
    ICatalogVersion catalogVersion,
    TimeProvider clock,
    ILogger<ProductImportService> logger) : IProductImportService
{
    public const string OpeningStockIgnored = "opening stock ignored for existing products";

    public CsvFile Template()
    {
        var pancit = Row(new Dictionary<string, string>
        {
            [ProductCsv.Sku] = "SAMPLE-0001",
            [ProductCsv.Name] = "Pancit Canton Chilimansi 60g",
            [ProductCsv.Category] = "Noodles",
            [ProductCsv.BaseUnit] = "pc",
            [ProductCsv.CostPrice] = "13.20",
            [ProductCsv.RetailPrice] = "16.00",
            [ProductCsv.ReorderLevel] = "144",
            [ProductCsv.ReorderQty] = "288",
            [ProductCsv.TrackExpiry] = "no",
            [ProductCsv.ScPwdEligible] = "yes",
            [ProductCsv.BasicNecessity] = "yes",
            [ProductCsv.VatExempt] = "no",
            [ProductCsv.Active] = "yes",
            [ProductCsv.OpeningStock] = "0",
            [ProductCsv.TierName(1)] = "Wholesale 1",
            [ProductCsv.TierMinQty(1)] = "12",
            [ProductCsv.TierPrice(1)] = "15.00",
            [ProductCsv.TierName(2)] = "Per Box (72)",
            [ProductCsv.TierMinQty(2)] = "72",
            [ProductCsv.TierPrice(2)] = "14.25",
            [ProductCsv.TierName(3)] = "Dealer",
            [ProductCsv.TierPrice(3)] = "14.00",
            [ProductCsv.UnitName(1)] = "box",
            [ProductCsv.UnitQty(1)] = "72",
            [ProductCsv.UnitSellable(1)] = "yes",
        });
        var rice = Row(new Dictionary<string, string>
        {
            [ProductCsv.Sku] = "SAMPLE-0002",
            [ProductCsv.Name] = "Rice, Well-milled",
            [ProductCsv.Category] = "Rice + grains",
            [ProductCsv.BaseUnit] = "kg",
            [ProductCsv.CostPrice] = "44.00",
            [ProductCsv.RetailPrice] = "52.00",
            [ProductCsv.ReorderLevel] = "100",
            [ProductCsv.ReorderQty] = "250",
            [ProductCsv.TrackExpiry] = "no",
            [ProductCsv.ScPwdEligible] = "yes",
            [ProductCsv.BasicNecessity] = "yes",
            [ProductCsv.VatExempt] = "no",
            [ProductCsv.Active] = "yes",
            [ProductCsv.OpeningStock] = "0",
            [ProductCsv.TierName(1)] = "Per Sack (25 kg)",
            [ProductCsv.TierMinQty(1)] = "25",
            [ProductCsv.TierPrice(1)] = "49.00",
        });
        return new CsvFile("products-template.csv", CsvFiles.Write(ProductCsv.Columns, [pancit, rice]));

        static IReadOnlyList<string?> Row(Dictionary<string, string> cells) =>
            ProductCsv.Columns.Select(c => (string?)cells.GetValueOrDefault(c, "")).ToList();
    }

    public async Task<CsvFile> ExportAsync(CancellationToken ct)
    {
        await permissions.AuthorizeAsync(PermissionKey.EditProducts, null, ct);
        var products = await db.Products.AsNoTracking()
            .Include(p => p.Units).Include(p => p.Tiers).Include(p => p.Category).Include(p => p.PreferredSupplier)
            .OrderBy(p => p.Name).ThenBy(p => p.Sku)
            .AsSplitQuery()
            .ToListAsync(ct);

        var rows = products.Select(p =>
        {
            var cells = new Dictionary<string, string?>
            {
                [ProductCsv.Sku] = CsvFiles.Text(p.Sku),
                [ProductCsv.Name] = CsvFiles.Text(p.Name),
                [ProductCsv.Barcode] = CsvFiles.Text(p.Barcode),
                [ProductCsv.Category] = CsvFiles.Text(p.Category?.Name),
                [ProductCsv.BaseUnit] = CsvFiles.Text(p.BaseUnit),
                [ProductCsv.CostPrice] = CsvFiles.Cost(p.CostPrice),
                [ProductCsv.RetailPrice] = CsvFiles.Money(p.RetailPrice),
                [ProductCsv.ReorderLevel] = CsvFiles.Qty(p.ReorderLevel),
                [ProductCsv.ReorderQty] = CsvFiles.Qty(p.ReorderQty),
                [ProductCsv.PreferredSupplier] = CsvFiles.Text(p.PreferredSupplier?.Name),
                [ProductCsv.TrackExpiry] = CsvFiles.Bool(p.TrackExpiry),
                [ProductCsv.ScPwdEligible] = CsvFiles.Bool(p.ScPwdEligible),
                [ProductCsv.BasicNecessity] = CsvFiles.Bool(p.BasicNecessity),
                [ProductCsv.VatExempt] = CsvFiles.Bool(p.VatExempt),
                [ProductCsv.Active] = CsvFiles.Bool(p.IsActive),
            };

            var n = 1;
            foreach (var tier in p.Tiers.OrderBy(t => t.Position).Take(ProductCsv.TierColumns))
            {
                cells[ProductCsv.TierName(n)] = CsvFiles.Text(tier.Name);
                cells[ProductCsv.TierMinQty(n)] = tier.Mode == TierMode.MinQty && tier.MinQty is { } min ? CsvFiles.Qty(min) : "";
                cells[ProductCsv.TierPrice(n)] = CsvFiles.Money(tier.Price);
                n++;
            }

            n = 1;
            foreach (var unit in p.Units.OrderBy(u => u.QtyInBase).ThenBy(u => u.Name).Take(ProductCsv.UnitColumns))
            {
                cells[ProductCsv.UnitName(n)] = CsvFiles.Text(unit.Name);
                cells[ProductCsv.UnitQty(n)] = CsvFiles.Qty(unit.QtyInBase);
                cells[ProductCsv.UnitBarcode(n)] = CsvFiles.Text(unit.Barcode);
                cells[ProductCsv.UnitSellable(n)] = CsvFiles.Bool(unit.Sellable);
                n++;
            }

            return (IReadOnlyList<string?>)ProductCsv.Columns.Select(c => cells.GetValueOrDefault(c)).ToList();
        });

        var date = CsvFiles.Date(StoreTime.Today(clock));
        return new CsvFile($"products-{date}.csv", CsvFiles.Write(ProductCsv.Columns, rows));
    }

    public async Task<ImportPreviewDto> PreviewAsync(Stream file, CancellationToken ct)
    {
        await permissions.AuthorizeAsync(PermissionKey.EditProducts, null, ct);
        var plan = await PlanAsync(await ReadAllAsync(file, ct), ct);
        return plan.ToPreview();
    }

    public async Task<ImportResultDto> ImportAsync(Stream file, CancellationToken ct)
    {
        await permissions.AuthorizeAsync(PermissionKey.EditProducts, null, ct);
        var plan = await PlanAsync(await ReadAllAsync(file, ct), ct);

        var errors = new Dictionary<string, string[]>();
        if (plan.FileErrors.Count > 0)
        {
            errors["file"] = plan.FileErrors.ToArray();
        }

        foreach (var row in plan.Rows.Where(r => r.Errors.Count > 0))
        {
            errors[$"line {row.LineNo}"] = row.Errors.ToArray();
        }

        if (errors.Count > 0)
        {
            throw new BadRequestException(errors, "The file has errors. Nothing was imported.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var usedNewCategories = plan.UsedNewCategories();
        foreach (var (name, id) in usedNewCategories)
        {
            db.Categories.Add(new Category { Id = id, Name = name, CreatedAt = now });
        }

        var updates = plan.Rows.Where(r => r.Action == ImportAction.Update).ToList();
        var updateIds = updates.Select(r => r.Existing!.Id).ToList();
        var tracked = await db.Products.Include(p => p.Units).Include(p => p.Tiers)
            .Where(p => updateIds.Contains(p.Id)).AsSplitQuery().ToDictionaryAsync(p => p.Id, ct);

        // Remove replaced units and tiers first, so barcodes and positions can move between rows.
        foreach (var row in updates)
        {
            var product = tracked[row.Existing!.Id];
            if (row.ReplaceUnits)
            {
                db.ProductUnits.RemoveRange(product.Units);
            }

            if (row.ReplaceTiers)
            {
                db.PriceTiers.RemoveRange(product.Tiers);
            }
        }

        await SaveUniqueAsync(ct);

        foreach (var row in updates)
        {
            var product = tracked[row.Existing!.Id];
            ProductRules.Apply(product, row.Request!, now);
            if (row.ReplaceUnits)
            {
                foreach (var unit in row.Request!.Units.Select(ProductRules.ToUnit))
                {
                    unit.ProductId = product.Id;
                    db.ProductUnits.Add(unit);
                }
            }

            if (row.ReplaceTiers)
            {
                foreach (var tier in row.Request!.Tiers.Select(ProductRules.ToTier))
                {
                    tier.ProductId = product.Id;
                    db.PriceTiers.Add(tier);
                }
            }
        }

        var creates = plan.Rows.Where(r => r.Action == ImportAction.Create).ToList();

        // One catalog-version bump for the whole import; every created or updated product is stamped with it
        // so an offline terminal pulls them in its next delta.
        var version = updates.Count + creates.Count > 0 ? await catalogVersion.BumpAsync(ct) : 0L;
        foreach (var row in updates)
        {
            tracked[row.Existing!.Id].CatalogVersion = version;
        }

        foreach (var row in creates)
        {
            var request = row.Request!;
            var product = new Product { Id = Guid.CreateVersion7(), CreatedAt = now, CatalogVersion = version };
            ProductRules.Apply(product, request, now);
            product.Units = request.Units.Select(ProductRules.ToUnit).ToList();
            product.Tiers = request.Tiers.Select(ProductRules.ToTier).ToList();
            var opening = request.OpeningStock ?? 0m;
            product.StockOnHand = opening;
            db.Products.Add(product);
            if (opening != 0)
            {
                db.StockMovements.Add(ProductRules.OpeningMovement(product.Id, opening, currentUser.UserId, now));
            }
        }

        await SaveUniqueAsync(ct);
        await tx.CommitAsync(ct);

        var unchanged = plan.Rows.Count(r => r.Action == ImportAction.Unchanged);
        logger.LogInformation("Product import by {UserId}: {Created} created, {Updated} updated, {Unchanged} unchanged, {Categories} new categories",
            currentUser.UserId, creates.Count, updates.Count, unchanged, usedNewCategories.Count);
        return new ImportResultDto(creates.Count, updates.Count, unchanged, usedNewCategories.Select(c => c.Name).ToList());
    }

    private static async Task<byte[]> ReadAllAsync(Stream file, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await file.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > ProductCsv.MaxBytes)
            {
                break; // ProductCsv.Read reports the size as a file error.
            }
        }

        return buffer.ToArray();
    }

    private async Task SaveUniqueAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            throw new ConflictException("A SKU, barcode or category was just used by someone else. Preview the file again.");
        }
    }

    // ---- Planning: what each row would do ----

    private sealed class RowPlan(int lineNo)
    {
        public int LineNo { get; } = lineNo;
        public string? Sku { get; set; }
        public string? Name { get; set; }
        public Product? Existing { get; set; }
        public SaveProductRequest? Request { get; set; }
        public bool ReplaceTiers { get; set; }
        public bool ReplaceUnits { get; set; }
        public string? NewCategory { get; set; }
        public List<string> Errors { get; } = [];
        public List<string> Changes { get; } = [];
        public List<string> Notes { get; } = [];

        public ImportAction Action => Errors.Count > 0 ? ImportAction.Error
            : Existing is null ? ImportAction.Create
            : Changes.Count > 0 ? ImportAction.Update
            : ImportAction.Unchanged;

        public ImportRowResultDto ToDto() => new(LineNo, Sku, Name, Action, Errors, [.. Changes, .. Notes]);
    }

    private sealed record Plan(
        IReadOnlyList<string> FileErrors,
        IReadOnlyList<RowPlan> Rows,
        IReadOnlyDictionary<string, (string Name, Guid Id)> NewCategories)
    {
        public List<(string Name, Guid Id)> UsedNewCategories() =>
            Rows.Where(r => r.NewCategory is not null && r.Action is not ImportAction.Error)
                .Select(r => NewCategories[r.NewCategory!.ToLowerInvariant()])
                .Distinct()
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        public ImportPreviewDto ToPreview() => new(
            Rows.Count,
            Rows.Count(r => r.Action == ImportAction.Create),
            Rows.Count(r => r.Action == ImportAction.Update),
            Rows.Count(r => r.Action == ImportAction.Unchanged),
            Rows.Count(r => r.Action == ImportAction.Error),
            FileErrors,
            UsedNewCategories().Select(c => c.Name).ToList(),
            Rows.Select(r => r.ToDto()).ToList());
    }

    private async Task<Plan> PlanAsync(byte[] bytes, CancellationToken ct)
    {
        var file = ProductCsv.Read(bytes);
        if (file.FileErrors.Count > 0)
        {
            return new Plan(file.FileErrors, [], new Dictionary<string, (string, Guid)>());
        }

        var skus = file.Rows.Select(r => r.Get(ProductCsv.Sku)).OfType<string>().Distinct().ToList();
        var existing = await db.Products.AsNoTracking().Include(p => p.Units).Include(p => p.Tiers)
            .Where(p => skus.Contains(p.Sku)).AsSplitQuery().ToDictionaryAsync(p => p.Sku, StringComparer.Ordinal, ct);
        var categories = await db.Categories.AsNoTracking().ToListAsync(ct);
        var categoryByName = categories.GroupBy(c => c.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var categoryNames = categories.ToDictionary(c => c.Id, c => c.Name);
        var suppliers = await db.Suppliers.AsNoTracking().ToListAsync(ct);
        var supplierByName = suppliers.GroupBy(s => s.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var supplierNames = suppliers.ToDictionary(s => s.Id, s => s.Name);
        var newCategories = new Dictionary<string, (string Name, Guid Id)>();

        var rows = new List<RowPlan>();
        foreach (var csvRow in file.Rows)
        {
            var row = new RowPlan(csvRow.LineNo) { Sku = csvRow.Get(ProductCsv.Sku) };
            row.Existing = row.Sku is { } sku ? existing.GetValueOrDefault(sku) : null;
            row.Name = csvRow.Get(ProductCsv.Name) ?? row.Existing?.Name;
            BuildRequest(csvRow, row, categoryByName, supplierByName, newCategories);
            rows.Add(row);
        }

        // Duplicate SKUs in the file are an error on every copy.
        foreach (var group in rows.Where(r => r.Sku is not null).GroupBy(r => r.Sku!, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            var lines = string.Join(", ", group.Select(r => r.LineNo));
            foreach (var row in group)
            {
                row.Errors.Add($"SKU {group.Key} appears more than once in the file (lines {lines}).");
            }
        }

        await CheckBarcodesAsync(rows, ct);

        foreach (var row in rows.Where(r => r.Errors.Count == 0 && r.Request is not null))
        {
            var result = await validator.ValidateAsync(row.Request!, ct);
            row.Errors.AddRange(result.Errors.Select(e => $"{Column(e.PropertyName)}: {e.ErrorMessage}").Distinct());
            if (row.Errors.Count == 0 && row.Existing is not null)
            {
                row.Changes.AddRange(Differences(row.Existing, row, categoryNames, supplierNames, newCategories));
            }
        }

        return new Plan([], rows, newCategories);
    }

    private static void BuildRequest(
        ProductCsvRow csv,
        RowPlan row,
        IReadOnlyDictionary<string, Category> categoryByName,
        IReadOnlyDictionary<string, Supplier> supplierByName,
        Dictionary<string, (string Name, Guid Id)> newCategories)
    {
        var current = row.Existing;
        if (row.Sku is null)
        {
            row.Errors.Add("sku: required.");
        }

        if (row.Name is null)
        {
            row.Errors.Add("name: required for a new product.");
        }

        decimal? Number(string column)
        {
            if (csv.Get(column) is not { } text)
            {
                return null;
            }

            if (ProductCsv.TryParseNumber(text, out var value))
            {
                return value;
            }

            row.Errors.Add($"{column}: \"{text}\" is not a number.");
            return null;
        }

        bool? Flag(string column)
        {
            if (csv.Get(column) is not { } text)
            {
                return null;
            }

            if (ProductCsv.TryParseBool(text, out var value))
            {
                return value;
            }

            row.Errors.Add($"{column}: \"{text}\" is not yes or no.");
            return null;
        }

        var retail = Number(ProductCsv.RetailPrice) ?? current?.RetailPrice;
        if (retail is null && csv.Get(ProductCsv.RetailPrice) is null)
        {
            row.Errors.Add("retail_price: required for a new product.");
        }

        Guid? categoryId = current?.CategoryId;
        if (csv.Get(ProductCsv.Category) is { } categoryName)
        {
            if (categoryByName.TryGetValue(categoryName.ToLowerInvariant(), out var category))
            {
                categoryId = category.Id;
            }
            else if (categoryName.Length > 60)
            {
                row.Errors.Add("category: at most 60 characters.");
            }
            else
            {
                var key = categoryName.ToLowerInvariant();
                if (!newCategories.TryGetValue(key, out var created))
                {
                    created = (categoryName, Guid.CreateVersion7());
                    newCategories[key] = created;
                }

                categoryId = created.Id;
                row.NewCategory = categoryName;
            }
        }

        Guid? supplierId = current?.PreferredSupplierId;
        if (csv.Get(ProductCsv.PreferredSupplier) is { } supplierName)
        {
            if (supplierByName.TryGetValue(supplierName.ToLowerInvariant(), out var supplier))
            {
                supplierId = supplier.Id;
            }
            else
            {
                row.Errors.Add($"preferred_supplier: no supplier named \"{supplierName}\".");
            }
        }

        var cost = Number(ProductCsv.CostPrice);
        var reorderLevel = Number(ProductCsv.ReorderLevel);
        var reorderQty = Number(ProductCsv.ReorderQty);
        var opening = Number(ProductCsv.OpeningStock);
        var trackExpiry = Flag(ProductCsv.TrackExpiry);
        var scPwd = Flag(ProductCsv.ScPwdEligible);
        var bnpc = Flag(ProductCsv.BasicNecessity);
        var vatExempt = Flag(ProductCsv.VatExempt);
        var active = Flag(ProductCsv.Active);

        // Tiers: any tier cell filled replaces every tier with the row's tiers; none keeps the current ones.
        var tiers = new List<PriceTierDto>();
        row.ReplaceTiers = Enumerable.Range(1, ProductCsv.TierColumns).Any(n => csv.AnyFilled(ProductCsv.TierCells(n)));
        if (row.ReplaceTiers)
        {
            for (var n = 1; n <= ProductCsv.TierColumns; n++)
            {
                if (!csv.AnyFilled(ProductCsv.TierCells(n)))
                {
                    continue;
                }

                var name = csv.Get(ProductCsv.TierName(n));
                var min = Number(ProductCsv.TierMinQty(n));
                var price = Number(ProductCsv.TierPrice(n));
                if (name is null || (price is null && csv.Get(ProductCsv.TierPrice(n)) is null))
                {
                    row.Errors.Add($"tier{n}: needs a name and a price.");
                    continue;
                }

                if (price is { } p)
                {
                    tiers.Add(min is { } m
                        ? new PriceTierDto(null, n, name, TierMode.MinQty, m, p)
                        : new PriceTierDto(null, n, name, TierMode.Manual, null, p));
                }
            }
        }
        else if (current is not null)
        {
            tiers = current.Tiers.OrderBy(t => t.Position).Select(ProductService.ToTierDto).ToList();
        }

        var units = new List<ProductUnitDto>();
        row.ReplaceUnits = Enumerable.Range(1, ProductCsv.UnitColumns).Any(n => csv.AnyFilled(ProductCsv.UnitCells(n)));
        if (row.ReplaceUnits)
        {
            for (var n = 1; n <= ProductCsv.UnitColumns; n++)
            {
                if (!csv.AnyFilled(ProductCsv.UnitCells(n)))
                {
                    continue;
                }

                var name = csv.Get(ProductCsv.UnitName(n));
                var qty = Number(ProductCsv.UnitQty(n));
                var sellable = Flag(ProductCsv.UnitSellable(n)) ?? true;
                if (name is null || (qty is null && csv.Get(ProductCsv.UnitQty(n)) is null))
                {
                    row.Errors.Add($"unit{n}: needs a name and a quantity.");
                    continue;
                }

                if (qty is { } q)
                {
                    units.Add(new ProductUnitDto(null, name, q, csv.Get(ProductCsv.UnitBarcode(n)), sellable));
                }
            }
        }
        else if (current is not null)
        {
            units = current.Units.OrderBy(u => u.QtyInBase)
                .Select(u => new ProductUnitDto(u.Id, u.Name, u.QtyInBase, u.Barcode, u.Sellable)).ToList();
        }

        if (current is not null && opening is { } o && o != 0)
        {
            row.Notes.Add(OpeningStockIgnored);
        }

        row.Request = new SaveProductRequest
        {
            Sku = row.Sku ?? "",
            Name = row.Name ?? "",
            Barcode = csv.Get(ProductCsv.Barcode) ?? current?.Barcode,
            CategoryId = categoryId,
            BaseUnit = csv.Get(ProductCsv.BaseUnit) ?? current?.BaseUnit ?? "pc",
            CostPrice = cost ?? current?.CostPrice ?? 0m,
            RetailPrice = retail ?? 0m,
            ReorderLevel = reorderLevel ?? current?.ReorderLevel ?? 0m,
            ReorderQty = reorderQty ?? current?.ReorderQty ?? 0m,
            TrackExpiry = trackExpiry ?? current?.TrackExpiry ?? false,
            ScPwdEligible = scPwd ?? current?.ScPwdEligible ?? true,
            BasicNecessity = bnpc ?? current?.BasicNecessity ?? false,
            VatExempt = vatExempt ?? current?.VatExempt ?? false,
            IsActive = active ?? current?.IsActive ?? true,
            PreferredSupplierId = supplierId,
            OpeningStock = current is null ? opening : null,
            Units = units,
            Tiers = tiers,
        };
    }

    /// <summary>Barcodes used by another product or unit, or twice in the file, are row errors.</summary>
    private async Task CheckBarcodesAsync(List<RowPlan> rows, CancellationToken ct)
    {
        var byRow = rows.Where(r => r.Request is not null)
            .Select(r => (Row: r, Codes: SaveProductRequestValidator.Barcodes(r.Request!).Distinct().ToList()))
            .ToList();

        foreach (var group in byRow.SelectMany(x => x.Codes.Select(c => (x.Row, Code: c))).GroupBy(x => x.Code).Where(g => g.Count() > 1))
        {
            var lines = string.Join(", ", group.Select(x => x.Row.LineNo));
            foreach (var (row, code) in group)
            {
                row.Errors.Add($"barcode {code} appears more than once in the file (lines {lines}).");
            }
        }

        var allCodes = byRow.SelectMany(x => x.Codes).Distinct().ToList();
        var taken = await ProductRules.TakenBarcodesAsync(db, allCodes, null, ct);
        foreach (var (row, codes) in byRow)
        {
            foreach (var code in codes)
            {
                if (taken.TryGetValue(code, out var owners) && owners.Any(id => id != row.Existing?.Id))
                {
                    row.Errors.Add($"barcode {code} is already used by another product.");
                }
            }
        }
    }

    /// <summary>Readable differences, e.g. "retail_price 16.00 → 17.00".</summary>
    private static IEnumerable<string> Differences(
        Product p,
        RowPlan row,
        IReadOnlyDictionary<Guid, string> categoryNames,
        IReadOnlyDictionary<Guid, string> supplierNames,
        IReadOnlyDictionary<string, (string Name, Guid Id)> newCategories)
    {
        var r = row.Request!;
        string Category(Guid? id) => id is { } x
            ? categoryNames.GetValueOrDefault(x) ?? newCategories.Values.FirstOrDefault(c => c.Id == x).Name ?? ""
            : "(none)";
        string Supplier(Guid? id) => id is { } x ? supplierNames.GetValueOrDefault(x, "") : "(none)";

        IEnumerable<string> Text(string column, string? before, string? after) =>
            string.Equals(before ?? "", after ?? "", StringComparison.Ordinal) ? [] : [$"{column} {Show(before)} → {Show(after)}"];
        IEnumerable<string> Money(string column, decimal before, decimal after) =>
            before == after ? [] : [$"{column} {CsvFiles.Money(before)} → {CsvFiles.Money(after)}"];
        IEnumerable<string> CostText(string column, decimal before, decimal after) =>
            before == after ? [] : [$"{column} {CsvFiles.Cost(before)} → {CsvFiles.Cost(after)}"];
        IEnumerable<string> Qty(string column, decimal before, decimal after) =>
            before == after ? [] : [$"{column} {CsvFiles.Qty(before)} → {CsvFiles.Qty(after)}"];
        IEnumerable<string> Flag(string column, bool before, bool after) =>
            before == after ? [] : [$"{column} {CsvFiles.Bool(before)} → {CsvFiles.Bool(after)}"];

        var changes = new List<string>();
        changes.AddRange(Text(ProductCsv.Name, p.Name, r.Name.Trim()));
        changes.AddRange(Text(ProductCsv.Barcode, p.Barcode, string.IsNullOrWhiteSpace(r.Barcode) ? null : r.Barcode.Trim()));
        if (p.CategoryId != r.CategoryId)
        {
            changes.Add($"{ProductCsv.Category} {Category(p.CategoryId)} → {Category(r.CategoryId)}");
        }

        changes.AddRange(Text(ProductCsv.BaseUnit, p.BaseUnit, r.BaseUnit.Trim()));
        changes.AddRange(CostText(ProductCsv.CostPrice, p.CostPrice, r.CostPrice));
        changes.AddRange(Money(ProductCsv.RetailPrice, p.RetailPrice, r.RetailPrice));
        changes.AddRange(Qty(ProductCsv.ReorderLevel, p.ReorderLevel, r.ReorderLevel));
        changes.AddRange(Qty(ProductCsv.ReorderQty, p.ReorderQty, r.ReorderQty));
        if (p.PreferredSupplierId != r.PreferredSupplierId)
        {
            changes.Add($"{ProductCsv.PreferredSupplier} {Supplier(p.PreferredSupplierId)} → {Supplier(r.PreferredSupplierId)}");
        }

        changes.AddRange(Flag(ProductCsv.TrackExpiry, p.TrackExpiry, r.TrackExpiry));
        changes.AddRange(Flag(ProductCsv.ScPwdEligible, p.ScPwdEligible, r.ScPwdEligible));
        changes.AddRange(Flag(ProductCsv.BasicNecessity, p.BasicNecessity, r.BasicNecessity));
        changes.AddRange(Flag(ProductCsv.VatExempt, p.VatExempt, r.VatExempt));
        changes.AddRange(Flag(ProductCsv.Active, p.IsActive, r.IsActive));

        if (row.ReplaceTiers)
        {
            var before = string.Join("; ", p.Tiers.OrderBy(t => t.Position).Select(t => DescribeTier(t.Name, t.Mode, t.MinQty, t.Price)));
            var after = string.Join("; ", r.Tiers.OrderBy(t => t.Position).Select(t => DescribeTier(t.Name.Trim(), t.Mode, t.MinQty, t.Price)));
            changes.AddRange(Text("tiers", before, after));
        }

        if (row.ReplaceUnits)
        {
            var before = string.Join("; ", p.Units.OrderBy(u => u.QtyInBase).ThenBy(u => u.Name).Select(u => DescribeUnit(u.Name, u.QtyInBase, u.Barcode, u.Sellable)));
            var after = string.Join("; ", r.Units.OrderBy(u => u.QtyInBase).ThenBy(u => u.Name.Trim())
                .Select(u => DescribeUnit(u.Name.Trim(), u.QtyInBase, string.IsNullOrWhiteSpace(u.Barcode) ? null : u.Barcode.Trim(), u.Sellable)));
            changes.AddRange(Text("units", before, after));
        }

        return changes;
    }

    private static string Show(string? value) => string.IsNullOrEmpty(value) ? "(blank)" : value;

    private static string DescribeTier(string name, TierMode mode, decimal? minQty, decimal price) =>
        mode == TierMode.MinQty && minQty is { } min
            ? $"{name} {CsvFiles.Qty(min)}+ @ {CsvFiles.Money(price)}"
            : $"{name} (manual) @ {CsvFiles.Money(price)}";

    private static string DescribeUnit(string name, decimal qty, string? barcode, bool sellable) =>
        $"{name} = {CsvFiles.Qty(qty)}" + (barcode is null ? "" : $" [{barcode}]") + (sellable ? "" : " (not sold)");

    /// <summary>Validator property names as CSV column names where they map (e.g. RetailPrice → retail_price).</summary>
    private static string Column(string propertyName) => propertyName switch
    {
        nameof(SaveProductRequest.Sku) => ProductCsv.Sku,
        nameof(SaveProductRequest.Name) => ProductCsv.Name,
        nameof(SaveProductRequest.Barcode) => ProductCsv.Barcode,
        nameof(SaveProductRequest.BaseUnit) => ProductCsv.BaseUnit,
        nameof(SaveProductRequest.CostPrice) => ProductCsv.CostPrice,
        nameof(SaveProductRequest.RetailPrice) => ProductCsv.RetailPrice,
        nameof(SaveProductRequest.Tiers) => "tiers",
        nameof(SaveProductRequest.Units) => "units",
        _ when propertyName.StartsWith("Tiers[", StringComparison.Ordinal) => "tiers",
        _ when propertyName.StartsWith("Units[", StringComparison.Ordinal) => "units",
        _ => propertyName.ToLower(CultureInfo.InvariantCulture),
    };
}
