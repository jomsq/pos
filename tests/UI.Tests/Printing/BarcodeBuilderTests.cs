using Contracts.Inventory;
using Contracts.Settings;
using FluentAssertions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pricing;
using UI.Printing;
using UI.Resources;

namespace UI.Tests.Printing;

public sealed class BarcodeBuilderTests
{
    private static readonly DocumentLayout Layout = new(new StringLocalizer<Strings>(
        new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)));

    [Fact]
    public void BarcodeBuilder_Ean13_Produces95ModulesMatchingEncode()
    {
        const string code = "4800016644290";
        var pattern = BarcodeBuilder.Build(code)!;

        pattern.Symbology.Should().Be(BarcodeSymbology.Ean13);
        pattern.Modules.Should().Be(95);
        var modules = Ean13.Encode(code);
        pattern.Bars.Sum(b => b.Width).Should().Be(modules.Count(c => c == '1'));
        pattern.Bars.Should().OnlyContain(b => modules.Substring(b.X, b.Width).All(c => c == '1'));
        pattern.Bars[0].Should().Be(new BarcodeBar(0, 1), "the start guard is 101");
        pattern.Bars[^1].Should().Be(new BarcodeBar(94, 1), "the end guard is 101");
    }

    [Fact]
    public void BarcodeBuilder_Ean13Svg_HasViewBoxWithQuietZonesAndOneRectPerBar()
    {
        var pattern = BarcodeBuilder.Build("4801989111154")!;

        var svg = BarcodeBuilder.ToSvg(pattern, 34, 6);

        svg.Should().StartWith("<svg").And.Contain("viewBox=\"0 0 113 100\"").And.Contain("width=\"34mm\" height=\"6mm\"");
        System.Text.RegularExpressions.Regex.Matches(svg, "<rect ").Count.Should().Be(pattern.Bars.Count);
        svg.Should().Contain("<rect x=\"11\" y=\"0\" width=\"1\"", "the first bar starts after the 11-module quiet zone");
    }

    [Fact]
    public void BarcodeBuilder_NotEan13_FallsBackToCode39()
    {
        var pattern = BarcodeBuilder.Build("ABC-12")!;

        pattern.Symbology.Should().Be(BarcodeSymbology.Code39);
        pattern.Bars.Should().NotBeEmpty();
        BarcodeBuilder.Build("4800016644291")!.Symbology.Should().Be(BarcodeSymbology.Code39, "a wrong check digit is not EAN-13");
        BarcodeBuilder.Build("  ").Should().BeNull();
    }

    [Fact]
    public void DocumentLayout_Labels_EncodesNamesAndSetsPageSize()
    {
        var html = Layout.BuildLabels([new LabelItem("<b>Soap</b> & Co", "₱38.00", "12+ ₱34.00", "4800016644290")], LabelSize.Roll38x25);

        html.Should().Contain("@page{size:38mm 25mm;margin:0}");
        html.Should().Contain("&lt;b&gt;Soap&lt;/b&gt; &amp; Co").And.NotContain("<b>Soap");
        html.Should().Contain("viewBox=\"0 0 113 100\"").And.NotContain("<script");
    }

    [Fact]
    public void DocumentLayout_A4Sheet_Puts24LabelsPerPage()
    {
        var labels = Enumerable.Repeat(new LabelItem("Eggs", "₱9.00", null, null), 30).ToList();

        var html = Layout.BuildLabels(labels, LabelSize.A4Sheet);

        System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"sheet\">").Count.Should().Be(2);
        System.Text.RegularExpressions.Regex.Matches(html, "<div class=\"label\">").Count.Should().Be(30);
        html.Should().Contain("No barcode");
    }

    [Fact]
    public void DocumentLayout_PurchaseOrder_ListsLinesAndTotal()
    {
        var po = new PurchaseOrderDto(Guid.NewGuid(), "PO-0233", Guid.NewGuid(), "Luzon Grocery Distributors", "orders@luzon.example", "30-day terms",
            PoStatus.Draft, new DateOnly(2026, 10, 20), null, 3801.60m, new DateTime(2026, 10, 15, 2, 0, 0, DateTimeKind.Utc), "Liza M.", null,
            [new PurchaseOrderLineDto(Guid.NewGuid(), Guid.NewGuid(), "Pancit Canton Chilimansi 60g", "NDL-0061", "box", 72, 4, 0, 950.40m, 3801.60m, 48, 72, null)]);

        var html = Layout.BuildPurchaseOrder(po, new StoreSettingsDto { StoreName = "Mini Grocery" });

        html.Should().Contain("@page{size:A4;margin:0}").And.Contain("PURCHASE ORDER").And.Contain("PO-0233");
        html.Should().Contain("Pancit Canton Chilimansi 60g").And.Contain("4 box").And.Contain("₱950.40").And.Contain("₱3,801.60");
        html.Should().Contain("30-day terms").And.Contain("Tue, Oct 20, 2026").And.Contain("Prepared by Liza M.");
    }
}
