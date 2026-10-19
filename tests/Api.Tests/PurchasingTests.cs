using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class PurchasingTests(PosApiFactory factory)
{
    private static readonly ProductUnitDto Box12 = new(null, "box", 12, null, true);

    [Fact]
    public async Task PostReceipt_PartialThenRest_PoPartlyReceivedThenReceived()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 10, cost: 10m, units: [Box12]));
        var po = await owner.CreatePoAsync(supplier.Id, new SavePurchaseOrderLineRequest(product.Id, "box", 2, 120m, null));
        await (await owner.PostAsJsonAsync($"/api/purchase-orders/{po.Id}/send", new SendPurchaseOrderRequest(false)))
            .ReadAsync<PurchaseOrderDto>(HttpStatusCode.OK);
        var poLineId = po.Lines.Single().Id;

        await owner.ReceiveAsync(supplier.Id, po.Id, new SaveStockReceiptLineRequest(product.Id, poLineId, "box", 2, 1, 120m, null));

        var partly = await owner.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Id}");
        partly!.Status.Should().Be(PoStatus.PartlyReceived);
        partly.Lines.Single().ReceivedQty.Should().Be(1);
        partly.Lines.Single().StockOnHand.Should().Be(22);
        (await owner.GetFromJsonAsync<SupplierDto>($"/api/suppliers/{supplier.Id}"))!.OpenPoCount.Should().Be(1);
        var open = await owner.GetFromJsonAsync<PagedResult<PurchaseOrderListItemDto>>(
            $"/api/purchase-orders?status=PartlyReceived&supplierId={supplier.Id}");
        open!.Items.Should().ContainSingle(p => p.Id == po.Id);

        await owner.ReceiveAsync(supplier.Id, po.Id, new SaveStockReceiptLineRequest(product.Id, poLineId, "box", 0, 1, 120m, null));

        var received = await owner.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Id}");
        received!.Status.Should().Be(PoStatus.Received);
        received.Lines.Single().ReceivedQty.Should().Be(2);
        (await owner.GetFromJsonAsync<SupplierDto>($"/api/suppliers/{supplier.Id}"))!.OpenPoCount.Should().Be(0);
        (await owner.GetProductAsync(product.Id)).StockOnHand.Should().Be(34);
    }

    [Fact]
    public async Task PostReceipt_LineReceivedAtZero_KeepsPoOpen()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var a = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));
        var b = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));
        var po = await owner.CreatePoAsync(supplier.Id,
            new SavePurchaseOrderLineRequest(a.Id, "pc", 10, 5m, null),
            new SavePurchaseOrderLineRequest(b.Id, "pc", 10, 5m, null));

        var receipt = await owner.ReceiveAsync(supplier.Id, po.Id,
            new SaveStockReceiptLineRequest(a.Id, po.Lines[0].Id, "pc", 10, 10, 5m, null),
            new SaveStockReceiptLineRequest(b.Id, po.Lines[1].Id, "pc", 10, 0, 5m, null));

        receipt.Status.Should().Be(ReceiptStatus.Posted);
        receipt.PurchaseOrderNumber.Should().Be(po.Number);
        receipt.Total.Should().Be(50m);
        (await owner.GetFromJsonAsync<PurchaseOrderDto>($"/api/purchase-orders/{po.Id}"))!.Status.Should().Be(PoStatus.PartlyReceived);
    }

    [Fact]
    public async Task PostReceipt_DifferentCost_UpdatesWeightedAverageCost()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 100, cost: 10m, units: [Box12]));

        // 100 pcs at ₱10.00, then 2 boxes of 12 at ₱150.00 a box (₱12.50 a piece).
        var receipt = await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "box", 0, 2, 150m, null));

        var after = await owner.GetProductAsync(product.Id);
        after.StockOnHand.Should().Be(124);
        after.CostPrice.Should().Be(CostMath.WeightedAverage(100, 10m, 24, 12.5m)).And.Be(10.4839m);
        receipt.Lines.Single().BaseQty.Should().Be(24);
        receipt.Lines.Single().LineCost.Should().Be(300m);
        receipt.Number.Should().MatchRegex(@"^RCV-\d{4}$");

        var stockIn = (await owner.MovementsAsync(product.Id)).First();
        stockIn.Type.Should().Be(MovementType.StockIn);
        stockIn.RefNo.Should().Be(receipt.Number);
        stockIn.QtyIn.Should().Be(24);
        stockIn.BalanceAfter.Should().Be(124);
    }

    [Fact]
    public async Task PostReceipt_TrackExpiryProductWithoutExpiry_BadRequestAndNothingPosted()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 5, cost: 20m, trackExpiry: true));

        var response = await owner.PostAsJsonAsync("/api/stock-receipts", new SaveStockReceiptRequest
        {
            SupplierId = supplier.Id,
            Lines = [new SaveStockReceiptLineRequest(product.Id, null, "pc", 0, 10, 20m, null)],
            Post = true,
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey("lines[0].expiryDate");
        (await owner.GetProductAsync(product.Id)).StockOnHand.Should().Be(5);
        (await factory.WithDbAsync(db => db.Lots.CountAsync(l => l.ProductId == product.Id))).Should().Be(0);
        (await factory.WithDbAsync(db => db.StockReceiptLines.CountAsync(l => l.ProductId == product.Id))).Should().Be(0);
    }

    [Fact]
    public async Task PostReceipt_TrackExpiryProductWithExpiry_CreatesLot()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 20m, trackExpiry: true, units: [Box12]));
        var expiry = new DateOnly(2027, 3, 14);

        var receipt = await owner.ReceiveAsync(supplier.Id, null, new SaveStockReceiptLineRequest(product.Id, null, "box", 0, 2, 246m, expiry));

        var lot = await factory.WithDbAsync(db => db.Lots.AsNoTracking().SingleAsync(l => l.ProductId == product.Id));
        lot.StockReceiptId.Should().Be(receipt.Id);
        lot.ExpiryDate.Should().Be(expiry);
        lot.QtyReceived.Should().Be(24);
        lot.QtyRemaining.Should().Be(24);
        lot.CostPerBase.Should().Be(20.5m);
    }

    [Fact]
    public async Task SendPo_WithEmail_QueuesExactlyOnePoEmail()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync(email: "orders@p2-supplier.local", terms: "30-day terms");
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 79.2m, units: [Box12]));
        var po = await owner.CreatePoAsync(supplier.Id, new SavePurchaseOrderLineRequest(product.Id, "box", 4, 950.40m, null));

        var sent = await (await owner.PostAsJsonAsync($"/api/purchase-orders/{po.Id}/send", new SendPurchaseOrderRequest(true)))
            .ReadAsync<PurchaseOrderDto>(HttpStatusCode.OK);

        sent.Status.Should().Be(PoStatus.Sent);
        sent.SentAt.Should().NotBeNull();
        var emails = factory.Emails.Messages.Where(m => m.Subject.Contains(po.Number)).ToList();
        emails.Should().ContainSingle();
        var email = emails[0];
        email.Subject.Should().Be($"Purchase order {po.Number} from Mini Grocery");
        email.ToEmail.Should().Be("orders@p2-supplier.local");
        email.HtmlBody.Should().Contain(product.Name).And.Contain("4 box").And.Contain("₱950.40").And.Contain("₱3,801.60")
            .And.Contain("Oct 20, 2026").And.Contain("30-day terms");
    }

    [Fact]
    public async Task SendPo_AlreadySent_ResendsOnlyWithEmail()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync(email: "resend@p2-supplier.local");
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));
        var po = await owner.CreatePoAsync(supplier.Id, new SavePurchaseOrderLineRequest(product.Id, "pc", 10, 5m, null));
        (await owner.PostAsJsonAsync($"/api/purchase-orders/{po.Id}/send", new SendPurchaseOrderRequest(false))).EnsureSuccessStatusCode();

        var resend = await owner.PostAsJsonAsync($"/api/purchase-orders/{po.Id}/send", new SendPurchaseOrderRequest(true));
        var again = await owner.PostAsJsonAsync($"/api/purchase-orders/{po.Id}/send", new SendPurchaseOrderRequest(false));

        resend.StatusCode.Should().Be(HttpStatusCode.OK);
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        factory.Emails.Messages.Where(m => m.Subject.Contains(po.Number)).Should().ContainSingle();
    }

    [Fact]
    public async Task SendPo_NoLines_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var po = await owner.CreatePoAsync(supplier.Id);

        var response = await owner.PostAsJsonAsync($"/api/purchase-orders/{po.Id}/send", new SendPurchaseOrderRequest(false));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task UpdatePo_AfterSend_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));
        var line = new SavePurchaseOrderLineRequest(product.Id, "pc", 10, 5m, null);
        var po = await owner.CreatePoAsync(supplier.Id, line);
        var request = new SavePurchaseOrderRequest { SupplierId = supplier.Id, Lines = [line with { OrderedQty = 20 }] };

        var draftUpdate = await owner.PutAsJsonAsync($"/api/purchase-orders/{po.Id}", request);
        (await owner.PostAsJsonAsync($"/api/purchase-orders/{po.Id}/send", new SendPurchaseOrderRequest(false))).EnsureSuccessStatusCode();
        var sentUpdate = await owner.PutAsJsonAsync($"/api/purchase-orders/{po.Id}", request);

        (await draftUpdate.ReadAsync<PurchaseOrderDto>(HttpStatusCode.OK)).Total.Should().Be(100m);
        sentUpdate.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreatePo_UnknownUnit_BadRequest()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));

        var response = await owner.PostAsJsonAsync("/api/purchase-orders", new SavePurchaseOrderRequest
        {
            SupplierId = supplier.Id,
            Lines = [new SavePurchaseOrderLineRequest(product.Id, "crate", 1, 5m, null)],
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Should().ContainKey("lines[0].unitName");
    }

    [Fact]
    public async Task CancelPo_Received_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));
        var po = await owner.CreatePoAsync(supplier.Id, new SavePurchaseOrderLineRequest(product.Id, "pc", 3, 5m, null));
        var cancelDraft = await owner.CreatePoAsync(supplier.Id, new SavePurchaseOrderLineRequest(product.Id, "pc", 3, 5m, null));
        await owner.ReceiveAsync(supplier.Id, po.Id, new SaveStockReceiptLineRequest(product.Id, po.Lines[0].Id, "pc", 3, 3, 5m, null));

        var received = await owner.PostAsync($"/api/purchase-orders/{po.Id}/cancel", null);
        var draft = await owner.PostAsync($"/api/purchase-orders/{cancelDraft.Id}/cancel", null);

        received.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await draft.ReadAsync<PurchaseOrderDto>(HttpStatusCode.OK)).Status.Should().Be(PoStatus.Cancelled);
    }

    [Fact]
    public async Task Suggestions_LowStockPreferredSupplierProducts_SizedWithReorderMath()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();
        var other = await owner.CreateSupplierAsync();
        var low = await owner.CreateProductAsync(InventoryData.Product(stock: 5, cost: 63m, reorderLevel: 24, reorderQty: 48,
            supplierId: supplier.Id, units: [new ProductUnitDto(null, "pack", 6, null, true), new ProductUnitDto(null, "case", 12, null, true)]));
        await owner.CreateProductAsync(InventoryData.Product(stock: 100, cost: 5m, reorderLevel: 24, reorderQty: 48, supplierId: supplier.Id));
        await owner.CreateProductAsync(InventoryData.Product(stock: 1, cost: 5m, reorderLevel: 24, reorderQty: 48, supplierId: other.Id));

        var suggestions = await owner.GetFromJsonAsync<List<PoSuggestionDto>>($"/api/purchase-orders/suggestions?supplierId={supplier.Id}");

        var s = suggestions!.Should().ContainSingle().Subject;
        s.ProductId.Should().Be(low.Id);
        s.UnitName.Should().Be("case");
        s.QtyInBase.Should().Be(12);
        s.SuggestedQty.Should().Be(ReorderMath.SuggestPurchaseUnits(5, 24, 48, 12)).And.Be(4);
        s.CostPerUnit.Should().Be(756m);
        s.StockOnHand.Should().Be(5);
    }

    [Fact]
    public async Task Summary_OnOrderValue_IsOpenBalanceAtCost()
    {
        using var owner = await factory.OwnerClientAsync();
        var before = await owner.GetFromJsonAsync<PurchasingSummaryDto>("/api/purchase-orders/summary");
        var supplier = await owner.CreateSupplierAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 5m));

        var po = await owner.CreatePoAsync(supplier.Id, new SavePurchaseOrderLineRequest(product.Id, "pc", 10, 5m, null));
        await owner.ReceiveAsync(supplier.Id, po.Id, new SaveStockReceiptLineRequest(product.Id, po.Lines[0].Id, "pc", 10, 4, 5m, null));
        var after = await owner.GetFromJsonAsync<PurchasingSummaryDto>("/api/purchase-orders/summary");

        after!.OpenPoCount.Should().Be(before!.OpenPoCount + 1);
        after.OnOrderValue.Should().Be(before.OnOrderValue + 30m);
        after.SupplierCount.Should().Be(before.SupplierCount + 1);
    }

    [Fact]
    public async Task CreateSupplier_DuplicateName_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();

        var response = await owner.PostAsJsonAsync("/api/suppliers", new SaveSupplierRequest { Name = supplier.Name.ToUpperInvariant() });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Seed_PurchaseOrders_AreSeededAndNumbersContinue()
    {
        using var owner = await factory.OwnerClientAsync();
        var supplier = await owner.CreateSupplierAsync();

        var seeded = await owner.GetFromJsonAsync<PagedResult<PurchaseOrderListItemDto>>("/api/purchase-orders?pageSize=200");
        var po = await owner.CreatePoAsync(supplier.Id);

        seeded!.Items.Should().Contain(p => p.Number == "PO-0232" && p.Status == PoStatus.PartlyReceived && p.SupplierName == "Luzon Grocery Distributors");
        seeded.Items.Should().Contain(p => p.Number == "PO-0233" && p.Status == PoStatus.Draft);
        string.CompareOrdinal(po.Number, "PO-0234").Should().BeGreaterThanOrEqualTo(0);
        po.Number.Should().MatchRegex(@"^PO-\d{4}$");
    }

    [Fact]
    public async Task Suppliers_AsCashier_Forbidden()
    {
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);

        (await cashier.GetAsync("/api/purchase-orders")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await cashier.PostAsJsonAsync("/api/suppliers", new SaveSupplierRequest { Name = "Nope" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
