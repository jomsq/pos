using Application.Common;
using Contracts.Common;
using Domain.Entities;

namespace Application.Shifts;

public sealed record ZSaleRow(
    Guid Id,
    long SiNumber,
    DateTime CreatedAt,
    decimal Total,
    decimal DiscountAmount,
    decimal LessVat,
    decimal VatableSales,
    decimal VatAmount,
    decimal VatExemptSales,
    decimal ZeroRatedSales,
    DiscountKind DiscountKind,
    ScPwdType? DiscountIdType);

public sealed record ZRefundRow(
    long Number,
    DateTime CreatedAt,
    PaymentMethod Method,
    decimal Total,
    decimal VatableSales,
    decimal VatAmount,
    decimal VatExemptSales,
    decimal ZeroRatedSales);

public sealed record ZPaymentRow(Guid SaleId, PaymentMethod Method, decimal Amount);

public sealed record ZPaidOutRow(DateTime CreatedAt, decimal Amount);

public sealed record ZShiftRow(DateTime OpenedAt, decimal OpeningFloat, decimal? CountedCash, decimal? Variance);

/// <summary>Everything on a terminal since its previous Z-reading: sales S, refunds R, paid-outs P, closed shifts H.</summary>
public sealed record ZPeriod(
    IReadOnlyList<ZSaleRow> Sales,
    IReadOnlyList<ZRefundRow> Refunds,
    IReadOnlyList<ZPaymentRow> Payments,
    IReadOnlyList<decimal> VoidedLineAmounts,
    IReadOnlyList<ZPaidOutRow> PaidOuts,
    IReadOnlyList<ZShiftRow> Shifts)
{
    public bool IsEmpty => Sales.Count == 0 && Refunds.Count == 0 && PaidOuts.Count == 0 && Shifts.Count == 0;
}

/// <summary>The Z-reading formulas from docs/phase3-api.md. Pure: the caller loads the period and saves the result.</summary>
public static class ZReadingMath
{
    /// <summary>
    /// Fills a reading from the period. <paramref name="previousZCounter"/>, <paramref name="resetCounter"/> and
    /// <paramref name="previousAccumulatedSales"/> are the terminal's values before this reading.
    /// </summary>
    public static ZReading Compute(ZPeriod period, int previousZCounter, int resetCounter, decimal previousAccumulatedSales, DateTime now)
    {
        var s = period.Sales;
        var r = period.Refunds;
        var scPwd = s.Where(x => x.DiscountKind is DiscountKind.ScPwd or DiscountKind.Bnpc).ToList();
        var scPwdVat = s.Where(x => x.DiscountKind == DiscountKind.ScPwd).ToList();

        var gross = s.Sum(x => x.Total + x.DiscountAmount + x.LessVat);
        var lessDiscount = s.Sum(x => x.DiscountAmount);
        var lessVat = s.Sum(x => x.LessVat);
        var lessReturn = r.Sum(x => x.Total);
        var net = gross - lessDiscount - lessVat - lessReturn;

        var starts = s.Select(x => x.CreatedAt)
            .Concat(r.Select(x => x.CreatedAt))
            .Concat(period.PaidOuts.Select(x => x.CreatedAt))
            .Concat(period.Shifts.Select(x => x.OpenedAt))
            .ToList();

        var reading = new ZReading
        {
            ZCounter = previousZCounter + 1,
            ResetCounter = resetCounter,
            BusinessDate = StoreTime.DateOf(now),
            ReportAt = now,
            EndAt = now,
            StartAt = starts.Count == 0 ? null : starts.Min(),
            BeginSiNo = s.Count == 0 ? null : s.Min(x => x.SiNumber),
            EndSiNo = s.Count == 0 ? null : s.Max(x => x.SiNumber),
            BeginReturnNo = r.Count == 0 ? null : r.Min(x => x.Number),
            EndReturnNo = r.Count == 0 ? null : r.Max(x => x.Number),
            TransactionCount = s.Count,
            ReturnCount = r.Count,
            ShiftCount = period.Shifts.Count,

            GrossAmount = gross,
            LessDiscount = lessDiscount,
            LessVatAdjustment = lessVat,
            LessReturn = lessReturn,
            NetAmount = net,
            SalesForTheDay = net,
            PreviousAccumulatedSales = previousAccumulatedSales,
            PresentAccumulatedSales = previousAccumulatedSales + net,

            VatableSales = s.Sum(x => x.VatableSales) - r.Sum(x => x.VatableSales),
            VatAmount = s.Sum(x => x.VatAmount) - r.Sum(x => x.VatAmount),
            VatExemptSales = s.Sum(x => x.VatExemptSales) - r.Sum(x => x.VatExemptSales),
            ZeroRatedSales = s.Sum(x => x.ZeroRatedSales) - r.Sum(x => x.ZeroRatedSales),

            SeniorDiscount = scPwd.Where(x => x.DiscountIdType == ScPwdType.Senior).Sum(x => x.DiscountAmount),
            PwdDiscount = scPwd.Where(x => x.DiscountIdType == ScPwdType.Pwd).Sum(x => x.DiscountAmount),
            ScPwdUnspecifiedDiscount = scPwd.Where(x => x.DiscountIdType is null).Sum(x => x.DiscountAmount),
            OtherDiscount = s.Where(x => x.DiscountKind == DiscountKind.Manual).Sum(x => x.DiscountAmount),
            SeniorCount = scPwd.Count(x => x.DiscountIdType == ScPwdType.Senior),
            PwdCount = scPwd.Count(x => x.DiscountIdType == ScPwdType.Pwd),

            SeniorVatExemption = scPwdVat.Where(x => x.DiscountIdType == ScPwdType.Senior).Sum(x => x.LessVat),
            PwdVatExemption = scPwdVat.Where(x => x.DiscountIdType == ScPwdType.Pwd).Sum(x => x.LessVat),
            ScPwdUnspecifiedVatExemption = scPwdVat.Where(x => x.DiscountIdType is null).Sum(x => x.LessVat),
            VatOnReturns = r.Sum(x => x.VatAmount),

            VoidedLineCount = period.VoidedLineAmounts.Count,
            VoidedLineTotal = period.VoidedLineAmounts.Sum(),

            OpeningFund = period.Shifts.Sum(x => x.OpeningFloat),
            PaidOuts = period.PaidOuts.Sum(x => x.Amount),
            CashInDrawer = period.Shifts.Sum(x => x.CountedCash ?? 0m),
            ShortOver = period.Shifts.Sum(x => x.Variance ?? 0m),
        };

        foreach (var method in Enum.GetValues<PaymentMethod>())
        {
            var paid = period.Payments.Where(p => p.Method == method).ToList();
            reading.Methods.Add(new ZReadingMethod
            {
                Kind = ZMethodKind.Payment,
                Method = method,
                Count = paid.Select(p => p.SaleId).Distinct().Count(),
                Amount = paid.Sum(p => p.Amount),
            });

            var back = r.Where(x => x.Method == method).ToList();
            reading.Methods.Add(new ZReadingMethod
            {
                Kind = ZMethodKind.Refund,
                Method = method,
                Count = back.Count,
                Amount = back.Sum(x => x.Total),
            });
        }

        return reading;
    }
}
