using Bunit;
using Contracts.Inventory;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Features.Labels;
using UI.Platform;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class LabelsTests : PosTestContext
{
    private readonly LabelProductDto _pancit = new(Guid.NewGuid(), "Pancit Canton Chilimansi 60g", "4800016644306", "pc", 16m,
        [StockData.MinQtyTier(1, "Wholesale 1", 12, 15m), StockData.MinQtyTier(2, "Per Box (72)", 72, 14.25m), StockData.ManualTier(3, "Dealer", 14m)]);

    private readonly LabelProductDto _soap = new(Guid.NewGuid(), "Bath Soap 90g", null, "pc", 38m, [StockData.ManualTier(1, "Suki", 34m)]);

    public LabelsTests()
    {
        SignInBackOffice();
        Catalog.GetByIdsAsync(default!, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<LabelProductDto>>.Success([_pancit, _soap]));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/labels?ids={_pancit.Id},{_soap.Id}");
    }

    [Fact]
    public void Labels_MoreCopies_UpdatesTotalAndPreview()
    {
        var cut = Render<LabelsPage>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=labels-count]").TextContent.Should().Be("2 products · 2 labels"));
        cut.FindAll("[data-testid=label-preview]").Should().HaveCount(2);

        var more = cut.Find("button[aria-label='More copies of Pancit Canton Chilimansi 60g']");
        more.Click();
        more.Click();

        cut.Find("[data-testid=labels-count]").TextContent.Should().Be("2 products · 4 labels");
        cut.Find("button.print").TextContent.Should().Be("Print 4 labels · Ctrl+P");
        cut.FindAll("[data-testid=label-preview]").Should().HaveCount(4);
        cut.FindAll("[data-testid=labels-more]").Should().BeEmpty();
    }

    [Fact]
    public void Labels_ManyCopies_PreviewShowsAtMost24AndTheRestCount()
    {
        var cut = Render<LabelsPage>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=label-preview]").Should().HaveCount(2));
        var more = cut.Find("button[aria-label='More copies of Bath Soap 90g']");
        for (var i = 0; i < 29; i++)
        {
            more.Click();
        }

        cut.Find("[data-testid=labels-count]").TextContent.Should().Be("2 products · 31 labels");
        cut.FindAll("[data-testid=label-preview]").Should().HaveCount(24);
        cut.Find("[data-testid=labels-more]").TextContent.Should().Be("and 7 more");
    }

    [Fact]
    public void Labels_WholesaleToggle_ShowsMinQtyTierOnly()
    {
        var cut = Render<LabelsPage>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=label-preview]").Should().HaveCount(2));

        var pancitLabel = cut.FindAll("[data-testid=label-preview]")[0];
        pancitLabel.TextContent.Should().Contain("₱16.00").And.Contain("12+ ₱15.00");
        cut.FindAll("[data-testid=label-preview]")[1].TextContent.Should().NotContain("₱34.00", "manual tiers are never printed");

        cut.Find("input[type=checkbox]").Change(false);

        cut.FindAll("[data-testid=label-preview]")[0].TextContent.Should().NotContain("12+");
    }

    [Fact]
    public void Labels_Ean13AndMissingBarcode_DrawBarsOrWarn()
    {
        var cut = Render<LabelsPage>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=label-preview]").Should().HaveCount(2));

        cut.FindAll("[data-testid=label-preview]")[0].QuerySelector("svg")!.GetAttribute("data-modules").Should().Be("95");
        cut.FindAll("[data-testid=label-preview]")[0].TextContent.Should().Contain("4800016644306");
        cut.FindAll("[data-testid=label-preview]")[1].QuerySelector("svg").Should().BeNull();
        cut.Markup.Should().Contain("No barcode — generate one in Products");
        cut.Markup.Should().Contain("1 product has no barcode");
    }

    [Fact]
    public void Labels_Print_SendsEncodedHtmlForTheChosenSize()
    {
        var cut = Render<LabelsPage>();
        cut.WaitForAssertion(() => cut.FindAll("[data-testid=label-preview]").Should().HaveCount(2));
        cut.FindAll("button.size").Single(b => b.TextContent.Contains("50 × 30 mm roll")).Click();

        cut.Find("button.print").Click();

        cut.WaitForAssertion(() => DocumentPrinter.Received(1).PrintHtmlAsync(
            Arg.Is<string>(html => html.Contains("@page{size:50mm 30mm") && html.Contains("Pancit Canton Chilimansi 60g") && html.Contains("<svg")),
            PrintPageSize.Label50x30, Arg.Any<CancellationToken>()));
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Sent 2 labels to the printer"));
    }
}
