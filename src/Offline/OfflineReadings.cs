using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using Pricing;

namespace Offline;

/// <summary>
/// Builds a provisional X-reading for a shift from the terminal's own stored receipts, using <see cref="CashMath"/>
/// for the drawer maths. It covers only what the counter knows offline: sales, their payments and the SI range.
/// Refunds, paid-outs and e-services are server-only and stay zero; the UI labels the reading provisional until sync.
/// </summary>
public static class OfflineReadings
{
    public static XReadingDto Build(ShiftDto shift, IReadOnlyList<ReceiptDto> receipts)
    {
        var payments = receipts.SelectMany(r => r.Payments).ToList();

        // Cash sales = cash allocated to sales (PaymentDto.Amount is already net of change).
        var cashSales = payments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount);

        var paymentSummary = Enum.GetValues<PaymentMethod>()
            .Select(method =>
            {
                var forMethod = payments.Where(p => p.Method == method).ToList();
                return new PaymentSummaryDto(method, forMethod.Count, forMethod.Sum(p => p.Amount));
            })
            .ToList();

        var expectedCash = CashMath.ExpectedCash(shift.OpeningFloat, cashSales, cashRefunds: 0m, paidOuts: 0m);

        var grossSales = receipts.Sum(r => r.Totals.Total);
        var tierSavings = receipts.Sum(r => r.Totals.TierSavings);
        var vatableSales = receipts.Sum(r => r.Totals.VatableSales);
        var vatAmount = receipts.Sum(r => r.Totals.VatAmount);
        var vatExemptSales = receipts.Sum(r => r.Totals.VatExemptSales);

        var scPwd = receipts.Where(r => r.DiscountKind is DiscountKind.ScPwd).ToList();
        var scPwdDiscounts = scPwd.Sum(r => r.Totals.DiscountAmount);

        var siNos = receipts.Select(r => r.SiNo).ToList();

        return new XReadingDto(
            shift,
            shift.OpeningFloat,
            cashSales,
            CashRefunds: 0m,
            PaidOuts: 0m,
            expectedCash,
            paymentSummary,
            receipts.Count,
            grossSales,
            tierSavings,
            scPwd.Count,
            scPwdDiscounts,
            VoidedLineCount: 0,
            VoidedLineTotal: 0m,
            vatableSales,
            vatAmount,
            vatExemptSales,
            siNos.FirstOrDefault(),
            siNos.LastOrDefault());
    }
}
