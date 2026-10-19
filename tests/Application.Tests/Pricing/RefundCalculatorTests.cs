using Contracts.Common;
using Contracts.Sales;
using FluentAssertions;
using Pricing;

namespace Application.Tests.Pricing;

public class RefundCalculatorTests
{
    private static RefundTotalsDto TotalsOf(IReadOnlyList<RefundLineInput> lines, DiscountKind kind, decimal rate, decimal vat = 0.12m)
    {
        var (discount, rates) = RefundCalculator.Terms(kind, rate, vat);
        var cart = CartCalculator.Calculate(
            lines.Select(l => new CartLineInput(l.QtySold, l.RetailPrice, l.UnitPrice, l.ScPwdEligible, l.BasicNecessity, l.VatExempt)).ToList(),
            discount, rates);
        return new RefundTotalsDto(cart.Total, cart.VatableSales, cart.VatAmount, cart.VatExemptSales, cart.ZeroRatedSales, cart.DiscountAmount, cart.LessVat);
    }

    private static List<RefundLineInput> DesignCart(bool allEligible = false) =>
        SampleCatalog.Lines(allScPwdEligible: allEligible)
            .Select(l => new RefundLineInput(l.Qty, 0m, 0m, l.RetailPrice, l.UnitPrice, l.ScPwdEligible, l.BasicNecessity, l.VatExempt))
            .ToList();

    [Fact]
    public void Calculate_DesignRefund_UsesTierPricePaid()
    {
        // From the refund design: 2 of 24 cans of sardines sold at Wholesale 1 (₱25.50, retail ₱27.00).
        var lines = new List<RefundLineInput> { new(24, 0, 2, 27m, 25.50m, true, true, false) };
        var sale = TotalsOf(lines, DiscountKind.None, 0m);

        var refund = RefundCalculator.Calculate(lines, DiscountKind.None, 0m, 0.12m, sale, RefundTotalsDto.Zero);

        refund.Total.Should().Be(51.00m);
        refund.VatableSales.Should().Be(45.54m);
        refund.VatAmount.Should().Be(5.46m);
    }

    [Fact]
    public void Calculate_ScPwdSale_RefundsVatExemptDiscountedAmount()
    {
        var lines = DesignCart(allEligible: true);
        var sale = TotalsOf(lines, DiscountKind.ScPwd, 0.20m);
        sale.Total.Should().Be(597.14m);

        // Refund the 12 pancit (₱180.00 line): VAT removed (160.71), then 20% off (32.14).
        lines[0] = lines[0] with { QtyNow = 12 };
        var first = RefundCalculator.Calculate(lines, DiscountKind.ScPwd, 0.20m, 0.12m, sale, RefundTotalsDto.Zero);

        first.Total.Should().Be(128.57m);
        first.VatExemptSales.Should().Be(160.71m);
        first.DiscountAmount.Should().Be(32.14m);
        first.LessVat.Should().Be(19.29m);
        first.VatAmount.Should().Be(0m);

        // Refund everything else: exactly what is left of the sale.
        var rest = lines.Select((l, i) => i == 0 ? l with { QtyRefundedBefore = 12, QtyNow = 0 } : l with { QtyNow = l.QtySold }).ToList();
        var second = RefundCalculator.Calculate(rest, DiscountKind.ScPwd, 0.20m, 0.12m, sale, first);

        second.Total.Should().Be(468.57m);
        (first.Total + second.Total).Should().Be(sale.Total);
        (first.VatExemptSales + second.VatExemptSales).Should().Be(sale.VatExemptSales);
        (first.DiscountAmount + second.DiscountAmount).Should().Be(sale.DiscountAmount);
    }

    [Fact]
    public void Calculate_ThreePartialRefunds_AddUpExactlyToTheSale()
    {
        // 3 × ₱10.01: each partial refund rounds VAT to 8.94 + 1.07, which would drift; the last one takes the remainder.
        var lines = new List<RefundLineInput> { new(3, 0, 1, 10.01m, 10.01m, true, true, false) };
        var sale = TotalsOf(lines, DiscountKind.None, 0m);

        var first = RefundCalculator.Calculate(lines, DiscountKind.None, 0m, 0.12m, sale, RefundTotalsDto.Zero);
        var second = RefundCalculator.Calculate([lines[0] with { QtyRefundedBefore = 1 }], DiscountKind.None, 0m, 0.12m, sale, first);
        var soFar = RefundCalculator.Sum([first, second]);
        var third = RefundCalculator.Calculate([lines[0] with { QtyRefundedBefore = 2 }], DiscountKind.None, 0m, 0.12m, sale, soFar);

        first.VatableSales.Should().Be(8.94m);
        third.VatableSales.Should().Be(8.93m);
        third.VatAmount.Should().Be(1.08m);
        var all = RefundCalculator.Sum([first, second, third]);
        all.Should().Be(sale);
    }

    [Fact]
    public void Calculate_ManualDiscountSale_KeepsTheSaleRate()
    {
        var lines = DesignCart();
        var sale = TotalsOf(lines, DiscountKind.Manual, 0.10m);
        lines[5] = lines[5] with { QtyNow = 1 }; // softdrink ₱75.00 − 10%

        var refund = RefundCalculator.Calculate(lines, DiscountKind.Manual, 0.10m, 0.12m, sale, RefundTotalsDto.Zero);

        refund.Total.Should().Be(67.50m);
        refund.DiscountAmount.Should().Be(7.50m);
    }

    [Fact]
    public void Calculate_MoreThanSoldAndNotYetRefunded_Throws()
    {
        var lines = new List<RefundLineInput> { new(5, 4, 2, 10m, 10m, true, true, false) };
        var sale = TotalsOf(lines, DiscountKind.None, 0m);

        var act = () => RefundCalculator.Calculate(lines, DiscountKind.None, 0m, 0.12m, sale, RefundTotalsDto.Zero);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Calculate_NothingToRefund_Throws()
    {
        var lines = new List<RefundLineInput> { new(5, 0, 0, 10m, 10m, true, true, false) };

        var act = () => RefundCalculator.Calculate(lines, DiscountKind.None, 0m, 0.12m, RefundTotalsDto.Zero, RefundTotalsDto.Zero);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Terms_EachDiscountKind_UsesTheSaleRateInTheRightPlace()
    {
        RefundCalculator.Terms(DiscountKind.ScPwd, 0.20m, 0.12m).Rates.ScPwdRate.Should().Be(0.20m);
        RefundCalculator.Terms(DiscountKind.Bnpc, 0.05m, 0.12m).Rates.BnpcRate.Should().Be(0.05m);
        RefundCalculator.Terms(DiscountKind.Manual, 0.15m, 0.12m).Discount.ManualRate.Should().Be(0.15m);
        RefundCalculator.Terms(DiscountKind.None, 0m, 0.10m).Rates.VatRate.Should().Be(0.10m);
    }
}
