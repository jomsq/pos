using Contracts.Common;
using Contracts.Shifts;
using FluentAssertions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UI.Printing;
using UI.Resources;
using UI.Tests.Support;

namespace UI.Tests.Printing;

public sealed class Phase3LayoutTests
{
    private static readonly IStringLocalizer<Strings> L = new StringLocalizer<Strings>(
        new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance));

    private static readonly ReceiptLayout Layout = new(L);

    [Fact]
    public void BuildRefundSlip_58mm_ShowsNumbersLinesTotalAndMethod()
    {
        var text = Layout.BuildRefundSlip(Phase3Data.Refund(), PaperWidth.Mm58, reprint: false).ToPlainText();

        text.Should().OnlyContain(l => l.Length <= 32);
        text.Should().Contain(l => l.Trim() == "REFUND SLIP");
        text.Should().Contain("RF No.                  00000021");
        text.Should().Contain("Original SI No.         00000402");
        text.Should().Contain("Sardines in Tomato Sauce 155g");
        text.Should().Contain("2 can x 25.50              51.00");
        text.Should().Contain(" Wholesale 1");
        text.Should().Contain(l => l.StartsWith("REFUND", StringComparison.Ordinal) && l.EndsWith("P51.00", StringComparison.Ordinal) && l.Length <= 16);
        text.Should().Contain("Refunded by                 Cash");
        text.Should().Contain("Reason         Damaged / spoiled");
        text.Should().Contain("Returned to stock             No");
        text.Should().Contain("Approved by              Liza M.");
        text.Should().Contain(l => l.Trim() == "RF-00000021");
        text.Should().NotContain(l => l.Contains("REPRINT"));
    }

    [Fact]
    public void BuildRefundSlip_Reprint_HasBanner()
    {
        var text = Layout.BuildRefundSlip(Phase3Data.Refund(), PaperWidth.Mm80, reprint: true).ToPlainText();

        text[0].Trim().Should().Be("*** REPRINT ***");
        text.Should().OnlyContain(l => l.Length <= 48);
    }

    [Fact]
    public void BuildZReading_80mm_PrintsBirFields()
    {
        var text = Layout.BuildZReading(Phase3Data.ZReading(), PaperWidth.Mm80).ToPlainText();

        text.Should().OnlyContain(l => l.Length <= 48);
        text.Should().Contain(l => l.Trim() == "Z-READING · END OF DAY");
        text.Should().Contain(l => l.StartsWith("Z counter", StringComparison.Ordinal) && l.EndsWith("0012", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Business date", StringComparison.Ordinal) && l.EndsWith("10/15/2026", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Beg. SI No.", StringComparison.Ordinal) && l.EndsWith("00000301", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("End SI No.", StringComparison.Ordinal) && l.EndsWith("00000504", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("End return No.", StringComparison.Ordinal) && l.EndsWith("00000021", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Previous reading", StringComparison.Ordinal) && l.EndsWith("1,250,000.00", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Present reading", StringComparison.Ordinal) && l.EndsWith("1,268,789.50", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Gross amount", StringComparison.Ordinal) && l.EndsWith("19,384.80", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Less return", StringComparison.Ordinal) && l.EndsWith("171.00", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Net amount", StringComparison.Ordinal) && l.EndsWith("18,789.50", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("SC discount (4)", StringComparison.Ordinal) && l.EndsWith("150.30", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("PWD discount (2)", StringComparison.Ordinal) && l.EndsWith("64.00", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("VAT on returns", StringComparison.Ordinal) && l.EndsWith("18.32", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Cash (162)", StringComparison.Ordinal) && l.EndsWith("14,226.50", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Cash refunds (2)", StringComparison.Ordinal) && l.EndsWith("171.00", StringComparison.Ordinal));
        text.Should().Contain(l => l.StartsWith("Short / over", StringComparison.Ordinal) && l.EndsWith("-35.00", StringComparison.Ordinal));
        text.Should().Contain(l => l.Trim() == "POS by Quintara");
        text.Should().NotContain(l => l.Contains("PREVIEW") || l.Contains("REPRINT"));
    }

    [Fact]
    public void BuildZReading_PreviewAndReprint_AreMarked()
    {
        Layout.BuildZReading(Phase3Data.ZReading(preview: true), PaperWidth.Mm58).ToPlainText()[0].Trim().Should().Be("*** PREVIEW · NOT SAVED ***");
        Layout.BuildZReading(Phase3Data.ZReading(reprints: 2), PaperWidth.Mm58).ToPlainText()[0].Trim().Should().Be("*** REPRINT ***");
    }

    [Fact]
    public void BuildXReading_ShowsRefundsAndPaidOuts()
    {
        var x = new XReadingDto(TestData.Shift, 2000m, 14_226.50m, 120m, 250m, 15_856.50m, [], 204, 18_960.50m, 1_284.25m, 6, 214.30m, 3, 168m,
            15_972.32m, 1_916.68m, 1_071.50m, "00000301", "00000504", RefundCount: 2, RefundTotal: 171m, NonCashRefunds: 51m);

        var text = Layout.BuildXReading(x, null, null, null, PaperWidth.Mm58).ToPlainText();

        text.Should().Contain("Cash refunds             -120.00");
        text.Should().Contain("Paid out                 -250.00");
        text.Should().Contain("Refunds (2)               171.00");
        text.Should().Contain("Non-cash refunds           51.00");
    }

    [Fact]
    public void BuildReceipt_ScPwdWithIdType_PrintsIt()
    {
        var receipt = TestData.DesignReceipt() with { DiscountKind = DiscountKind.ScPwd, DiscountIdNumber = "PWD-77", DiscountIdName = "Jose R.", DiscountIdType = ScPwdType.Pwd };

        var text = Layout.BuildReceipt(receipt, PaperWidth.Mm58, reprint: false).ToPlainText();

        text.Should().Contain("ID type: PWD");
    }

    [Fact]
    public void DocumentLayout_ReceiptPage_EncodesTextAndHasNoScript()
    {
        var documents = new DocumentLayout(L);
        var refund = Phase3Data.Refund() with { CashierName = "<b>Ana</b>" };

        var html = documents.BuildReceiptPage(Layout.BuildRefundSlip(refund, PaperWidth.Mm80, reprint: false), "Refund");

        html.Should().Contain("&lt;b&gt;Ana&lt;/b&gt;").And.NotContain("<b>Ana").And.NotContain("<script");
    }
}
