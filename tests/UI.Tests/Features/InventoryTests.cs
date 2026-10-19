using Bunit;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Contracts.Settings;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Features.Inventory;
using UI.Services.Api;
using UI.Services.Auth;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class InventoryTests : PosTestContext
{
    [Fact]
    public void StockIn_ReceivedLessThanOrdered_WarnsAndKeepsPoOpen()
    {
        SignInBackOffice("Manager", "Liza M.");
        var softdrink = StockData.Softdrink();
        var poId = Guid.NewGuid();
        var po = new PurchaseOrderDto(poId, "PO-0232", StockData.SupplierId, "Luzon Grocery Distributors", null, "30-day terms", PoStatus.Sent,
            null, null, 3024m, DateTime.UtcNow.AddDays(-3), "Liza M.", DateTime.UtcNow.AddDays(-3),
            [new PurchaseOrderLineDto(Guid.NewGuid(), softdrink.Id, softdrink.Name, softdrink.Sku, "case", 12, 4, 0, 756m, 3024m, 9, 24, null)]);
        Suppliers.GetSuppliersAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<SupplierDto>>.Success([StockData.Luzon()]));
        Orders.GetOrderAsync(poId, Arg.Any<CancellationToken>()).Returns(ApiResult<PurchaseOrderDto>.Success(po));
        Catalog.GetProductAsync(softdrink.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(softdrink));

        var cut = Render<StockInTab>(p => p.Add(x => x.PoId, poId));

        cut.WaitForAssertion(() => cut.Find("input[aria-label='Received quantity of Softdrink 1.5L']").GetAttribute("value").Should().Be("4"));
        cut.Markup.Should().NotContain("The PO stays open");

        cut.Find("input[aria-label='Received quantity of Softdrink 1.5L']").Change("3");

        var row = cut.FindAll("[role=row]").Single(r => r.TextContent.Contains("Softdrink 1.5L"));
        row.ClassList.Should().Contain("warn");
        row.TextContent.Should().Contain("36 bottles").And.Contain("₱2,268.00");
        cut.Find("[role=status].short").TextContent.Should().Be("Softdrink 1.5L: 1 case short. The PO stays open for the balance.");
    }

    [Fact]
    public void StockIn_PostWithNothingReceived_ShowsErrorWithoutCallingApi()
    {
        SignInBackOffice("Manager", "Liza M.");
        var (po, _) = GivenPo(PoStatus.Sent);

        var cut = Render<StockInTab>(p => p.Add(x => x.PoId, po.Id));
        cut.WaitForAssertion(() => cut.Find("input[aria-label='Received quantity of Softdrink 1.5L']"));
        cut.Find("input[aria-label='Received quantity of Softdrink 1.5L']").Change("0");
        cut.FindAll("button").Single(b => b.TextContent == "Post to stock").Click();

        cut.Find("[role=alert]").TextContent.Should().Contain("Enter a received quantity for at least one item before posting.");
        Inventory.DidNotReceiveWithAnyArgs().CreateReceiptAsync(default!, default);
    }

    [Fact]
    public void StockIn_ReceivedInSmallerPack_CountsShortInPoUnitsAndSendsLineUnits()
    {
        SignInBackOffice("Manager", "Liza M.");
        var (po, softdrink) = GivenPo(PoStatus.PartlyReceived);
        Inventory.CreateReceiptAsync(default!, default).ReturnsForAnyArgs(ApiResult<StockReceiptDto>.Success(new StockReceiptDto(
            Guid.NewGuid(), "RCV-0002", StockData.SupplierId, "Luzon Grocery Distributors", po.Id, po.Number, null,
            DateOnly.FromDateTime(DateTime.Today), ReceiptStatus.Posted, 2268m, DateTime.UtcNow, "Liza M.", DateTime.UtcNow, [])));

        var cut = Render<StockInTab>(p => p.Add(x => x.PoId, po.Id));
        cut.WaitForAssertion(() => cut.Find("select[aria-label='Unit for Softdrink 1.5L']"));
        cut.Find("select[aria-label='Unit for Softdrink 1.5L']").Change("bottle");
        cut.Find("input[aria-label='Received quantity of Softdrink 1.5L']").GetAttribute("value").Should().Be("48", "4 cases are 48 bottles");
        cut.Find("input[aria-label='Received quantity of Softdrink 1.5L']").Change("36");
        cut.Find("input[aria-label='Expiry date of Softdrink 1.5L']").Change("2027-03-14");

        var row = cut.FindAll("[role=row]").Single(r => r.TextContent.Contains("Softdrink 1.5L"));
        row.TextContent.Should().Contain("4 case").And.Contain("36 bottles").And.Contain("₱2,268.00");
        cut.Find("[role=status].short").TextContent.Should().Be("Softdrink 1.5L: 1 case short. The PO stays open for the balance.");

        cut.FindAll("button").Single(b => b.TextContent == "Post to stock").Click();

        cut.WaitForAssertion(() => Inventory.Received(1).CreateReceiptAsync(
            Arg.Is<SaveStockReceiptRequest>(r => r.Post && r.PurchaseOrderId == po.Id && r.Lines.Count == 1
                && r.Lines[0].UnitName == "bottle" && r.Lines[0].ReceivedQty == 36 && r.Lines[0].OrderedQty == 48
                && r.Lines[0].CostPerUnit == 63m && r.Lines[0].PurchaseOrderLineId == po.Lines[0].Id
                && r.Lines[0].ExpiryDate == new DateOnly(2027, 3, 14)),
            Arg.Any<CancellationToken>()));
    }

    [Fact]
    public void StockIn_ServerValidation_ShowsLineErrorInlineAndOthersInBanner()
    {
        SignInBackOffice("Manager", "Liza M.");
        var (po, _) = GivenPo(PoStatus.Sent);
        Inventory.CreateReceiptAsync(default!, default).ReturnsForAnyArgs(ApiResult<StockReceiptDto>.Fail(ApiStatus.Invalid, new Problem(
            "One or more validation errors occurred.", null, new Dictionary<string, string[]>
            {
                ["lines[0].ExpiryDate"] = ["Softdrink 1.5L tracks expiry: enter the expiry date."],
                ["lines"] = ["Receive at least one item before posting."],
            })));

        var cut = Render<StockInTab>(p => p.Add(x => x.PoId, po.Id));
        cut.WaitForAssertion(() => cut.Find("input[aria-label='Expiry date of Softdrink 1.5L']"));
        cut.Find("input[aria-label='Expiry date of Softdrink 1.5L']").Change("2027-03-14");
        cut.FindAll("button").Single(b => b.TextContent == "Post to stock").Click();

        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Be("Receive at least one item before posting."));
        cut.FindAll("[role=row]").Single(r => r.TextContent.Contains("Softdrink 1.5L")).TextContent
            .Should().Contain("Softdrink 1.5L tracks expiry: enter the expiry date.");
    }

    [Fact]
    public void StockIn_AgainstDraftPo_PrefillsTheLines()
    {
        SignInBackOffice("Manager", "Liza M.");
        var (po, _) = GivenPo(PoStatus.Draft);

        var cut = Render<StockInTab>(p => p.Add(x => x.PoId, po.Id));

        cut.WaitForAssertion(() => cut.Find("input[aria-label='Received quantity of Softdrink 1.5L']").GetAttribute("value").Should().Be("4"));
        cut.FindAll("[role=alert]").Should().BeEmpty();
    }

    [Fact]
    public void InventoryPage_PinRole_StockInIsViewOnly()
    {
        SignInAtCounter("Cashier");
        SetPermissions(new PermissionDto(UserRole.Cashier, PermissionKey.ManageStock, PermissionMode.Pin));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/inventory?tab=in");

        var cut = Render<InventoryPage>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Receiving needs full stock access"));
        cut.Find("[role=note]").TextContent.Should().Contain("View only");
        cut.FindAll("button").Should().NotContain(b => b.TextContent == "Post to stock");
        Suppliers.DidNotReceiveWithAnyArgs().GetSuppliersAsync(default, default);
    }

    [Fact]
    public void Adjustments_DamagedQty_ShowsValueAtCostAndStockAfter()
    {
        SignInBackOffice("Manager", "Liza M.");
        var softdrink = StockData.Softdrink();
        GivenScannable(softdrink);

        var cut = Render<AdjustmentsTab>(p => p.Add(x => x.NeedsPin, false));
        PickByScan(cut, softdrink);
        cut.Find("input.qty").Input("2");

        cut.Find("[data-testid=adj-live]").TextContent.Should()
            .Be("Value written off at cost: ₱126.00. Stock after: 7 bottles (below reorder level 24).");
    }

    [Fact]
    public void InventoryPage_CashierWithPinPermission_AdjustmentAsksForManagerPin()
    {
        SignInAtCounter("Cashier");
        SetPermissions(new PermissionDto(UserRole.Cashier, PermissionKey.ManageStock, PermissionMode.Pin));
        Approvals.GetApproversAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterUserDto>>.Success(
            [new CounterUserDto(Guid.NewGuid(), "Liza M.", "LM", UserRole.Manager)]));
        var softdrink = StockData.Softdrink();
        GivenScannable(softdrink);
        Services.GetRequiredService<NavigationManager>().NavigateTo("/inventory?tab=adj");

        var cut = Render<InventoryPage>();
        cut.WaitForAssertion(() => cut.Find("button.save"));
        PickByScan(cut, softdrink);
        cut.Find("input.qty").Input("2");
        cut.Find("button.save").TextContent.Should().Be("Save · manager PIN");
        cut.Find("button.save").Click();

        cut.WaitForAssertion(() => cut.Find("[role=dialog]").GetAttribute("aria-label").Should().Be("Approve stock adjustment"));
        cut.Find("[role=dialog]").TextContent.Should().Contain("Damaged: Softdrink 1.5L −2 bottles").And.Contain("Value at cost ₱126.00");
        Inventory.DidNotReceiveWithAnyArgs().CreateAdjustmentAsync(default!, default);
    }

    [Fact]
    public void InventoryPage_ManagerAllowed_AdjustmentPostsWithoutPin()
    {
        SignInBackOffice("Manager", "Liza M.");
        var softdrink = StockData.Softdrink();
        GivenScannable(softdrink);
        Inventory.CreateAdjustmentAsync(default!, default).ReturnsForAnyArgs(
            ApiResult<StockAdjustmentDto>.Success(StockData.Adjustment(softdrink, AdjustmentReason.Damaged, -2)));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/inventory?tab=adj");

        var cut = Render<InventoryPage>();
        cut.WaitForAssertion(() => cut.Find("button.save"));
        PickByScan(cut, softdrink);
        cut.Find("input.qty").Input("2");
        cut.Find("button.save").TextContent.Should().Be("Save adjustment");
        cut.Find("button.save").Click();

        cut.WaitForAssertion(() => Inventory.Received(1).CreateAdjustmentAsync(
            Arg.Is<CreateAdjustmentRequest>(r => r.ProductId == softdrink.Id && r.Qty == -2 && r.Reason == AdjustmentReason.Damaged && r.ApprovalToken == null),
            Arg.Any<CancellationToken>()));
        cut.FindAll("[role=dialog]").Should().BeEmpty();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("ADJ-0088 saved"));
    }

    [Fact]
    public void InventoryPage_RoleDenied_RedirectsToStartWithNotice()
    {
        SignInAtCounter("Cashier");
        Services.GetRequiredService<NavigationManager>().NavigateTo("/inventory");

        var cut = Render<InventoryPage>();

        var nav = Services.GetRequiredService<NavigationManager>();
        cut.WaitForAssertion(() => nav.Uri.Should().EndWith("/counter"));
        var access = Services.GetRequiredService<AccessState>();
        access.Notice.Should().Be("You don't have access to Inventory. Ask the owner to allow “Receive and adjust stock” for your role in Settings.");
        access.NoticePath.Should().Be("/counter");
    }

    [Fact]
    public void StockCount_CountedLines_ShowVarianceAndValueAtCost()
    {
        SignInBackOffice("Manager", "Liza M.");
        var countId = Guid.NewGuid();
        var started = DateTime.UtcNow.AddHours(-2);
        Inventory.GetCountsAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<StockCountListItemDto>>.Success(
            [new StockCountListItemDto(countId, 12, "Canned goods aisle", StockCountStatus.InProgress, started, "Liza M.", 4, 3)]));
        Inventory.GetCountAsync(countId, Arg.Any<CancellationToken>()).Returns(ApiResult<StockCountDto>.Success(new StockCountDto(
            countId, 12, "Canned goods aisle", StockCountStatus.InProgress, started, "Liza M.", null, 4, 3,
            [
                Line("Sardines in Tomato Sauce 155g", 210, 207, 210, -3, -68.40m),
                Line("Corned Beef 150g", 48, 48, 48, 0, 0),
                Line("Meat Loaf 150g", 36, 38, 36, 2, 64m),
                Line("Tuna Flakes in Oil 155g", 72, null, null, null, null),
            ])));

        var cut = Render<StockCountTab>();

        cut.WaitForAssertion(() => cut.Find("[role=progressbar]").GetAttribute("aria-label").Should().Be("3 of 4 products counted"));
        cut.Markup.Should().Contain("Count #12 · Canned goods aisle");
        Row(cut, "Sardines").QuerySelector(".variance")!.TextContent.Should().Be("−3");
        Row(cut, "Sardines").QuerySelector(".value")!.TextContent.Should().Be("−₱68.40");
        Row(cut, "Meat Loaf").QuerySelector(".variance")!.TextContent.Should().Be("+2");
        Row(cut, "Meat Loaf").QuerySelector(".value")!.TextContent.Should().Be("+₱64.00");
        Row(cut, "Corned Beef").QuerySelector(".value")!.TextContent.Should().Be("₱0.00");
        var tuna = cut.Find("input[aria-label='Counted quantity of Tuna Flakes in Oil 155g']");
        tuna.GetAttribute("value").Should().BeEmpty();
        tuna.GetAttribute("placeholder").Should().Be("Not counted");
        Row(cut, "Tuna").QuerySelector(".variance")!.TextContent.Should().BeEmpty();
    }

    [Fact]
    public void StockCount_FinishAndPost_ShowsPostedCountWithoutInputs()
    {
        SignInBackOffice("Manager", "Liza M.");
        var countId = Guid.NewGuid();
        var started = DateTime.UtcNow.AddHours(-1);
        StockCountLineDto[] counted =
        [
            Line("Corned Beef 150g", 88, 87, 87, 0, 0),
            Line("Sardines in Tomato Sauce 155g", 346, 345, 346, -1, -22.80m),
        ];
        Inventory.GetCountsAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<StockCountListItemDto>>.Success(
            [new StockCountListItemDto(countId, 1, "Canned goods aisle", StockCountStatus.InProgress, started, "Owner", 2, 2)]));
        Inventory.GetCountAsync(countId, Arg.Any<CancellationToken>()).Returns(ApiResult<StockCountDto>.Success(new StockCountDto(
            countId, 1, "Canned goods aisle", StockCountStatus.InProgress, started, "Owner", null, 2, 2, counted)));
        Inventory.PostCountAsync(countId, Arg.Any<CancellationToken>()).Returns(ApiResult<StockCountDto>.Success(new StockCountDto(
            countId, 1, "Canned goods aisle", StockCountStatus.Posted, started, "Owner", DateTime.UtcNow, 2, 2, counted)));

        var cut = Render<StockCountTab>();
        cut.WaitForAssertion(() => cut.Find("button.finish"));
        cut.Find("button.finish").Click();
        cut.Find("[role=dialog]").TextContent.Should().Contain("Stock is set to what you counted for 2 products. Total variance at cost: −₱22.80.");
        cut.Find("[role=dialog] button.confirm").Click();

        cut.WaitForAssertion(() => cut.Find("[role=status].banner-ok").TextContent.Should().Contain("Count #1 posted · 1 product adjusted."));
        cut.FindAll("input[aria-label^='Counted quantity']").Should().BeEmpty();
        cut.FindAll("button.finish").Should().BeEmpty();
        cut.Markup.Should().Contain("Posted");
    }

    [Fact]
    public void Expiry_Buckets_RenderCountsValueAndAdvice()
    {
        SignInBackOffice("Manager", "Liza M.");
        Inventory.GetExpiryAsync(default).ReturnsForAnyArgs(ApiResult<ExpirySummaryDto>.Success(new ExpirySummaryDto(
            [
                new ExpiryBucketDto(ExpiryStatus.Expired, 2, 214m),
                new ExpiryBucketDto(ExpiryStatus.Within7Days, 5, 380m),
                new ExpiryBucketDto(ExpiryStatus.Within30Days, 11, 2400m),
            ],
            [
                Lot("Bread Loaf Classic", ExpiryStatus.Expired, -1, 3, "pc"),
                Lot("Fresh Milk 1L", ExpiryStatus.Within7Days, 3, 8, "box"),
                Lot("Eggs, Large", ExpiryStatus.Within30Days, 14, 120, "pc"),
            ])));

        var cut = Render<ExpiryTab>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=bucket-Expired]"));
        cut.Find("[data-testid=bucket-Expired]").TextContent.Should().Contain("Expired").And.Contain("2 lots").And.Contain("₱214.00 at cost · pull from shelf");
        cut.Find("[data-testid=bucket-Within7Days]").TextContent.Should().Contain("Within 7 days").And.Contain("5 lots").And.Contain("Mark down or return to supplier");
        cut.Find("[data-testid=bucket-Within30Days]").TextContent.Should().Contain("Within 30 days").And.Contain("11 lots").And.Contain("Move to the front of the shelf");
        Row(cut, "Bread Loaf").TextContent.Should().Contain("3 pcs").And.Contain("Expired").And.Contain("Write off");
        Row(cut, "Fresh Milk").TextContent.Should().Contain("8 boxes").And.Contain("3 days").And.Contain("Mark down");
        Row(cut, "Eggs, Large").TextContent.Should().Contain("14 days").And.Contain("Sell first");
    }

    [Fact]
    public void Expiry_WriteOffWhenPinNeeded_OpensLotWriteOffApproval()
    {
        SignInAtCounter("Cashier");
        Approvals.GetApproversAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterUserDto>>.Success(
            [new CounterUserDto(Guid.NewGuid(), "Liza M.", "LM", UserRole.Manager)]));
        Inventory.GetExpiryAsync(default).ReturnsForAnyArgs(ApiResult<ExpirySummaryDto>.Success(new ExpirySummaryDto(
            [new ExpiryBucketDto(ExpiryStatus.Expired, 1, 42m)], [Lot("Bread Loaf Classic", ExpiryStatus.Expired, -1, 3, "pc")])));

        var cut = Render<ExpiryTab>(p => p.Add(x => x.NeedsPin, true));
        cut.WaitForAssertion(() => cut.Find("button.action"));
        cut.Find("button.action").Click();

        cut.WaitForAssertion(() => cut.Find("[role=dialog]").GetAttribute("aria-label").Should().Be("Approve write-off"));
        Inventory.DidNotReceiveWithAnyArgs().WriteOffLotAsync(default, default!, default);
    }

    /// <summary>PO-0232 for 4 cases of Softdrink 1.5L (₱756 a case), none received yet.</summary>
    private (PurchaseOrderDto Po, ProductDto Softdrink) GivenPo(PoStatus status)
    {
        var softdrink = StockData.Softdrink();
        var po = new PurchaseOrderDto(Guid.NewGuid(), "PO-0232", StockData.SupplierId, "Luzon Grocery Distributors", null, "30-day terms", status,
            null, null, 3024m, DateTime.UtcNow.AddDays(-3), "Liza M.", status == PoStatus.Draft ? null : DateTime.UtcNow.AddDays(-3),
            [new PurchaseOrderLineDto(Guid.NewGuid(), softdrink.Id, softdrink.Name, softdrink.Sku, "case", 12, 4, 0, 756m, 3024m, 9, 24, null)]);
        Suppliers.GetSuppliersAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<SupplierDto>>.Success([StockData.Luzon()]));
        Orders.GetOrderAsync(po.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<PurchaseOrderDto>.Success(po));
        Catalog.GetProductAsync(softdrink.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(softdrink));
        return (po, softdrink);
    }

    private void GivenScannable(ProductDto product)
    {
        Catalog.ByBarcodeAsync(product.Barcode!, Arg.Any<CancellationToken>())
            .Returns(ApiResult<BarcodeLookupDto>.Success(new BarcodeLookupDto(StockData.Counter(product), product.BaseUnit, 1)));
        Catalog.GetProductAsync(product.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(product));
    }

    /// <summary>Scans the product's barcode into the Product picker (input + Enter, like a scanner).</summary>
    private static void PickByScan<T>(IRenderedComponent<T> cut, ProductDto product)
        where T : IComponent
    {
        var picker = cut.Find("input[aria-label='Product']");
        picker.Input(product.Barcode);
        picker.KeyDown(new KeyboardEventArgs { Key = "Enter" });
        cut.WaitForAssertion(() => cut.Markup.Should().Contain(product.Sku));
    }

    private static AngleSharp.Dom.IElement Row<T>(IRenderedComponent<T> cut, string product)
        where T : IComponent =>
        cut.FindAll("[role=row]").Single(r => r.TextContent.Contains(product));

    private static StockCountLineDto Line(string name, decimal system, decimal? counted, decimal? expected, decimal? variance, decimal? value) =>
        new(Guid.NewGuid(), name, "SKU", "can", system, counted, counted is null ? null : DateTime.UtcNow, expected, variance, value);

    private static LotDto Lot(string name, ExpiryStatus status, int days, decimal qty, string unit) =>
        new(Guid.NewGuid(), Guid.NewGuid(), name, unit, "RCV-0004", "PO-0225", new DateOnly(2026, 10, 10),
            DateOnly.FromDateTime(DateTime.Today.AddDays(days)), qty, qty, qty * 10, days, status, LotFlag.None);
}
