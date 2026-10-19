using Contracts.Common;
using Contracts.Sales;

namespace Pricing;

/// <summary>
/// One line of the original sale. Qty values are in the base unit; prices are what the customer paid per base unit.
/// QtyNow is what this refund returns (0 for lines not being refunded).
/// </summary>
public sealed record RefundLineInput(
    decimal QtySold,
    decimal QtyRefundedBefore,
    decimal QtyNow,
    decimal RetailPrice,
    decimal UnitPrice,
    bool ScPwdEligible,
    bool BasicNecessity,
    bool VatExempt);

public static class RefundCalculator
{
    /// <summary>
    /// What a refund gives back. The refunded lines are re-priced with <see cref="CartCalculator"/> using the
    /// sale's own prices, discount and VAT rate, so a refund uses the tier price paid, not today's price.
    /// When this refund returns everything still unrefunded, each amount is the sale's amount minus every earlier
    /// refund, so refunds always add up exactly to the sale.
    /// </summary>
    /// <param name="lines">Every line of the sale, including the ones not being refunded now.</param>
    /// <param name="discountKind">The sale's discount.</param>
    /// <param name="discountRate">The sale's stored discount rate (SC/PWD, BNPC or manual rate).</param>
    /// <param name="vatRate">The sale's VAT rate.</param>
    /// <param name="saleTotals">The sale's stored amounts.</param>
    /// <param name="refundedSoFar">The sum of every earlier refund of this sale.</param>
    public static RefundTotalsDto Calculate(
        IReadOnlyList<RefundLineInput> lines,
        DiscountKind discountKind,
        decimal discountRate,
        decimal vatRate,
        RefundTotalsDto saleTotals,
        RefundTotalsDto refundedSoFar)
    {
        Validate(lines);

        var remaining = Remaining(saleTotals, refundedSoFar);
        var refundsEverythingLeft = lines.All(l => l.QtyRefundedBefore + l.QtyNow == l.QtySold);
        if (refundsEverythingLeft)
        {
            return remaining;
        }

        var (discount, rates) = Terms(discountKind, discountRate, vatRate);
        var cart = CartCalculator.Calculate(
            lines.Where(l => l.QtyNow > 0)
                .Select(l => new CartLineInput(l.QtyNow, l.RetailPrice, l.UnitPrice, l.ScPwdEligible, l.BasicNecessity, l.VatExempt))
                .ToList(),
            discount,
            rates);

        var refund = new RefundTotalsDto(
            cart.Total, cart.VatableSales, cart.VatAmount, cart.VatExemptSales, cart.ZeroRatedSales, cart.DiscountAmount, cart.LessVat);

        // Rounding can never make a partial refund give back more than is left.
        return refund.Total > remaining.Total ? remaining : refund;
    }

    /// <summary>What is left to refund: the sale's amounts minus every earlier refund.</summary>
    public static RefundTotalsDto Remaining(RefundTotalsDto saleTotals, RefundTotalsDto refundedSoFar) => new(
        saleTotals.Total - refundedSoFar.Total,
        saleTotals.VatableSales - refundedSoFar.VatableSales,
        saleTotals.VatAmount - refundedSoFar.VatAmount,
        saleTotals.VatExemptSales - refundedSoFar.VatExemptSales,
        saleTotals.ZeroRatedSales - refundedSoFar.ZeroRatedSales,
        saleTotals.DiscountAmount - refundedSoFar.DiscountAmount,
        saleTotals.LessVat - refundedSoFar.LessVat);

    /// <summary>Adds refund amounts, e.g. to get the refunded-so-far figure from earlier refunds.</summary>
    public static RefundTotalsDto Sum(IEnumerable<RefundTotalsDto> refunds) =>
        refunds.Aggregate(RefundTotalsDto.Zero, (a, b) => new RefundTotalsDto(
            a.Total + b.Total,
            a.VatableSales + b.VatableSales,
            a.VatAmount + b.VatAmount,
            a.VatExemptSales + b.VatExemptSales,
            a.ZeroRatedSales + b.ZeroRatedSales,
            a.DiscountAmount + b.DiscountAmount,
            a.LessVat + b.LessVat));

    /// <summary>The discount and rates <see cref="CartCalculator"/> needs to reproduce a sale's prices.</summary>
    public static (DiscountInput Discount, PricingRates Rates) Terms(DiscountKind kind, decimal discountRate, decimal vatRate)
    {
        var defaults = PricingRates.Default;
        return kind switch
        {
            DiscountKind.ScPwd => (new DiscountInput(DiscountKind.ScPwd), new PricingRates(vatRate, discountRate, defaults.BnpcRate)),
            DiscountKind.Bnpc => (new DiscountInput(DiscountKind.Bnpc), new PricingRates(vatRate, defaults.ScPwdRate, discountRate)),
            DiscountKind.Manual => (new DiscountInput(DiscountKind.Manual, discountRate), defaults with { VatRate = vatRate }),
            _ => (DiscountInput.None, defaults with { VatRate = vatRate }),
        };
    }

    private static void Validate(IReadOnlyList<RefundLineInput> lines)
    {
        if (!lines.Any(l => l.QtyNow > 0))
        {
            throw new ArgumentException("A refund needs at least one line with a quantity.", nameof(lines));
        }

        foreach (var line in lines)
        {
            if (line.QtyNow < 0 || line.QtyRefundedBefore < 0 || line.QtyRefundedBefore + line.QtyNow > line.QtySold)
            {
                throw new ArgumentOutOfRangeException(nameof(lines), "A refund can't return more than was sold and not yet refunded.");
            }
        }
    }
}
