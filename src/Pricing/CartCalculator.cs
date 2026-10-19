using Contracts.Common;
using Contracts.Sales;

namespace Pricing;

/// <summary>One priced line. Prices are VAT-inclusive, per base unit.</summary>
public sealed record CartLineInput(
    decimal Qty,
    decimal RetailPrice,
    decimal UnitPrice,
    bool ScPwdEligible,
    bool BasicNecessity,
    bool VatExempt);

public sealed record DiscountInput(DiscountKind Kind, decimal ManualRate = 0m)
{
    public static readonly DiscountInput None = new(DiscountKind.None);
}

public sealed record PricingRates(decimal VatRate, decimal ScPwdRate, decimal BnpcRate)
{
    public static readonly PricingRates Default = new(0.12m, 0.20m, 0.05m);
}

public static class CartCalculator
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal LineTotal(decimal qty, decimal unitPrice) => Round(qty * unitPrice);

    /// <summary>
    /// Totals for a VAT-inclusive cart.
    /// SC/PWD: VAT is removed from eligible lines first, then the rate is taken off; those lines become VAT-exempt sales.
    /// BNPC: the rate is taken off basic-necessity lines; VAT is recomputed on what remains.
    /// Manual: the rate is taken off every line; VAT is recomputed on what remains.
    /// </summary>
    public static CartTotalsDto Calculate(IReadOnlyList<CartLineInput> lines, DiscountInput discount, PricingRates rates)
    {
        var divisor = 1 + rates.VatRate;
        decimal retailGross = 0, net = 0, units = 0;
        decimal taxableGross = 0, exemptGross = 0;
        decimal scTaxableGross = 0, scExemptGross = 0;
        decimal discountAmount = 0;

        foreach (var line in lines)
        {
            var lineTotal = LineTotal(line.Qty, line.UnitPrice);
            units += line.Qty;
            retailGross += LineTotal(line.Qty, line.RetailPrice);
            net += lineTotal;

            var lineDiscount = discount.Kind switch
            {
                DiscountKind.Bnpc when line.BasicNecessity => Round(lineTotal * rates.BnpcRate),
                DiscountKind.Manual => Round(lineTotal * discount.ManualRate),
                _ => 0m,
            };
            discountAmount += lineDiscount;

            if (discount.Kind == DiscountKind.ScPwd && line.ScPwdEligible)
            {
                if (line.VatExempt)
                {
                    scExemptGross += lineTotal;
                }
                else
                {
                    scTaxableGross += lineTotal;
                }
            }
            else if (line.VatExempt)
            {
                exemptGross += lineTotal - lineDiscount;
            }
            else
            {
                taxableGross += lineTotal - lineDiscount;
            }
        }

        decimal lessVat = 0;
        decimal vatExemptSales = exemptGross;

        if (discount.Kind == DiscountKind.ScPwd)
        {
            var scExVat = Round(scTaxableGross / divisor);
            lessVat = scTaxableGross - scExVat;
            var scBase = scExVat + scExemptGross;
            discountAmount = Round(scBase * rates.ScPwdRate);
            vatExemptSales += scBase;
        }

        var vatableSales = Round(taxableGross / divisor);
        var vatAmount = taxableGross - vatableSales;
        var total = net - lessVat - discountAmount;
        var tierSavings = retailGross - net;

        return new CartTotalsDto(
            UnitCount: units,
            LineCount: lines.Count,
            RetailGross: retailGross,
            TierSavings: tierSavings,
            LessVat: lessVat,
            DiscountAmount: discountAmount,
            VatableSales: vatableSales,
            VatAmount: vatAmount,
            VatExemptSales: vatExemptSales,
            ZeroRatedSales: 0m,
            Total: total,
            CustomerSavings: tierSavings + lessVat + discountAmount);
    }
}
