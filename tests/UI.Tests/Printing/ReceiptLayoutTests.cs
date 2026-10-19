using Contracts.Common;
using FluentAssertions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UI.Printing;
using UI.Resources;
using UI.Tests.Support;

namespace UI.Tests.Printing;

public sealed class ReceiptLayoutTests
{
    private static readonly ReceiptLayout Layout = new(new StringLocalizer<Strings>(
        new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance)));

    [Fact]
    public void ReceiptLayout_58mm_PrintsBirInvoiceAt32Columns()
    {
        var doc = Layout.BuildReceipt(TestData.DesignReceipt(), PaperWidth.Mm58, reprint: false);

        var text = doc.ToPlainText();

        doc.Columns.Should().Be(32);
        text.Should().OnlyContain(l => l.Length <= 32);
        text.Should().Contain(l => l.Trim() == "SALES INVOICE");
        text.Should().Contain("SI No.                  00000418");
        text.Should().Contain("Items                         30");
        text.Should().Contain("Total at retail           857.00");
        text.Should().Contain("Tier savings              -21.00");
        text.Should().Contain(l => l.StartsWith("TOTAL", StringComparison.Ordinal) && l.EndsWith("P836.00", StringComparison.Ordinal) && l.Length <= 16);
        text.Should().Contain("Cash                    1,000.00");
        text.Should().Contain("Change                    164.00");
        text.Should().Contain("VATable Sales             746.43");
        text.Should().Contain("VAT Amount (12%)           89.57");
        text.Should().Contain("VAT-Exempt Sales            0.00");
        text.Should().Contain("Zero-Rated Sales            0.00");
        text.Should().Contain(l => l.StartsWith("Customer: ___", StringComparison.Ordinal));
        // 33 characters: wraps onto two centred lines on 58 mm paper.
        text.Should().Contain(l => l.Trim() == "THIS SERVES AS YOUR SALES");
        text.Should().Contain(l => l.Trim() == "INVOICE");
        text.Should().Contain("12 pc x 15.00             180.00");
        text.Should().Contain(" Wholesale 1 · save 12.00");
        text.Should().NotContain(l => l.Contains("REPRINT"));
    }

    [Fact]
    public void ReceiptLayout_80mmReprint_HasBannerAnd48Columns()
    {
        var doc = Layout.BuildReceipt(TestData.DesignReceipt(), PaperWidth.Mm80, reprint: true);

        var text = doc.ToPlainText();

        doc.Columns.Should().Be(48);
        text.Should().OnlyContain(l => l.Length <= 48);
        text[0].Trim().Should().Be("*** REPRINT ***");
        text.Should().Contain(l => l.StartsWith("No. of items", StringComparison.Ordinal) && l.EndsWith("30", StringComparison.Ordinal));
    }

    [Fact]
    public void ReceiptLayout_ScPwdDiscount_PrintsIdAndName()
    {
        var receipt = TestData.DesignReceipt() with { DiscountKind = DiscountKind.ScPwd, DiscountIdNumber = "0123-4567", DiscountIdName = "Lola Basyang" };

        var text = Layout.BuildReceipt(receipt, PaperWidth.Mm58, reprint: false).ToPlainText();

        text.Should().Contain("SC/PWD ID No.: 0123-4567");
        text.Should().Contain("Name: Lola Basyang");
        text.Should().Contain(l => l.StartsWith("Signature:", StringComparison.Ordinal));
    }

    [Fact]
    public void ReceiptDocument_LongLabel_WrapsWithinWidth()
    {
        var doc = new ReceiptDocument(PaperWidth.Mm58, [new ReceiptLine(ReceiptLineKind.Pair, "Sardines in Tomato Sauce with Chili 155g extra", "1,234.00")]);

        var text = doc.ToPlainText();

        text.Should().OnlyContain(l => l.Length <= 32);
        text[^1].Should().EndWith("1,234.00");
    }

    [Fact]
    public void Code39_SiNumber_StartsAndEndsWithStopCharacter()
    {
        var bars = Code39.Encode("SI-00000418");

        // 13 characters (with * start/stop) × 9 elements + 12 gaps
        bars.Should().HaveCount(13 * 9 + 12);
        bars[0].IsBar.Should().BeTrue();
        bars.Count(b => b.Width == 3).Should().Be(13 * 3);
    }
}
