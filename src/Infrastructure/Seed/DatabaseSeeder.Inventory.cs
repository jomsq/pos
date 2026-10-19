using Application.Common;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Infrastructure.Seed;

/// <summary>Phase 2 sample data: suppliers, preferred suppliers, expiry lots and two POs. Safe to run on an existing database.</summary>
public sealed partial class DatabaseSeeder
{
    private const string Luzon = "Luzon Grocery Distributors";
    private const string NorthernBeverage = "Northern Beverage Supply";
    private const string PancitSku = "NDL-0060";
    private const string SardinesSku = "CAN-0155";
    private const string CornedBeefSku = "CAN-0150";

    private static readonly string[] SampleSkus = [PancitSku, "BEV-0220", SardinesSku, CornedBeefSku, "RCE-0001", "BEV-1500"];
    private static readonly string[] ExpirySkus = [SardinesSku, CornedBeefSku];

    private static readonly (string Name, string? Categories, string? Phone, string? Email, string? DeliveryDays, string? Terms)[] SampleSuppliers =
    [
        (Luzon, "Noodles, canned, household", "0917 000 0000", "orders@luzongrocery.local", null, "30-day terms"),
        ("Baguio Dry Goods Trading", "Rice, sugar, oil", "0918 000 0000", null, null, null),
        (NorthernBeverage, "Softdrinks, water, juice", null, null, "Tue + Fri", null),
        ("La Trinidad Farm Fresh", "Eggs, vegetables", null, null, null, "Cash on delivery"),
        ("Cordillera Personal Care", "Soap, shampoo sachets", null, null, null, null),
    ];

    private async Task SeedInventoryAsync(CancellationToken ct)
    {
        var now = Now;
        var today = StoreTime.Today(TimeProvider.System);

        var suppliers = await db.Suppliers.ToDictionaryAsync(s => s.Name, ct);
        foreach (var x in SampleSuppliers.Where(x => !suppliers.ContainsKey(x.Name)))
        {
            var supplier = new Supplier
            {
                Id = Guid.CreateVersion7(),
                Name = x.Name,
                CategoriesNote = x.Categories,
                Phone = x.Phone,
                Email = x.Email,
                DeliveryDays = x.DeliveryDays,
                PaymentTerms = x.Terms,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Suppliers.Add(supplier);
            suppliers[x.Name] = supplier;
        }

        await db.SaveChangesAsync(ct);

        var products = await db.Products.Include(p => p.Units)
            .Where(p => SampleSkus.Contains(p.Sku))
            .ToDictionaryAsync(p => p.Sku, ct);

        // Beverages usually come from Northern Beverage Supply, everything else from Luzon. Never overwrite a choice.
        var beverages = await db.Categories.Where(c => c.Name == "Beverages").Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        foreach (var product in products.Values.Where(p => p.PreferredSupplierId is null))
        {
            product.PreferredSupplierId = suppliers[product.CategoryId == beverages ? NorthernBeverage : Luzon].Id;
        }

        // Canned goods track expiry; their current stock is split into lots the first time only.
        foreach (var sku in ExpirySkus)
        {
            if (!products.TryGetValue(sku, out var product) || await db.Lots.AnyAsync(l => l.ProductId == product.Id, ct))
            {
                continue;
            }

            product.TrackExpiry = true;
            db.Lots.AddRange(OpeningLots(product, today, now));
        }

        await db.SaveChangesAsync(ct);

        var buyerId = await db.Users.Where(u => u.DisplayName == "Liza M.").Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct)
                      ?? await db.Users.Where(u => u.Role == UserRole.Owner).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        if (buyerId is { } buyer
            && products.TryGetValue(PancitSku, out var pancit)
            && products.TryGetValue(SardinesSku, out var sardines)
            && products.TryGetValue(CornedBeefSku, out var cornedBeef))
        {
            var luzon = suppliers[Luzon];
            if (!await db.PurchaseOrders.AnyAsync(p => p.Number == "PO-0232", ct))
            {
                SeedPartlyReceivedPo(luzon, buyer, pancit, sardines, cornedBeef, today, now,
                    seedReceipt: !await db.StockReceipts.AnyAsync(r => r.Number == "RCV-0001", ct));
            }

            if (!await db.PurchaseOrders.AnyAsync(p => p.Number == "PO-0233", ct))
            {
                var po = NewPo("PO-0233", luzon, buyer, PoStatus.Draft, today.AddDays(2), now.AddDays(-1), sentAt: null, now,
                [
                    PoLine(1, cornedBeef, cornedBeef.BaseUnit, 1, 48, 0),
                    PoLine(2, pancit, UnitOrBase(pancit, "box").Name, UnitOrBase(pancit, "box").Size, 2, 0),
                    PoLine(3, sardines, sardines.BaseUnit, 1, 100, 0),
                ]);
                db.PurchaseOrders.Add(po);
            }

            await db.SaveChangesAsync(ct);
        }

        // New numbers continue after the seeded ones (PO-0234, RCV-0002).
        await EnsureSequenceAsync(DocumentKeys.PurchaseOrder, 234, ct);
        if (await db.StockReceipts.AnyAsync(r => r.Number == "RCV-0001", ct))
        {
            await EnsureSequenceAsync(DocumentKeys.StockReceipt, 2, ct);
        }
    }

    /// <summary>PO-0232: pancit fully received, sardines partly, corned beef not yet; posted as RCV-0001 today.</summary>
    private void SeedPartlyReceivedPo(
        Supplier luzon, Guid buyer, Product pancit, Product sardines, Product cornedBeef, DateOnly today, DateTime now, bool seedReceipt)
    {
        var box = UnitOrBase(pancit, "box");
        var lines = new List<PurchaseOrderLine>
        {
            PoLine(1, pancit, box.Name, box.Size, 4, seedReceipt ? 4 : 0),
            PoLine(2, sardines, sardines.BaseUnit, 1, 100, seedReceipt ? 48 : 0),
            PoLine(3, cornedBeef, cornedBeef.BaseUnit, 1, 48, 0),
        };
        var po = NewPo("PO-0232", luzon, buyer, seedReceipt ? PoStatus.PartlyReceived : PoStatus.Sent, today.AddDays(-3),
            now.AddDays(-8), now.AddDays(-8), now, lines);
        db.PurchaseOrders.Add(po);
        if (!seedReceipt)
        {
            return;
        }

        var receipt = new StockReceipt
        {
            Id = Guid.CreateVersion7(),
            Number = "RCV-0001",
            SupplierId = luzon.Id,
            PurchaseOrderId = po.Id,
            SupplierInvoiceNo = "LGD-10412",
            ReceivedDate = today,
            Status = ReceiptStatus.Posted,
            CreatedAt = now,
            CreatedById = buyer,
            PostedAt = now,
            PostedById = buyer,
            UpdatedAt = now,
        };

        var products = new[] { pancit, sardines, cornedBeef };
        foreach (var poLine in lines)
        {
            var product = products.Single(p => p.Id == poLine.ProductId);
            DateOnly? expiry = product.TrackExpiry ? today.AddDays(180) : null;
            receipt.Lines.Add(new StockReceiptLine
            {
                Id = Guid.CreateVersion7(),
                Position = poLine.Position,
                ProductId = product.Id,
                PurchaseOrderLineId = poLine.Id,
                UnitName = poLine.UnitName,
                QtyInBase = poLine.QtyInBase,
                OrderedQty = poLine.OrderedQty,
                ReceivedQty = poLine.ReceivedQty,
                CostPerUnit = poLine.CostPerUnit,
                ExpiryDate = poLine.ReceivedQty > 0 ? expiry : null,
            });

            if (poLine.ReceivedQty <= 0)
            {
                continue;
            }

            var baseQty = poLine.ReceivedQty * poLine.QtyInBase;
            var unitCost = poLine.CostPerUnit / poLine.QtyInBase;
            product.CostPrice = CostMath.WeightedAverage(product.StockOnHand, product.CostPrice, baseQty, unitCost);
            product.StockOnHand += baseQty;
            db.StockMovements.Add(new StockMovement
            {
                Id = Guid.CreateVersion7(),
                ProductId = product.Id,
                Type = StockMovementType.StockIn,
                RefType = "receipt",
                RefId = receipt.Id,
                RefNo = po.Number,
                QtyIn = baseQty,
                BalanceAfter = product.StockOnHand,
                UserId = buyer,
                CreatedAt = now,
            });

            if (product.TrackExpiry)
            {
                db.Lots.Add(new Lot
                {
                    Id = Guid.CreateVersion7(),
                    ProductId = product.Id,
                    StockReceiptId = receipt.Id,
                    ReceivedDate = today,
                    ReceivedAt = now,
                    ExpiryDate = expiry,
                    QtyReceived = baseQty,
                    QtyRemaining = baseQty,
                    CostPerBase = Math.Round(unitCost, 4, MidpointRounding.AwayFromZero),
                    UpdatedAt = now,
                });
            }
        }

        receipt.Total = receipt.Lines.Sum(l => CartCalculator.LineTotal(l.ReceivedQty, l.CostPerUnit));
        db.StockReceipts.Add(receipt);
    }

    /// <summary>
    /// Splits current stock into lots: a few already expired, some expiring in 5 and 20 days, the rest later.
    /// The lots never add up to more than the stock on hand.
    /// </summary>
    private static IEnumerable<Lot> OpeningLots(Product product, DateOnly today, DateTime now)
    {
        var stock = Math.Floor(Math.Max(product.StockOnHand, 0m));
        var expired = stock > 0 ? Math.Max(1m, Math.Floor(stock * 0.02m)) : 0m;
        var soon = Math.Floor(stock * 0.08m);
        var mid = Math.Floor(stock * 0.15m);
        var later = stock - expired - soon - mid;

        (decimal Qty, int ExpiresInDays, int ReceivedDaysAgo)[] plan =
        [
            (expired, -3, 120), (soon, 5, 90), (mid, 20, 45), (later, 180, 14),
        ];

        foreach (var (qty, expiresIn, receivedAgo) in plan.Where(p => p.Qty > 0))
        {
            var received = today.AddDays(-receivedAgo);
            yield return new Lot
            {
                Id = Guid.CreateVersion7(),
                ProductId = product.Id,
                ReceivedDate = received,
                ReceivedAt = StoreTime.StartOfDayUtc(received).AddHours(8),
                ExpiryDate = today.AddDays(expiresIn),
                QtyReceived = qty,
                QtyRemaining = qty,
                CostPerBase = product.CostPrice,
                UpdatedAt = now,
            };
        }
    }

    private static PurchaseOrder NewPo(
        string number, Supplier supplier, Guid buyer, PoStatus status, DateOnly expected, DateTime createdAt, DateTime? sentAt,
        DateTime now, List<PurchaseOrderLine> lines) => new()
        {
            Id = Guid.CreateVersion7(),
            Number = number,
            SupplierId = supplier.Id,
            Status = status,
            ExpectedDate = expected,
            CreatedAt = createdAt,
            CreatedById = buyer,
            SentAt = sentAt,
            UpdatedAt = now,
            Lines = lines,
            Total = lines.Sum(l => CartCalculator.LineTotal(l.OrderedQty, l.CostPerUnit)),
        };

    private static PurchaseOrderLine PoLine(int position, Product product, string unit, decimal size, decimal ordered, decimal received) => new()
    {
        Id = Guid.CreateVersion7(),
        Position = position,
        ProductId = product.Id,
        UnitName = unit,
        QtyInBase = size,
        OrderedQty = ordered,
        ReceivedQty = received,
        CostPerUnit = CartCalculator.Round(product.CostPrice * size),
    };

    private static (string Name, decimal Size) UnitOrBase(Product product, string unitName) =>
        product.Units.FirstOrDefault(u => u.Name == unitName) is { } unit ? (unit.Name, unit.QtyInBase) : (product.BaseUnit, 1m);

    private Task EnsureSequenceAsync(string key, long next, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO document_sequences (key, next) VALUES ({key}, {next})
            ON CONFLICT (key) DO UPDATE SET next = GREATEST(document_sequences.next, EXCLUDED.next)
            """, ct);
}
