using Contracts.Common;
using Contracts.Reports;
using Contracts.Sales;
using Contracts.Shifts;

namespace UI.Tests.Support;

/// <summary>Sales history, refund, Z-reading and report samples from the phase 3 designs.</summary>
public static class Phase3Data
{
    public static readonly Guid SaleId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    public static readonly Guid SardinesLine = Guid.Parse("44444444-4444-4444-4444-444444444441");
    public static readonly Guid PancitLine = Guid.Parse("44444444-4444-4444-4444-444444444442");
    public static readonly Guid RiceLine = Guid.Parse("44444444-4444-4444-4444-444444444443");

    public static readonly ReceiptHeaderDto Header = new("MINI GROCERY", "Juan Dela Cruz", "Session Rd, Baguio City", "000-000-000-00000",
        "MIN123", "SN456", "PTU789", "Quintara", "ACC-001", "Thank you, come again!");

    /// <summary>SI 00000402 from the refund design: 24 sardines and 12 pancit at Wholesale 1, 10 kg rice at retail, paid cash.</summary>
    public static SaleDetailDto DesignSale(IReadOnlyList<MethodBalanceDto>? methods = null, decimal sardinesRefunded = 0)
    {
        var lines = new List<RefundableLineDto>
        {
            new(SardinesLine, Guid.NewGuid(), "Sardines in Tomato Sauce 155g", "can", 24, sardinesRefunded, 27m, 25.5m, "Wholesale 1", 612m, true, false, false),
            new(PancitLine, Guid.NewGuid(), "Pancit Canton Original 60g", "pc", 12, 0, 16m, 15m, "Wholesale 1", 180m, true, false, false),
            new(RiceLine, Guid.NewGuid(), "Rice, Well-milled", "kg", 10, 0, 52m, 52m, null, 520m, true, true, false),
        };
        var totals = new CartTotalsDto(46, 3, 1360, 48, 0, 0, 1171.43m, 140.57m, 0, 0, 1312, 48);
        var receipt = new ReceiptDto(SaleId, "00000402", "T-01", "Ana R.", DateTime.UtcNow.AddHours(-2), CustomerType.Retail, null,
            [
                new ReceiptLineDto("Sardines in Tomato Sauce 155g", 24, "can", 27, 25.5m, 612, "Wholesale 1", 36),
                new ReceiptLineDto("Pancit Canton Original 60g", 12, "pc", 16, 15, 180, "Wholesale 1", 12),
                new ReceiptLineDto("Rice, Well-milled", 10, "kg", 52, 52, 520, null, 0),
            ],
            totals, [new PaymentDto(PaymentMethod.Cash, 1312, 1500, 188, null, null, null)], 188, DiscountKind.None, null, null, 0, Header);
        var saleTotals = new RefundTotalsDto(1312m, 1171.43m, 140.57m, 0, 0, 0, 0);
        var refunded = sardinesRefunded == 0 ? RefundTotalsDto.Zero : new RefundTotalsDto(sardinesRefunded * 25.5m, 0, 0, 0, 0, 0, 0);
        return new SaleDetailDto(receipt, TestData.TerminalId, DiscountKind.None, 0m, 0.12m, saleTotals, refunded, lines,
            methods ?? [new MethodBalanceDto(PaymentMethod.Cash, 1312m, 0m)], []);
    }

    public static RefundDto Refund(decimal total = 51m, PaymentMethod method = PaymentMethod.Cash) => new(
        Guid.NewGuid(), "00000021", SaleId, "00000402", DateTime.UtcNow.AddHours(-2), DateTime.UtcNow, "T-01", "Ana R.", "Liza M.",
        RefundReason.DamagedSpoiled, false, method, method == PaymentMethod.Cash ? null : "1234567890123",
        [new RefundLineDto(SardinesLine, "Sardines in Tomato Sauce 155g", "can", 2, 25.5m, "Wholesale 1", 51m)],
        new RefundTotalsDto(total, 45.54m, 5.46m, 0, 0, 0, 0), Header);

    public static ZReadingDto ZReading(bool preview = false, int reprints = 0) => new(
        Guid.NewGuid(), preview, TestData.TerminalId, "T-01", 12, 0, new DateOnly(2026, 10, 15),
        new DateTime(2026, 10, 15, 13, 5, 0, DateTimeKind.Utc), new DateTime(2026, 10, 14, 23, 3, 0, DateTimeKind.Utc), new DateTime(2026, 10, 15, 13, 5, 0, DateTimeKind.Utc),
        "00000301", "00000504", "00000020", "00000021", 204, 2, 2,
        1_250_000m, 18_789.50m, 1_268_789.50m,
        15_972.32m, 1_916.68m, 900.50m, 0m,
        19_384.80m, 214.30m, 171m, 210m, 18_789.50m,
        150.30m, 64m, 0m, 0m, 4, 2,
        120m, 90m, 0m, 18.32m,
        3, 168m,
        [new PaymentSummaryDto(PaymentMethod.Cash, 162, 14_226.50m), new PaymentSummaryDto(PaymentMethod.GCash, 31, 2_914m),
         new PaymentSummaryDto(PaymentMethod.Maya, 7, 640m), new PaymentSummaryDto(PaymentMethod.Card, 4, 1_180m)],
        [new PaymentSummaryDto(PaymentMethod.Cash, 2, 171m), new PaymentSummaryDto(PaymentMethod.GCash, 0, 0m),
         new PaymentSummaryDto(PaymentMethod.Maya, 0, 0m), new PaymentSummaryDto(PaymentMethod.Card, 0, 0m)],
        4000m, 250m, 32_871.50m, -35m,
        "Ana R.", "Liza M.", reprints, Header);

    /// <summary>The Reports design: today (a Thursday) against last Thursday, 14 days of sales ending today.</summary>
    public static SalesReportDto Report(DateOnly today, bool empty = false)
    {
        decimal[] values = [15.2m, 16.8m, 14.1m, 17.9m, 22.4m, 24.8m, 18.3m, 15.9m, 16.2m, 15.4m, 18.6m, 23.1m, 25.6m, 24.812m];
        var daily = values.Select((v, i) => new DailySalesDto(today.AddDays(i - 13), empty ? 0 : v * 1000m, empty ? 0 : (int)(v * 10))).ToList();
        if (empty)
        {
            return new SalesReportDto(today, today, null, today.AddDays(-7), today.AddDays(-7),
                new KpiDto(0, 0, null), new KpiDto(0, 0, null), new KpiDto(0, 0, null), new KpiDto(0, 0, null), 0, null, 0,
                daily, [], [], [], DateTime.UtcNow);
        }

        return new SalesReportDto(today, today, null, today.AddDays(-7), today.AddDays(-7),
            new KpiDto(24_812m, 20_850m, 0.19m), new KpiDto(265, 239, 0.11m), new KpiDto(93.63m, 87.50m, 0.07m), new KpiDto(4_466.16m, 3_878m, 0.152m),
            0.18m, 0.186m, 120m, daily,
            [new TopSellerDto(Guid.NewGuid(), "Rice, Well-milled", "kg", 86, 4_472m), new TopSellerDto(Guid.NewGuid(), "Softdrink 1.5L", "bottle", 41, 2_950m)],
            [new CategoryMarginDto(Guid.NewGuid(), "Noodles", 5_000m, 4_010m, 0.198m), new CategoryMarginDto(Guid.NewGuid(), "Beverages", 4_000m, 3_636m, 0.091m)],
            [new CashierShiftDto(Guid.NewGuid(), 412, "T-01", "Ana R.", DateTime.UtcNow.AddHours(-9), DateTime.UtcNow.AddHours(-1), 204, 18_960.50m, -35m, false),
             new CashierShiftDto(Guid.NewGuid(), 413, "T-01", "Ben T.", DateTime.UtcNow.AddMinutes(-50), null, 61, 5_851.50m, null, true)],
            DateTime.UtcNow);
    }
}
