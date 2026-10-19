using Contracts.Common;
using FluentAssertions;
using Pricing;

namespace Application.Tests.Pricing;

public class CartCalculatorTests
{
    [Fact]
    public void Calculate_DesignCart_MatchesCheckoutTotals()
    {
        var totals = CartCalculator.Calculate(SampleCatalog.Lines(), DiscountInput.None, PricingRates.Default);

        totals.UnitCount.Should().Be(30);
        totals.LineCount.Should().Be(6);
        totals.RetailGross.Should().Be(857m);
        totals.TierSavings.Should().Be(21m);
        totals.Total.Should().Be(836m);
        totals.VatableSales.Should().Be(746.43m);
        totals.VatAmount.Should().Be(89.57m);
        totals.VatExemptSales.Should().Be(0m);
    }

    [Fact]
    public void Calculate_ScPwdAllEligible_RemovesVatThenTakes20Percent()
    {
        var lines = SampleCatalog.Lines(allScPwdEligible: true);

        var totals = CartCalculator.Calculate(lines, new DiscountInput(DiscountKind.ScPwd), PricingRates.Default);

        totals.LessVat.Should().Be(89.57m);
        totals.DiscountAmount.Should().Be(149.29m);
        totals.Total.Should().Be(597.14m);
        totals.VatExemptSales.Should().Be(746.43m);
        totals.VatableSales.Should().Be(0m);
        totals.VatAmount.Should().Be(0m);
    }

    [Fact]
    public void Calculate_ScPwd_DiscountsEligibleLinesOnly()
    {
        // Softdrink (₱75.00) is not eligible and keeps its VAT.
        var totals = CartCalculator.Calculate(SampleCatalog.Lines(), new DiscountInput(DiscountKind.ScPwd), PricingRates.Default);

        totals.VatableSales.Should().Be(66.96m);
        totals.VatAmount.Should().Be(8.04m);
        totals.VatExemptSales.Should().Be(679.46m); // 761 / 1.12
        totals.DiscountAmount.Should().Be(135.89m);
        totals.Total.Should().Be(75m + 679.46m - 135.89m);
    }

    [Fact]
    public void Calculate_Bnpc_Takes5PercentOffBasicNecessities()
    {
        var totals = CartCalculator.Calculate(SampleCatalog.Lines(), new DiscountInput(DiscountKind.Bnpc), PricingRates.Default);

        // 180×.05=9, 56×.05=2.80, 153×.05=7.65, 112×.05=5.60, 260×.05=13 → 38.05; softdrink excluded.
        totals.DiscountAmount.Should().Be(38.05m);
        totals.Total.Should().Be(797.95m);
        (totals.VatableSales + totals.VatAmount).Should().Be(797.95m);
    }

    [Fact]
    public void Calculate_Manual10Percent_AppliesToEveryLine()
    {
        var totals = CartCalculator.Calculate(SampleCatalog.Lines(), new DiscountInput(DiscountKind.Manual, 0.10m), PricingRates.Default);

        totals.DiscountAmount.Should().Be(83.60m);
        totals.Total.Should().Be(752.40m);
    }

    [Fact]
    public void Calculate_VatExemptItem_GoesToExemptSales()
    {
        var lines = new[] { new CartLineInput(2, 50m, 50m, false, false, VatExempt: true) };

        var totals = CartCalculator.Calculate(lines, DiscountInput.None, PricingRates.Default);

        totals.VatExemptSales.Should().Be(100m);
        totals.VatAmount.Should().Be(0m);
        totals.Total.Should().Be(100m);
    }

    [Fact]
    public void Calculate_FractionalKg_RoundsLineHalfAwayFromZero()
    {
        var lines = new[] { new CartLineInput(0.375m, 52m, 52m, true, true, false) };

        CartCalculator.Calculate(lines, DiscountInput.None, PricingRates.Default).Total.Should().Be(19.5m);
    }
}
