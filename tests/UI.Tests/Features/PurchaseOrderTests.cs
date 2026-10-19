using Bunit;
using Contracts.Catalog;
using Contracts.Inventory;
using FluentAssertions;
using NSubstitute;
using UI.Features.Suppliers;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class PurchaseOrderTests : PosTestContext
{
    public PurchaseOrderTests() => SignInBackOffice("Manager", "Liza M.");

    [Fact]
    public void PoStepper_Sent_MarksDraftDoneAndSentCurrent()
    {
        var cut = Render<PoStepper>(p => p.Add(x => x.Status, PoStatus.Sent));

        var steps = cut.FindAll("li");
        steps.Select(s => s.TextContent.Trim()).Should().Equal("1 · Draft", "2 · Sent", "3 · Partly received", "4 · Received");
        steps.Select(s => s.GetAttribute("data-state")).Should().Equal("done", "now", "todo", "todo");
        cut.Find("[aria-current=step]").TextContent.Trim().Should().Be("2 · Sent");
    }

    [Fact]
    public void PoStepper_Received_MarksEveryStepDone()
    {
        var cut = Render<PoStepper>(p => p.Add(x => x.Status, PoStatus.Received));

        cut.FindAll("li").Select(s => s.GetAttribute("data-state")).Should().AllBe("done");
        cut.FindAll("[aria-current=step]").Should().BeEmpty();
    }

    [Fact]
    public void PurchaseOrderPanel_AddSuggestions_AddsLowStockLines()
    {
        var corned = StockData.CornedBeef();
        var pancit = StockData.Product("Pancit Canton Chilimansi 60g", "NDL-0061", "4800016644306", "pc", 13.2m, 16m, 48, 72, 288, false,
            new ProductUnitDto(Guid.NewGuid(), "box", 72, null, true));
        Orders.GetSuggestionsAsync(StockData.SupplierId, Arg.Any<CancellationToken>()).Returns(ApiResult<IReadOnlyList<PoSuggestionDto>>.Success(
        [
            new PoSuggestionDto(pancit.Id, pancit.Name, "box", 72, 4, 950.40m, 48, 72),
            new PoSuggestionDto(corned.Id, corned.Name, "box", 24, 2, 1140m, 0, 24),
        ]));
        Catalog.GetProductAsync(pancit.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(pancit));
        Catalog.GetProductAsync(corned.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(corned));

        var cut = Render<PurchaseOrderPanel>(p => p
            .Add(x => x.IsNew, true)
            .Add(x => x.NewSupplierId, StockData.SupplierId)
            .Add(x => x.Suppliers, [StockData.Luzon()]));

        cut.WaitForAssertion(() => cut.Find(".suggest").TextContent.Should()
            .Contain("2 low-stock items usually come from this supplier. Quantities are set to reach each reorder qty."));
        cut.FindAll("[role=row]").Should().BeEmpty();

        cut.Find("button.suggest-btn").Click();

        cut.WaitForAssertion(() => cut.FindAll("[role=row]").Should().HaveCount(3));
        cut.Find("input[aria-label='Order quantity of Pancit Canton Chilimansi 60g']").GetAttribute("value").Should().Be("4");
        cut.Find("input[aria-label='Order quantity of Corned Beef 150g']").GetAttribute("value").Should().Be("2");
        var pancitRow = cut.FindAll("[role=row]").Single(r => r.TextContent.Contains("Pancit"));
        pancitRow.TextContent.Should().Contain("Low · reorder at 72").And.Contain("48 pcs").And.Contain("₱3,801.60");
        cut.FindAll("[role=row]").Single(r => r.TextContent.Contains("Corned")).TextContent.Should().Contain("Out of stock");
        var button = cut.Find("button.suggest-btn");
        button.TextContent.Trim().Should().Be("Added to this PO");
        button.HasAttribute("disabled").Should().BeTrue();
        cut.Find(".total").TextContent.Should().Be("₱6,081.60");
    }

    [Fact]
    public void PurchaseOrderPanel_SuggestionWithNothingToOrder_StartsAtOnePack()
    {
        var corned = StockData.CornedBeef();
        Orders.GetSuggestionsAsync(StockData.SupplierId, Arg.Any<CancellationToken>()).Returns(ApiResult<IReadOnlyList<PoSuggestionDto>>.Success(
            [new PoSuggestionDto(corned.Id, corned.Name, "box", 24, 0, 1140.0008m, 20, 24)]));
        Catalog.GetProductAsync(corned.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(corned));

        var cut = Render<PurchaseOrderPanel>(p => p
            .Add(x => x.IsNew, true)
            .Add(x => x.NewSupplierId, StockData.SupplierId)
            .Add(x => x.Suppliers, [StockData.Luzon()]));
        cut.WaitForAssertion(() => cut.Find("button.suggest-btn"));
        cut.Find(".suggest").TextContent.Should().Contain("1 low-stock item usually comes from this supplier.");

        cut.Find("button.suggest-btn").Click();

        cut.WaitForAssertion(() => cut.Find("input[aria-label='Order quantity of Corned Beef 150g']").GetAttribute("value").Should().Be("1"));
        cut.Find("input[aria-label='Cost per unit of Corned Beef 150g']").GetAttribute("value").Should().Be("1140.00");
        cut.Find(".total").TextContent.Should().Be("₱1,140.00");
    }

    [Fact]
    public void PurchaseOrderPanel_ReadOnly_ShowsDraftWithoutEditing()
    {
        var pancit = StockData.Product("Pancit Canton Chilimansi 60g", "NDL-0061", null, "pc", 13.2417m, 16m, 48, 72, 288, false,
            new ProductUnitDto(Guid.NewGuid(), "box", 72, null, true));
        var po = new PurchaseOrderDto(Guid.NewGuid(), "PO-0233", StockData.SupplierId, "Luzon Grocery Distributors", "orders@luzon.example", "30-day terms",
            PoStatus.Draft, null, null, 3814m, DateTime.UtcNow, "Liza M.", null,
            [new PurchaseOrderLineDto(Guid.NewGuid(), pancit.Id, pancit.Name, pancit.Sku, "box", 72, 4, 0, 953.4024m, 3813.61m, 48, 72, null)]);
        Orders.GetOrderAsync(po.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<PurchaseOrderDto>.Success(po));
        Catalog.GetProductAsync(pancit.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(pancit));

        var cut = Render<PurchaseOrderPanel>(p => p
            .Add(x => x.PoId, po.Id)
            .Add(x => x.ReadOnly, true)
            .Add(x => x.Suppliers, [StockData.Luzon()]));

        cut.WaitForAssertion(() => cut.Find(".po-no").TextContent.Should().Be("PO-0233"));
        cut.FindAll("input[aria-label^='Order quantity']").Should().BeEmpty();
        var buttons = cut.FindAll("button").Select(b => b.TextContent.Trim()).ToList();
        buttons.Should().Contain("Print PO").And.NotContain("Save draft").And.NotContain("Send to supplier").And.NotContain("Cancel PO");
        var cost = cut.FindAll("[role=row]").Single(r => r.TextContent.Contains("Pancit")).QuerySelector("span.dim[title]")!;
        cost.TextContent.Should().Be("₱953.40");
        cost.GetAttribute("title").Should().Be("₱953.4024");
        Orders.DidNotReceiveWithAnyArgs().GetSuggestionsAsync(default, default);
    }

    [Fact]
    public void PurchaseOrderPanel_SupplierWithoutEmail_DisablesEmailWithHint()
    {
        var softdrink = StockData.Softdrink();
        Catalog.GetProductAsync(softdrink.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(softdrink));

        var cut = Render<PurchaseOrderPanel>(p => p
            .Add(x => x.IsNew, true)
            .Add(x => x.NewSupplierId, StockData.SupplierId)
            .Add(x => x.NewProductIds, [softdrink.Id])
            .Add(x => x.Suppliers, [StockData.Luzon(email: null)]));

        cut.WaitForAssertion(() => cut.Find("button.send").HasAttribute("disabled").Should().BeFalse());
        cut.Find("input[aria-label='Order quantity of Softdrink 1.5L']").GetAttribute("value").Should().Be("4", "48 − 9 = 39 bottles → 4 cases of 12");
        cut.Find("button.send").Click();

        var email = cut.Find("input[aria-label='Email the PO to the supplier']");
        email.HasAttribute("disabled").Should().BeTrue();
        cut.Find("[role=dialog]").TextContent.Should().Contain("This supplier has no email address");
    }
}
