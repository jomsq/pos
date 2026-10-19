using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Application.Common;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Contracts.Settings;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class InventoryTests(PosApiFactory factory)
{
    private static DateOnly Today => StoreTime.Today(TimeProvider.System);

    private async Task<(Guid ProductId, Guid SoonLot, Guid LateLot)> TrackedProductWithTwoLotsAsync(HttpClient owner, decimal retail)
    {
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 10m, retail: retail, trackExpiry: true));

        // The later-expiring lot is received first, so FEFO and "oldest first" disagree.
        var late = await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "pc", 0, 10, 10m, Today.AddDays(60)));
        var soon = await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "pc", 0, 10, 10m, Today.AddDays(10)));

        var lots = await factory.WithDbAsync(db => db.Lots.AsNoTracking().Where(l => l.ProductId == product.Id).ToListAsync());
        return (product.Id, lots.Single(l => l.StockReceiptId == soon.Id).Id, lots.Single(l => l.StockReceiptId == late.Id).Id);
    }

    private Task<decimal> LotQtyAsync(Guid lotId) =>
        factory.WithDbAsync(db => db.Lots.Where(l => l.Id == lotId).Select(l => l.QtyRemaining).SingleAsync());

    [Fact]
    public async Task Sale_TrackExpiryProduct_DeductsSoonestExpiryLotFirstAndNeverBlocks()
    {
        using var owner = await factory.OwnerClientAsync();
        var (productId, soonLot, lateLot) = await TrackedProductWithTwoLotsAsync(owner, retail: 20m);
        var (cashier, _) = await factory.OpenShiftAsync();

        await cashier.SellAsync(productId, 4, 20m);

        (await LotQtyAsync(soonLot)).Should().Be(6);
        (await LotQtyAsync(lateLot)).Should().Be(10);

        // More than every lot holds: lots stop at zero, the rest is untracked, and the sale still goes through.
        await cashier.SellAsync(productId, 20, 20m);

        (await LotQtyAsync(soonLot)).Should().Be(0);
        (await LotQtyAsync(lateLot)).Should().Be(0);
        (await owner.GetProductAsync(productId)).StockOnHand.Should().Be(-4);
        var sale = (await owner.MovementsAsync(productId)).First();
        sale.Type.Should().Be(MovementType.Sale);
        sale.RefNo.Should().MatchRegex(@"^SI \d{8}$");
    }

    [Fact]
    public async Task Sale_TrackExpiryProductWithExpiredLot_SellsGoodStockAndKeepsExpiredLotForWriteOff()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 10m, retail: 20m, trackExpiry: true));
        var expired = await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "pc", 0, 4, 10m, Today.AddDays(-3)));
        var good = await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "pc", 0, 10, 10m, Today.AddDays(30)));
        var lots = await factory.WithDbAsync(db => db.Lots.AsNoTracking().Where(l => l.ProductId == product.Id).ToListAsync());
        var expiredLot = lots.Single(l => l.StockReceiptId == expired.Id).Id;
        var goodLot = lots.Single(l => l.StockReceiptId == good.Id).Id;
        var (cashier, _) = await factory.OpenShiftAsync();

        await cashier.SellAsync(product.Id, 2, 20m);

        (await LotQtyAsync(expiredLot)).Should().Be(4);
        (await LotQtyAsync(goodLot)).Should().Be(8);

        // Damaged stock also comes from good stock; an Expired adjustment takes the expired lot first.
        var damaged = await owner.PostAsJsonAsync("/api/stock-adjustments",
            new CreateAdjustmentRequest { ProductId = product.Id, Reason = AdjustmentReason.Damaged, Qty = -1 });
        damaged.StatusCode.Should().Be(HttpStatusCode.Created);
        (await LotQtyAsync(expiredLot)).Should().Be(4);
        (await LotQtyAsync(goodLot)).Should().Be(7);

        var expiredAdjustment = await owner.PostAsJsonAsync("/api/stock-adjustments",
            new CreateAdjustmentRequest { ProductId = product.Id, Reason = AdjustmentReason.Expired, Qty = -1 });
        expiredAdjustment.StatusCode.Should().Be(HttpStatusCode.Created);
        (await LotQtyAsync(expiredLot)).Should().Be(3);
        (await LotQtyAsync(goodLot)).Should().Be(7);
    }

    [Fact]
    public async Task CreateAdjustment_CashierDeniedByMatrix_ForbiddenWithOrWithoutToken()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 10, cost: 7m));
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        var request = new CreateAdjustmentRequest { ProductId = product.Id, Reason = AdjustmentReason.Damaged, Qty = -1 };

        var withoutToken = await cashier.PostAsJsonAsync("/api/stock-adjustments", request);
        var token = await factory.ManagerApprovalAsync(cashier, key, ApprovalAction.StockAdjustment);
        var withToken = await cashier.PostAsJsonAsync("/api/stock-adjustments", request with { ApprovalToken = token });

        withoutToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        withToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await owner.GetProductAsync(product.Id)).StockOnHand.Should().Be(10);
    }

    [Fact]
    public async Task CreateAdjustment_CashierWithPinPermission_NeedsTokenAndManagerApproves()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 10, cost: 7m));
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        var request = new CreateAdjustmentRequest { ProductId = product.Id, Reason = AdjustmentReason.LostStolen, Qty = -2 };

        await SetCashierManageStockAsync(owner, PermissionMode.Pin);
        try
        {
            var withoutToken = await cashier.PostAsJsonAsync("/api/stock-adjustments", request);
            var token = await factory.ManagerApprovalAsync(cashier, key, ApprovalAction.StockAdjustment);
            var withToken = await cashier.PostAsJsonAsync("/api/stock-adjustments", request with { ApprovalToken = token });
            var reused = await cashier.PostAsJsonAsync("/api/stock-adjustments", request with { ApprovalToken = token });

            withoutToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            var adjustment = await withToken.ReadAsync<StockAdjustmentDto>(HttpStatusCode.Created);
            adjustment.CreatedByName.Should().Be(PosApiFactory.CashierName);
            adjustment.ApprovedByName.Should().Be(PosApiFactory.ManagerName);
            reused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await owner.GetProductAsync(product.Id)).StockOnHand.Should().Be(8);
        }
        finally
        {
            await SetCashierManageStockAsync(owner, PermissionMode.Denied);
        }
    }

    [Fact]
    public async Task CreateAdjustment_ManagerWithoutToken_CreatedAndApprovedByManager()
    {
        using var owner = await factory.OwnerClientAsync();
        using var manager = await factory.ManagerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 10, cost: 7.80m));

        var response = await manager.PostAsJsonAsync("/api/stock-adjustments", new CreateAdjustmentRequest
        {
            ProductId = product.Id,
            Reason = AdjustmentReason.Damaged,
            Qty = -6,
            Note = "Dropped tray",
        });

        var adjustment = await response.ReadAsync<StockAdjustmentDto>(HttpStatusCode.Created);
        response.Headers.Location.Should().NotBeNull();
        adjustment.Number.Should().MatchRegex(@"^ADJ-\d{4}$");
        adjustment.CreatedByName.Should().Be(PosApiFactory.ManagerName);
        adjustment.ApprovedByName.Should().Be(PosApiFactory.ManagerName);
        adjustment.ValueAtCost.Should().Be(46.80m);
        adjustment.Qty.Should().Be(-6);
        (await owner.GetProductAsync(product.Id)).StockOnHand.Should().Be(4);

        var movement = (await owner.MovementsAsync(product.Id)).First();
        movement.Type.Should().Be(MovementType.Adjust);
        movement.RefNo.Should().Be($"{adjustment.Number} damaged");
        movement.QtyOut.Should().Be(6);
        movement.ByName.Should().Be(PosApiFactory.ManagerName);
    }

    [Theory]
    [InlineData(AdjustmentReason.Damaged, 2)]
    [InlineData(AdjustmentReason.Expired, 1)]
    [InlineData(AdjustmentReason.FoundCorrection, 0)]
    public async Task CreateAdjustment_InvalidQty_BadRequest(AdjustmentReason reason, int qty)
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 10, cost: 7m));

        var response = await owner.PostAsJsonAsync("/api/stock-adjustments",
            new CreateAdjustmentRequest { ProductId = product.Id, Reason = reason, Qty = qty });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Should().ContainKey("qty");
    }

    [Fact]
    public async Task CreateAdjustment_NegativeWithoutLot_TakesFromSoonestLot()
    {
        using var owner = await factory.OwnerClientAsync();
        var (productId, soonLot, lateLot) = await TrackedProductWithTwoLotsAsync(owner, retail: 20m);

        var response = await owner.PostAsJsonAsync("/api/stock-adjustments",
            new CreateAdjustmentRequest { ProductId = productId, Reason = AdjustmentReason.Damaged, Qty = -12 });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await LotQtyAsync(soonLot)).Should().Be(0);
        (await LotQtyAsync(lateLot)).Should().Be(8);
    }

    [Fact]
    public async Task PostCount_SaleDuringCount_VarianceAccountsForTheSale()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 50, cost: 22.80m, retail: 27m));
        var start = await owner.PostAsJsonAsync("/api/stock-counts", new StartStockCountRequest("Canned aisle", null, [product.Id]));
        var count = await start.ReadAsync<StockCountDto>(HttpStatusCode.Created);
        count.Lines.Should().ContainSingle(l => l.ProductId == product.Id && l.SystemQtyAtStart == 50);

        var overlapping = await owner.PostAsJsonAsync("/api/stock-counts", new StartStockCountRequest("Again", null, [product.Id]));
        overlapping.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var (cashier, _) = await factory.OpenShiftAsync();
        await cashier.SellAsync(product.Id, 5, 27m);

        var line = await (await owner.PutAsJsonAsync($"/api/stock-counts/{count.Id}/lines/{product.Id}", new RecordCountRequest(44)))
            .ReadAsync<StockCountLineDto>(HttpStatusCode.OK);
        line.ExpectedAtCount.Should().Be(45);
        line.Variance.Should().Be(-1);
        line.VarianceValue.Should().Be(-22.80m);

        var posted = await (await owner.PostAsync($"/api/stock-counts/{count.Id}/post", null)).ReadAsync<StockCountDto>(HttpStatusCode.OK);

        posted.Status.Should().Be(StockCountStatus.Posted);
        posted.Lines.Single().Variance.Should().Be(-1);
        (await owner.GetProductAsync(product.Id)).StockOnHand.Should().Be(44);
        var movement = (await owner.MovementsAsync(product.Id)).First();
        movement.Type.Should().Be(MovementType.CountVariance);
        movement.RefNo.Should().Be($"COUNT #{count.Number}");
        movement.QtyOut.Should().Be(1);
        (await owner.PostAsync($"/api/stock-counts/{count.Id}/post", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task RecordCount_ProductNotInCount_NotFound()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 5, cost: 1m));
        var other = await owner.CreateProductAsync(InventoryData.Product(stock: 5, cost: 1m));
        var count = await (await owner.PostAsJsonAsync("/api/stock-counts", new StartStockCountRequest("Shelf", null, [product.Id])))
            .ReadAsync<StockCountDto>(HttpStatusCode.Created);

        var response = await owner.PutAsJsonAsync($"/api/stock-counts/{count.Id}/lines/{other.Id}", new RecordCountRequest(5));
        var cancelled = await owner.PostAsync($"/api/stock-counts/{count.Id}/cancel", null);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await cancelled.ReadAsync<StockCountDto>(HttpStatusCode.OK)).Status.Should().Be(StockCountStatus.Cancelled);
    }

    [Fact]
    public async Task WriteOffLot_ZeroesLotAndWritesWriteOffMovement()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 21m, trackExpiry: true));
        await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "pc", 0, 6, 21m, Today.AddDays(3)));

        var expiry = await owner.GetFromJsonAsync<ExpirySummaryDto>("/api/lots/expiry");
        var lot = expiry!.Lots.Single(l => l.ProductId == product.Id);
        lot.Status.Should().Be(ExpiryStatus.Within7Days);
        lot.DaysToExpiry.Should().Be(3);
        lot.ValueAtCost.Should().Be(126m);
        lot.ReceiptNumber.Should().MatchRegex(@"^RCV-\d{4}$");

        var flagged = await (await owner.PutAsJsonAsync($"/api/lots/{lot.Id}/flag", new LotFlagRequest(LotFlag.MarkDown)))
            .ReadAsync<LotDto>(HttpStatusCode.OK);
        flagged.Flag.Should().Be(LotFlag.MarkDown);

        var adjustment = await (await owner.PostAsJsonAsync($"/api/lots/{lot.Id}/write-off", new LotWriteOffRequest("Swollen cans", null)))
            .ReadAsync<StockAdjustmentDto>(HttpStatusCode.OK);

        adjustment.Reason.Should().Be(AdjustmentReason.Expired);
        adjustment.Qty.Should().Be(-6);
        adjustment.LotId.Should().Be(lot.Id);
        adjustment.ValueAtCost.Should().Be(126m);
        (await LotQtyAsync(lot.Id)).Should().Be(0);
        (await owner.GetProductAsync(product.Id)).StockOnHand.Should().Be(0);
        var movement = (await owner.MovementsAsync(product.Id)).First();
        movement.Type.Should().Be(MovementType.WriteOff);
        movement.RefNo.Should().Be($"{adjustment.Number} expired");
        movement.QtyOut.Should().Be(6);
        (await owner.PostAsJsonAsync($"/api/lots/{lot.Id}/write-off", new LotWriteOffRequest(null, null)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Movements_RefNoFormats_FollowTheDocuments()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 10, cost: 5m, retail: 8m));
        var po = await owner.CreatePoAsync(supplier.Id, new SavePurchaseOrderLineRequest(product.Id, "pc", 5, 5m, null));
        await owner.ReceiveAsync(supplier.Id, po.Id, new SaveStockReceiptLineRequest(product.Id, po.Lines[0].Id, "pc", 5, 5, 5m, null));
        var receipt = await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "pc", 0, 2, 5m, null));
        var adjustment = await (await owner.PostAsJsonAsync("/api/stock-adjustments",
                new CreateAdjustmentRequest { ProductId = product.Id, Reason = AdjustmentReason.FoundCorrection, Qty = 3 }))
            .ReadAsync<StockAdjustmentDto>(HttpStatusCode.Created);
        var (cashier, _) = await factory.OpenShiftAsync();
        var sale = await cashier.SellAsync(product.Id, 1, 8m);

        var movements = await owner.MovementsAsync(product.Id);

        movements.Select(m => (m.Type, m.RefNo)).Should().Equal(
            (MovementType.Sale, $"SI {sale.SiNo}"),
            (MovementType.Adjust, $"{adjustment.Number} found"),
            (MovementType.StockIn, receipt.Number),
            (MovementType.StockIn, po.Number),
            (MovementType.Opening, "OPENING"));
        movements[0].BalanceAfter.Should().Be(19);
        movements.Should().OnlyContain(m => m.ByName != null);

        var adjustOnly = await owner.GetFromJsonAsync<PagedResult<StockMovementDto>>(
            $"/api/stock-movements?productId={product.Id}&type=Adjust&from={Today.AddDays(-1):yyyy-MM-dd}&to={Today:yyyy-MM-dd}");
        adjustOnly!.Items.Should().ContainSingle().Which.RefNo.Should().EndWith("found");
        var future = await owner.GetFromJsonAsync<PagedResult<StockMovementDto>>(
            $"/api/stock-movements?productId={product.Id}&from={Today.AddDays(1):yyyy-MM-dd}");
        future!.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task InventorySummary_Value_IsStockValueOfActiveProducts()
    {
        using var owner = await factory.OwnerClientAsync();
        await owner.CreateProductAsync(InventoryData.Product(stock: 3, cost: 22.80m, reorderLevel: 10));
        await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));

        var summary = await owner.GetFromJsonAsync<InventorySummaryDto>("/api/inventory/summary");
        var expected = await factory.WithDbAsync(async db =>
        {
            var products = await db.Products.AsNoTracking().Where(p => p.IsActive)
                .Select(p => new { p.StockOnHand, p.CostPrice, p.ReorderLevel }).ToListAsync();
            return new
            {
                Value = products.Sum(p => CostMath.StockValue(p.StockOnHand, p.CostPrice)),
                Count = products.Count,
                Low = products.Count(p => p.StockOnHand > 0 && p.StockOnHand < p.ReorderLevel),
                Out = products.Count(p => p.StockOnHand <= 0),
            };
        });

        summary!.StockValueAtCost.Should().Be(expected.Value);
        summary.ProductCount.Should().Be(expected.Count);
        summary.LowStockCount.Should().Be(expected.Low).And.BeGreaterThan(0);
        summary.OutOfStockCount.Should().Be(expected.Out).And.BeGreaterThan(0);
    }

    [Fact]
    public async Task Expiry_Buckets_AlwaysAllThreeAndLotsSortedByExpiry()
    {
        using var owner = await factory.OwnerClientAsync();

        var expiry = await owner.GetFromJsonAsync<ExpirySummaryDto>("/api/lots/expiry");

        expiry!.Buckets.Select(b => b.Status).Should().Equal(ExpiryStatus.Expired, ExpiryStatus.Within7Days, ExpiryStatus.Within30Days);
        expiry.Lots.Should().BeInAscendingOrder(l => l.ExpiryDate);
        expiry.Lots.Should().OnlyContain(l => l.QtyRemaining > 0 && l.ExpiryDate <= Today.AddDays(30));
        foreach (var bucket in expiry.Buckets)
        {
            bucket.LotCount.Should().Be(expiry.Lots.Count(l => l.Status == bucket.Status));
        }
    }

    [Fact]
    public async Task Seed_CannedGoods_TrackExpiryWithLotsWithinStock()
    {
        var rows = await factory.WithDbAsync(db => db.Products.AsNoTracking()
            .Where(p => p.Sku == "CAN-0155" || p.Sku == "CAN-0150")
            .Select(p => new { p.TrackExpiry, p.StockOnHand, p.PreferredSupplierId, Lots = db.Lots.Where(l => l.ProductId == p.Id).Sum(l => l.QtyRemaining) })
            .ToListAsync());

        rows.Should().HaveCount(2).And.OnlyContain(r => r.TrackExpiry && r.PreferredSupplierId != null && r.Lots <= Math.Max(r.StockOnHand, 0));
    }

    [Fact]
    public async Task ByIds_ReturnsLabelDataInRequestedOrder()
    {
        using var owner = await factory.OwnerClientAsync();
        var a = await owner.CreateProductAsync(InventoryData.Product(stock: 1, cost: 1m, retail: 10m) with
        {
            Tiers = [new PriceTierDto(null, 1, "Wholesale 1", TierMode.MinQty, 12, 9m)],
        });
        var b = await owner.CreateProductAsync(InventoryData.Product(stock: 1, cost: 1m, retail: 12m));

        var labels = (await owner.GetFromJsonAsync<List<LabelProductDto>>($"/api/products/by-ids?ids={b.Id},{a.Id},{Guid.NewGuid()}"))!;
        var tooMany = await owner.GetAsync("/api/products/by-ids?ids=" + string.Join(',', Enumerable.Range(0, 201).Select(_ => Guid.NewGuid())));

        labels.Select(l => l.Id).Should().Equal(b.Id, a.Id);
        labels[1].Tiers.Should().ContainSingle(t => t.Price == 9m);
        tooMany.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task BulkCategory_SetsCategoryOnProducts()
    {
        using var owner = await factory.OwnerClientAsync();
        var a = await owner.CreateProductAsync(InventoryData.Product(stock: 1, cost: 1m));
        var b = await owner.CreateProductAsync(InventoryData.Product(stock: 1, cost: 1m));
        var category = (await owner.GetFromJsonAsync<List<CategoryDto>>("/api/categories"))!.First(c => c.Name == "Household");

        var result = await (await owner.PostAsJsonAsync("/api/products/bulk/category", new BulkCategoryRequest([a.Id, b.Id], category.Id)))
            .ReadAsync<BulkResultDto>(HttpStatusCode.OK);

        result.Updated.Should().Be(2);
        (await owner.GetProductAsync(b.Id)).CategoryId.Should().Be(category.Id);
    }

    [Fact]
    public async Task SaveProduct_PreferredSupplier_SavedAndUnknownRejected()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();

        var saved = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 1m, supplierId: supplier.Id));
        var unknown = await owner.PostAsJsonAsync("/api/products", InventoryData.Product(stock: 0, cost: 1m, supplierId: Guid.NewGuid()));

        saved.PreferredSupplierId.Should().Be(supplier.Id);
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await unknown.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Should().ContainKey("preferredSupplierId");
    }

    private static async Task SetCashierManageStockAsync(HttpClient owner, PermissionMode mode)
    {
        var response = await owner.PutAsJsonAsync("/api/settings/permissions",
            new UpdatePermissionsRequest([new PermissionDto(UserRole.Cashier, PermissionKey.ManageStock, mode)]));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }
}
