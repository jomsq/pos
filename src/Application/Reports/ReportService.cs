using System.Globalization;
using Application.Common;
using Contracts.Common;
using Contracts.Reports;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Reports;

public interface IReportService
{
    Task<SalesReportDto> SalesAsync(ReportQuery query, CancellationToken ct);

    /// <summary>One row per sale line in the range.</summary>
    Task<CsvFile> SalesLinesCsvAsync(ReportQuery query, CancellationToken ct);

    /// <summary>One row per store day in the range, every day listed.</summary>
    Task<CsvFile> DailyCsvAsync(ReportQuery query, CancellationToken ct);
}

/// <summary>Sales reports. Amounts are VAT-inclusive, the same basis as the product margin. Needs ViewReports.</summary>
public sealed class ReportService(IAppDbContext db, IPermissionService permissions, TimeProvider clock) : IReportService
{
    public const int MaxRangeDays = 366;
    public const int DailyDays = 14;
    public const int TopSellerCount = 10;
    public const string Uncategorised = "Uncategorised";

    public static readonly string[] SalesLinesColumns =
    [
        "si_no", "date", "time", "terminal", "cashier", "customer_type", "customer", "product", "sku", "qty", "unit",
        "retail_price", "unit_price", "tier", "line_total", "discount_kind", "sale_total", "payment_methods",
    ];

    public static readonly string[] DailyColumns =
    [
        "date", "transactions", "gross", "discounts", "less_vat", "refunds", "net_sales", "vatable_sales", "vat",
        "vat_exempt", "zero_rated", "cash", "gcash", "maya", "card",
    ];

    public async Task<SalesReportDto> SalesAsync(ReportQuery q, CancellationToken ct)
    {
        await CheckAsync(q, ct);
        var days = q.To.DayNumber - q.From.DayNumber + 1;
        var (comparedFrom, comparedTo) = q.From == q.To
            ? (q.From.AddDays(-7), q.From.AddDays(-7))
            : (q.From.AddDays(-days), q.From.AddDays(-1));

        var (start, end) = Range(q.From, q.To);
        var current = await FiguresAsync(start, end, q.TerminalId, ct);
        var (prevStart, prevEnd) = Range(comparedFrom, comparedTo);
        var previous = await FiguresAsync(prevStart, prevEnd, q.TerminalId, ct);

        var sales = SalesIn(start, end, q.TerminalId);
        var refunds = RefundsIn(start, end, q.TerminalId);
        var (topSellers, categories) = await ProductFiguresAsync(sales, refunds, ct);

        return new SalesReportDto(
            q.From,
            q.To,
            q.TerminalId,
            comparedFrom,
            comparedTo,
            Kpi(current.NetSales, previous.NetSales),
            Kpi(current.Transactions, previous.Transactions),
            Kpi(current.AverageBasket, previous.AverageBasket),
            Kpi(current.GrossProfit, previous.GrossProfit),
            current.Margin,
            previous.NetSales == 0 ? null : previous.Margin,
            current.RefundTotal,
            await DailyAsync(q.To, q.TerminalId, ct),
            topSellers,
            categories,
            await ShiftsAsync(start, end, q.TerminalId, ct),
            clock.GetUtcNow().UtcDateTime,
            await EServicesIncomeAsync(start, end, q.TerminalId, ct));
    }

    /// <summary>Fees plus load margin of the e-services in the range (not sales: not in net or profit).</summary>
    private async Task<decimal> EServicesIncomeAsync(DateTime start, DateTime end, Guid? terminalId, CancellationToken ct)
    {
        var query = db.EServiceTransactions.AsNoTracking().Where(e => e.CreatedAt >= start && e.CreatedAt < end);
        if (terminalId is { } id)
        {
            query = query.Where(e => e.TerminalId == id);
        }

        return await query.SumAsync(e => e.Fee + e.Margin, ct);
    }

    public async Task<CsvFile> SalesLinesCsvAsync(ReportQuery q, CancellationToken ct)
    {
        await CheckAsync(q, ct);
        var (start, end) = Range(q.From, q.To);
        var sales = SalesIn(start, end, q.TerminalId);

        var rows = await db.SaleLines.AsNoTracking()
            .Join(sales, l => l.SaleId, s => s.Id, (l, s) => new { Line = l, Sale = s })
            .OrderBy(x => x.Sale.CreatedAt).ThenBy(x => x.Sale.SiNumber).ThenBy(x => x.Line.LineNo)
            .Select(x => new
            {
                SaleId = x.Sale.Id,
                x.Sale.SiNumber,
                x.Sale.CreatedAt,
                Terminal = x.Sale.Terminal!.Code,
                Cashier = x.Sale.Cashier!.DisplayName,
                x.Sale.CustomerType,
                Customer = x.Sale.Customer != null ? x.Sale.Customer.Name : null,
                x.Line.NameSnapshot,
                Sku = db.Products.Where(p => p.Id == x.Line.ProductId).Select(p => p.Sku).FirstOrDefault(),
                x.Line.Qty,
                x.Line.Unit,
                x.Line.RetailPrice,
                x.Line.UnitPrice,
                x.Line.TierName,
                x.Line.LineTotal,
                x.Sale.DiscountKind,
                x.Sale.Total,
            })
            .ToListAsync(ct);

        var methods = await MethodsBySaleAsync(sales, ct);
        var csv = CsvFiles.Write(SalesLinesColumns, rows.Select(r =>
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(r.CreatedAt, DateTimeKind.Utc), StoreTime.Zone);
            return (IReadOnlyList<string?>)
            [
                CashMath.FormatSiNo(r.SiNumber),
                local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                local.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                CsvFiles.Text(r.Terminal),
                CsvFiles.Text(r.Cashier),
                r.CustomerType.ToString(),
                CsvFiles.Text(r.Customer),
                CsvFiles.Text(r.NameSnapshot),
                CsvFiles.Text(r.Sku),
                CsvFiles.Qty(r.Qty),
                CsvFiles.Text(r.Unit),
                CsvFiles.Money(r.RetailPrice),
                CsvFiles.Money(r.UnitPrice),
                CsvFiles.Text(r.TierName),
                CsvFiles.Money(r.LineTotal),
                r.DiscountKind.ToString(),
                CsvFiles.Money(r.Total),
                string.Join('+', methods.GetValueOrDefault(r.SaleId, [])),
            ];
        }));
        return new CsvFile(CsvFiles.RangeFileName("sales-lines", q.From, q.To), csv);
    }

    public async Task<CsvFile> DailyCsvAsync(ReportQuery q, CancellationToken ct)
    {
        await CheckAsync(q, ct);
        var (start, end) = Range(q.From, q.To);
        var sales = SalesIn(start, end, q.TerminalId);

        var saleRows = await sales
            .Select(s => new { s.CreatedAt, s.Total, s.DiscountAmount, s.LessVat, s.VatableSales, s.VatAmount, s.VatExemptSales, s.ZeroRatedSales })
            .ToListAsync(ct);
        var refundRows = await RefundsIn(start, end, q.TerminalId)
            .Select(r => new { r.CreatedAt, r.Total, r.VatableSales, r.VatAmount, r.VatExemptSales, r.ZeroRatedSales })
            .ToListAsync(ct);
        var paymentRows = await db.Payments.AsNoTracking()
            .Join(sales, p => p.SaleId, s => s.Id, (p, s) => new { s.CreatedAt, p.Method, p.Amount })
            .ToListAsync(ct);

        var salesByDay = saleRows.ToLookup(s => StoreTime.DateOf(s.CreatedAt));
        var refundsByDay = refundRows.ToLookup(r => StoreTime.DateOf(r.CreatedAt));
        var paymentsByDay = paymentRows.ToLookup(p => StoreTime.DateOf(p.CreatedAt));

        var rows = new List<IReadOnlyList<string?>>();
        for (var day = q.From; day <= q.To; day = day.AddDays(1))
        {
            var s = salesByDay[day].ToList();
            var r = refundsByDay[day].ToList();
            var p = paymentsByDay[day].ToList();
            decimal Paid(PaymentMethod m) => p.Where(x => x.Method == m).Sum(x => x.Amount);
            rows.Add(
            [
                CsvFiles.Date(day),
                s.Count.ToString(CultureInfo.InvariantCulture),
                CsvFiles.Money(s.Sum(x => x.Total + x.DiscountAmount + x.LessVat)),
                CsvFiles.Money(s.Sum(x => x.DiscountAmount)),
                CsvFiles.Money(s.Sum(x => x.LessVat)),
                CsvFiles.Money(r.Sum(x => x.Total)),
                CsvFiles.Money(s.Sum(x => x.Total) - r.Sum(x => x.Total)),
                CsvFiles.Money(s.Sum(x => x.VatableSales) - r.Sum(x => x.VatableSales)),
                CsvFiles.Money(s.Sum(x => x.VatAmount) - r.Sum(x => x.VatAmount)),
                CsvFiles.Money(s.Sum(x => x.VatExemptSales) - r.Sum(x => x.VatExemptSales)),
                CsvFiles.Money(s.Sum(x => x.ZeroRatedSales) - r.Sum(x => x.ZeroRatedSales)),
                CsvFiles.Money(Paid(PaymentMethod.Cash)),
                CsvFiles.Money(Paid(PaymentMethod.GCash)),
                CsvFiles.Money(Paid(PaymentMethod.Maya)),
                CsvFiles.Money(Paid(PaymentMethod.Card)),
            ]);
        }

        return new CsvFile(CsvFiles.RangeFileName("daily", q.From, q.To), CsvFiles.Write(DailyColumns, rows));
    }

    /// <summary>(value − previous) / previous as a fraction, or null when there's nothing to compare with.</summary>
    public static KpiDto Kpi(decimal value, decimal previous) =>
        new(value, previous, previous == 0 ? null : Math.Round((value - previous) / previous, 4, MidpointRounding.AwayFromZero));

    /// <summary>A store-date range [from, to] as [StartOfDayUtc(from), StartOfDayUtc(to + 1)).</summary>
    public static (DateTime Start, DateTime End) Range(DateOnly from, DateOnly to) =>
        (StoreTime.StartOfDayUtc(from), StoreTime.StartOfDayUtc(to.AddDays(1)));

    private sealed record Figures(decimal NetSales, int Transactions, decimal AverageBasket, decimal GrossProfit, decimal Margin, decimal RefundTotal);

    private async Task CheckAsync(ReportQuery q, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ViewReports], allowPin: true, ct);
        if (q.From > q.To)
        {
            throw new BadRequestException("from", "The start date must be on or before the end date.");
        }

        if (q.To.DayNumber - q.From.DayNumber + 1 > MaxRangeDays)
        {
            throw new BadRequestException("to", $"Pick at most {MaxRangeDays} days.");
        }
    }

    private IQueryable<Sale> SalesIn(DateTime start, DateTime end, Guid? terminalId)
    {
        var query = db.Sales.AsNoTracking().Where(s => s.CreatedAt >= start && s.CreatedAt < end);
        return terminalId is { } id ? query.Where(s => s.TerminalId == id) : query;
    }

    private IQueryable<Refund> RefundsIn(DateTime start, DateTime end, Guid? terminalId)
    {
        var query = db.Refunds.AsNoTracking().Where(r => r.CreatedAt >= start && r.CreatedAt < end);
        return terminalId is { } id ? query.Where(r => r.TerminalId == id) : query;
    }

    private async Task<Figures> FiguresAsync(DateTime start, DateTime end, Guid? terminalId, CancellationToken ct)
    {
        var sales = SalesIn(start, end, terminalId);
        var refunds = RefundsIn(start, end, terminalId);

        var salesTotal = await sales.SumAsync(s => s.Total, ct);
        var transactions = await sales.CountAsync(ct);
        var refundTotal = await refunds.SumAsync(r => r.Total, ct);
        var saleCost = await db.SaleLines.AsNoTracking()
            .Where(l => sales.Any(s => s.Id == l.SaleId))
            .SumAsync(l => l.Qty * l.UnitCost, ct);
        var returnedCost = await db.RefundLines.AsNoTracking()
            .Where(l => refunds.Any(r => r.Id == l.RefundId && r.ReturnToStock))
            .SumAsync(l => l.Qty * l.UnitCost, ct);

        var net = salesTotal - refundTotal;
        var cogs = CartCalculator.Round(saleCost - returnedCost);
        var profit = net - cogs;
        return new Figures(
            net,
            transactions,
            transactions == 0 ? 0m : CartCalculator.Round(salesTotal / transactions),
            profit,
            net == 0 ? 0m : Math.Round(profit / net, 4, MidpointRounding.AwayFromZero),
            refundTotal);
    }

    private async Task<List<DailySalesDto>> DailyAsync(DateOnly to, Guid? terminalId, CancellationToken ct)
    {
        var first = to.AddDays(-(DailyDays - 1));
        var (start, end) = Range(first, to);
        var sales = (await SalesIn(start, end, terminalId).Select(s => new { s.CreatedAt, s.Total }).ToListAsync(ct))
            .ToLookup(s => StoreTime.DateOf(s.CreatedAt));
        var refunds = (await RefundsIn(start, end, terminalId).Select(r => new { r.CreatedAt, r.Total }).ToListAsync(ct))
            .ToLookup(r => StoreTime.DateOf(r.CreatedAt));

        return Enumerable.Range(0, DailyDays)
            .Select(i => first.AddDays(i))
            .Select(d => new DailySalesDto(d, sales[d].Sum(s => s.Total) - refunds[d].Sum(r => r.Total), sales[d].Count()))
            .ToList();
    }

    private async Task<(List<TopSellerDto> TopSellers, List<CategoryMarginDto> Categories)> ProductFiguresAsync(
        IQueryable<Sale> sales, IQueryable<Refund> refunds, CancellationToken ct)
    {
        var sold = await db.SaleLines.AsNoTracking()
            .Where(l => sales.Any(s => s.Id == l.SaleId))
            .GroupBy(l => l.ProductId)
            .Select(g => new { ProductId = g.Key, Qty = g.Sum(l => l.Qty), Sales = g.Sum(l => l.LineTotal), Cost = g.Sum(l => l.Qty * l.UnitCost) })
            .ToListAsync(ct);
        var returned = await db.RefundLines.AsNoTracking()
            .Join(refunds, l => l.RefundId, r => r.Id, (l, r) => new { l.ProductId, l.Qty, l.Amount, l.UnitCost, r.ReturnToStock })
            .ToListAsync(ct);

        var ids = sold.Select(x => x.ProductId).Concat(returned.Select(x => x.ProductId)).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.BaseUnit, p.CategoryId })
            .ToDictionaryAsync(p => p.Id, ct);
        var categoryNames = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var perProduct = ids.Select(id =>
        {
            var s = sold.FirstOrDefault(x => x.ProductId == id);
            var r = returned.Where(x => x.ProductId == id).ToList();
            return new
            {
                ProductId = id,
                Qty = (s?.Qty ?? 0m) - r.Sum(x => x.Qty),
                Sales = (s?.Sales ?? 0m) - r.Sum(x => x.Amount),
                Cost = (s?.Cost ?? 0m) - r.Where(x => x.ReturnToStock).Sum(x => x.Qty * x.UnitCost),
                Product = products.GetValueOrDefault(id),
            };
        }).ToList();

        var top = perProduct
            .OrderByDescending(p => p.Sales).ThenBy(p => p.Product?.Name)
            .Take(TopSellerCount)
            .Select(p => new TopSellerDto(p.ProductId, p.Product?.Name ?? "", p.Product?.BaseUnit ?? "", p.Qty, p.Sales))
            .ToList();

        var categories = perProduct
            .GroupBy(p => p.Product?.CategoryId)
            .Select(g =>
            {
                var salesTotal = g.Sum(p => p.Sales);
                var cost = CartCalculator.Round(g.Sum(p => p.Cost));
                var name = g.Key is { } cid && categoryNames.TryGetValue(cid, out var n) ? n : Uncategorised;
                return new CategoryMarginDto(g.Key, name, salesTotal, cost,
                    salesTotal == 0 ? 0m : Math.Round((salesTotal - cost) / salesTotal, 4, MidpointRounding.AwayFromZero));
            })
            .OrderByDescending(c => c.Margin).ThenBy(c => c.Name)
            .ToList();

        return (top, categories);
    }

    private async Task<List<CashierShiftDto>> ShiftsAsync(DateTime start, DateTime end, Guid? terminalId, CancellationToken ct)
    {
        var query = db.Shifts.AsNoTracking().Where(s => s.OpenedAt >= start && s.OpenedAt < end);
        if (terminalId is { } id)
        {
            query = query.Where(s => s.TerminalId == id);
        }

        return await query
            .OrderByDescending(s => s.OpenedAt)
            .Select(s => new CashierShiftDto(
                s.Id,
                s.Number,
                s.Terminal!.Code,
                s.Cashier!.DisplayName,
                s.OpenedAt,
                s.ClosedAt,
                db.Sales.Count(x => x.ShiftId == s.Id),
                db.Sales.Where(x => x.ShiftId == s.Id).Sum(x => (decimal?)x.Total) ?? 0m,
                s.Variance,
                s.Status == ShiftStatus.Open))
            .ToListAsync(ct);
    }

    private async Task<Dictionary<Guid, List<PaymentMethod>>> MethodsBySaleAsync(IQueryable<Sale> sales, CancellationToken ct) =>
        (await db.Payments.AsNoTracking()
            .Where(p => sales.Any(s => s.Id == p.SaleId))
            .Select(p => new { p.SaleId, p.Method })
            .Distinct()
            .ToListAsync(ct))
        .GroupBy(p => p.SaleId)
        .ToDictionary(g => g.Key, g => g.Select(p => p.Method).Order().ToList());
}
