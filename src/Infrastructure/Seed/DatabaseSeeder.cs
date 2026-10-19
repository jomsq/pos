using Application.Common;
using Contracts.Common;
using Domain.Entities;
using Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Infrastructure.Seed;

/// <summary>Idempotent seed: settings and permissions always; sample users, counter, catalog and inventory for development.</summary>
public sealed partial class DatabaseSeeder(
    PosDbContext db,
    UserManager<AppUser> userManager,
    IPasswordHasher<AppUser> hasher,
    ILogger<DatabaseSeeder> logger)
{
    /// <summary>Fixed key for counter T-01, set only in Development so the UI can PIN-login without registering.</summary>
    public const string DevTerminalKey = "dev-terminal-key-T01";

    /// <summary>Fixed key for offline-capable counter T-02, set only in Development for desktop and sync testing.</summary>
    public const string DevTerminalKeyT02 = "dev-terminal-key-T02";

    public async Task SeedAsync(bool sampleData, bool devTerminalKey, CancellationToken ct = default)
    {
        await SeedSettingsAsync(ct);
        await SeedPermissionsAsync(ct);
        await SeedCatalogVersionAsync(ct);
        if (sampleData)
        {
            await SeedUsersAsync(ct);
            await SeedTerminalAsync(devTerminalKey, ct);
            await SeedCatalogAsync(ct);
            await SeedInventoryAsync(ct);
            await SeedBillersAndPromosAsync(ct);
        }

        await SeedEServiceBasicsAsync(sampleData, ct);

        logger.LogInformation("Database seed complete (sample data: {SampleData})", sampleData);
    }

    private static DateTime Now => DateTime.UtcNow;

    private static string Ean(string first12) => first12 + Ean13.CheckDigit(first12);

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        if (await db.StoreSettings.AnyAsync(ct))
        {
            return;
        }

        db.StoreSettings.Add(new StoreSettings
        {
            Id = Guid.CreateVersion7(),
            StoreName = "Mini Grocery",
            OperatorName = "[OPERATOR NAME]",
            Address = "[STORE ADDRESS]",
            VatRegTin = "[VAT REG TIN]",
            PosProviderName = "[POS PROVIDER]",
            AccreditationNo = "[ACCREDITATION NO]",
            ReceiptFooter = "Thank you, come again!",
            UpdatedAt = Now,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Ensures the store-wide catalog version row exists at 1, so a counter's first full snapshot reports a
    /// version it can diff against (seeded rows are version 0, so the first delta correctly returns nothing).
    /// </summary>
    private async Task SeedCatalogVersionAsync(CancellationToken ct)
    {
        if (await db.DocumentSequences.AnyAsync(s => s.Key == Application.Common.CatalogVersion.Key, ct))
        {
            return;
        }

        db.DocumentSequences.Add(new Domain.Entities.DocumentSequence { Key = Application.Common.CatalogVersion.Key, Next = 1 });
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedPermissionsAsync(CancellationToken ct)
    {
        var existing = await db.RolePermissions.Select(p => new { p.Role, p.Key }).ToListAsync(ct);
        foreach (var p in PermissionDefaults.All())
        {
            if (!existing.Any(e => e.Role == p.Role && e.Key == p.Key))
            {
                db.RolePermissions.Add(new RolePermission { Id = Guid.CreateVersion7(), Role = p.Role, Key = p.Key, Mode = p.Mode });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedUsersAsync(CancellationToken ct)
    {
        await EnsureUserAsync("Owner", UserRole.Owner, "owner@minigrocery.local", "Owner#2026pos", "1111", ct);
        await EnsureUserAsync("Liza M.", UserRole.Manager, "liza@minigrocery.local", "Manager#2026pos", "2222", ct);
        await EnsureUserAsync("Ana R.", UserRole.Cashier, null, null, "1234", ct);
        await EnsureUserAsync("Ben T.", UserRole.Cashier, null, null, "5678", ct);
    }

    private async Task EnsureUserAsync(string name, UserRole role, string? email, string? password, string pin, CancellationToken ct)
    {
        if (await db.Users.AnyAsync(u => u.DisplayName == name, ct))
        {
            return;
        }

        var user = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = email ?? name.ToLowerInvariant().Replace(" ", "").Replace(".", ""),
            Email = email,
            EmailConfirmed = email is not null,
            DisplayName = name,
            Initials = Names.Initials(name),
            Role = role,
            IsActive = true,
            LockoutEnabled = true,
            CreatedAt = Now,
        };
        user.PinHash = hasher.HashPassword(user, pin);

        var result = password is null ? await userManager.CreateAsync(user) : await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Seeding user {name} failed: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }

    private async Task SeedTerminalAsync(bool devTerminalKey, CancellationToken ct)
    {
        var terminal = await db.Terminals.FirstOrDefaultAsync(t => t.Code == "T-01", ct);
        if (terminal is null)
        {
            terminal = new Terminal
            {
                Id = Guid.CreateVersion7(),
                Code = "T-01",
                Name = "Counter 1",
                PaperWidth = PaperWidth.Mm58,
                AutoCut = true,
                DrawerViaPrinter = true,
                CreatedAt = Now,
            };
            db.Terminals.Add(terminal);
        }

        if (devTerminalKey && terminal.KeyHash is null)
        {
            terminal.KeyHash = SecureTokens.Hash(DevTerminalKey);
        }

        // T-02 is offline-capable: it owns its own gap-free SI and shift sequence (si_counter starts at 0).
        var offline = await db.Terminals.FirstOrDefaultAsync(t => t.Code == "T-02", ct);
        if (offline is null)
        {
            offline = new Terminal
            {
                Id = Guid.CreateVersion7(),
                Code = "T-02",
                Name = "Counter 2",
                OwnsSequence = true,
                MachineId = "MIN-T02-DEV",
                SerialNo = "SN-T02-DEV",
                PtuNo = "PTU-T02-DEV",
                PaperWidth = PaperWidth.Mm58,
                AutoCut = true,
                DrawerViaPrinter = true,
                SiCounter = 0,
                CreatedAt = Now,
            };
            db.Terminals.Add(offline);
        }

        if (devTerminalKey && offline.KeyHash is null)
        {
            offline.KeyHash = SecureTokens.Hash(DevTerminalKeyT02);
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedCatalogAsync(CancellationToken ct)
    {
        string[] categoryNames = ["Noodles", "Beverages", "Canned", "Rice + grains", "Oil + condiments", "Personal care", "Household", "Fresh", "Dairy"];
        var categories = await db.Categories.ToDictionaryAsync(c => c.Name, ct);
        foreach (var name in categoryNames.Where(n => !categories.ContainsKey(n)))
        {
            var category = new Category { Id = Guid.CreateVersion7(), Name = name, CreatedAt = Now };
            db.Categories.Add(category);
            categories[name] = category;
        }

        await db.SaveChangesAsync(ct);

        static PriceTier Qty(int pos, string name, decimal min, decimal price) =>
            new() { Id = Guid.CreateVersion7(), Position = pos, Name = name, Mode = TierMode.MinQty, MinQty = min, Price = price };
        static PriceTier Manual(int pos, string name, decimal price) =>
            new() { Id = Guid.CreateVersion7(), Position = pos, Name = name, Mode = TierMode.Manual, Price = price };
        static ProductUnit Unit(string name, decimal qty, string? barcode) =>
            new() { Id = Guid.CreateVersion7(), Name = name, QtyInBase = qty, Barcode = barcode, Sellable = true };

        var products = new[]
        {
            Make("Pancit Canton Original 60g", "NDL-0060", Ean("480001664429"), "Noodles", "pc", 13.20m, 16m, 342, 144, 288,
                [Qty(1, "Wholesale 1", 12, 15m), Qty(2, "Per Box (72)", 72, 14.25m), Manual(3, "Dealer", 14m)],
                [Unit("box", 72, Ean("480001664436"))]),
            Make("3-in-1 Coffee Twin Pack", "BEV-0220", Ean("480036140512"), "Beverages", "pack", 11.50m, 14m, 120, 60, 120,
                [Qty(1, "Wholesale 1", 10, 12.75m), Manual(2, "Dealer", 12.25m)], []),
            Make("Sardines in Tomato Sauce 155g", "CAN-0155", Ean("480011500015"), "Canned", "can", 22.80m, 27m, 210, 48, 100,
                [Qty(1, "Wholesale 1", 6, 25.5m), Qty(2, "Per Box (100)", 100, 24m), Manual(3, "Dealer", 24.5m)], []),
            Make("Corned Beef 150g", "CAN-0150", Ean("480004701012"), "Canned", "can", 47m, 56m, 40, 24, 48,
                [Qty(1, "Wholesale 1", 6, 53m)], []),
            Make("Rice, Well-milled", "RCE-0001", Ean13.InStore(1), "Rice + grains", "kg", 44m, 52m, 500, 100, 250,
                [Qty(1, "Per Sack (25 kg)", 25, 49m)], []),
            Make("Softdrink 1.5L", "BEV-1500", Ean("480198911115"), "Beverages", "bottle", 63m, 75m, 9, 24, 48,
                [Qty(1, "Per Case (12)", 12, 70m), Manual(2, "Dealer", 68m)],
                [Unit("case", 12, Ean("480198911122"))], basicNecessity: false, scPwdEligible: false),
        };

        var existingSkus = await db.Products.Select(p => p.Sku).ToListAsync(ct);
        foreach (var product in products.Where(p => !existingSkus.Contains(p.Sku)))
        {
            db.Products.Add(product);
            db.StockMovements.Add(new StockMovement
            {
                Id = Guid.CreateVersion7(),
                ProductId = product.Id,
                Type = StockMovementType.Opening,
                RefType = "seed",
                RefId = product.Id,
                RefNo = DocumentRefs.Opening,
                QtyIn = product.StockOnHand,
                BalanceAfter = product.StockOnHand,
                CreatedAt = Now,
            });
        }

        (string Name, CustomerType Type)[] customers = [("Aling Nena Store", CustomerType.Wholesale), ("RJ Trading", CustomerType.Dealer)];
        var existingCustomers = await db.Customers.Select(c => c.Name).ToListAsync(ct);
        foreach (var (name, type) in customers.Where(c => !existingCustomers.Contains(c.Name)))
        {
            db.Customers.Add(new Customer { Id = Guid.CreateVersion7(), Name = name, Type = type, CreatedAt = Now });
        }

        await db.SaveChangesAsync(ct);

        Product Make(string name, string sku, string barcode, string category, string unit, decimal cost, decimal retail,
            decimal stock, decimal reorderLevel, decimal reorderQty, List<PriceTier> tiers, List<ProductUnit> units,
            bool basicNecessity = true, bool scPwdEligible = true) => new()
            {
                Id = Guid.CreateVersion7(),
                Name = name,
                Sku = sku,
                Barcode = barcode,
                CategoryId = categories[category].Id,
                BaseUnit = unit,
                CostPrice = cost,
                RetailPrice = retail,
                StockOnHand = stock,
                ReorderLevel = reorderLevel,
                ReorderQty = reorderQty,
                BasicNecessity = basicNecessity,
                ScPwdEligible = scPwdEligible,
                IsActive = true,
                CreatedAt = Now,
                UpdatedAt = Now,
                Tiers = tiers,
                Units = units,
            };
    }
}
