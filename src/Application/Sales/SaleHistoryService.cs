using Application.Common;
using Contracts.Common;
using Contracts.Sales;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Sales;

public interface ISaleHistoryService
{
    Task<PagedResult<SaleListItemDto>> ListAsync(SaleQuery query, CancellationToken ct);
    Task<SaleDetailDto> GetAsync(Guid id, CancellationToken ct);
}

/// <summary>
/// Sales history. At a counter: the Sell permission and only that counter's sales. In the back office: ViewReports,
/// any counter.
/// </summary>
public sealed class SaleHistoryService(
    IAppDbContext db,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IReceiptBuilder receipts,
    IRefundService refunds) : ISaleHistoryService
{
    public const int MaxPageSize = 200;

    public async Task<PagedResult<SaleListItemDto>> ListAsync(SaleQuery q, CancellationToken ct)
    {
        var scope = await permissions.CounterOrReportsAsync(currentUser, PermissionKey.Sell, ct);
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, MaxPageSize);

        var query = db.Sales.AsNoTracking();
        if (scope is { } counter)
        {
            query = query.Where(s => s.TerminalId == counter);
        }
        else if (q.TerminalId is { } terminalId)
        {
            query = query.Where(s => s.TerminalId == terminalId);
        }

        if (q.From is { } from)
        {
            var start = StoreTime.StartOfDayUtc(from);
            query = query.Where(s => s.CreatedAt >= start);
        }

        if (q.To is { } to)
        {
            var end = StoreTime.StartOfDayUtc(to.AddDays(1));
            query = query.Where(s => s.CreatedAt < end);
        }

        if (!string.IsNullOrWhiteSpace(q.SiNo))
        {
            var number = AccessScope.ParseDocumentNumber(q.SiNo)
                ?? throw new BadRequestException("siNo", "Enter the SI number, e.g. 418 or SI 00000418.");
            query = query.Where(s => s.SiNumber == number);
        }

        if (q.CashierId is { } cashierId)
        {
            query = query.Where(s => s.CashierId == cashierId);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.SiNumber)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(s => new
            {
                s.Id,
                s.SiNumber,
                s.CreatedAt,
                s.TerminalId,
                TerminalCode = s.Terminal!.Code,
                CashierName = s.Cashier!.DisplayName,
                s.CustomerType,
                CustomerName = s.Customer != null ? s.Customer.Name : null,
                s.DiscountKind,
                s.LineCount,
                s.Total,
                Refunded = db.Refunds.Where(r => r.SaleId == s.Id).Sum(r => (decimal?)r.Total) ?? 0m,
            })
            .ToListAsync(ct);

        var ids = rows.Select(r => r.Id).ToList();
        var methods = (await db.Payments.AsNoTracking()
                .Where(p => ids.Contains(p.SaleId))
                .Select(p => new { p.SaleId, p.Method })
                .Distinct()
                .ToListAsync(ct))
            .GroupBy(p => p.SaleId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PaymentMethod>)g.Select(p => p.Method).Order().ToList());

        var items = rows.Select(r => new SaleListItemDto(
            r.Id, CashMath.FormatSiNo(r.SiNumber), r.CreatedAt, r.TerminalId, r.TerminalCode, r.CashierName,
            r.CustomerType, r.CustomerName, r.DiscountKind, r.LineCount, r.Total, r.Refunded,
            methods.GetValueOrDefault(r.Id, []))).ToList();
        return new PagedResult<SaleListItemDto>(items, total, page, pageSize);
    }

    public async Task<SaleDetailDto> GetAsync(Guid id, CancellationToken ct)
    {
        var scope = await permissions.CounterOrReportsAsync(currentUser, PermissionKey.Sell, ct);
        var sale = await db.Sales.AsNoTracking().Include(s => s.Lines).Include(s => s.Payments).AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new NotFoundException("Sale not found.");
        if (scope is { } counter && sale.TerminalId != counter)
        {
            throw new ForbiddenException("This sale was made at another counter.");
        }

        var receipt = await receipts.BuildAsync(id, ct);
        var saleRefunds = await refunds.ForSaleAsync(id, ct);
        var refundLines = await db.RefundLines.AsNoTracking()
            .Where(l => db.Refunds.Any(r => r.Id == l.RefundId && r.SaleId == id))
            .GroupBy(l => l.SaleLineId)
            .Select(g => new { SaleLineId = g.Key, Qty = g.Sum(l => l.Qty) })
            .ToDictionaryAsync(x => x.SaleLineId, x => x.Qty, ct);

        var lines = sale.Lines.OrderBy(l => l.LineNo).Select(l => new RefundableLineDto(
            l.Id, l.ProductId, l.NameSnapshot, l.Unit, l.Qty, refundLines.GetValueOrDefault(l.Id),
            l.RetailPrice, l.UnitPrice, l.TierName, l.LineTotal, l.ScPwdEligible, l.BasicNecessity, l.VatExempt)).ToList();

        var methods = sale.Payments.Select(p => p.Method).Distinct().Order()
            .Select(m => new MethodBalanceDto(
                m,
                sale.Payments.Where(p => p.Method == m).Sum(p => p.Amount),
                saleRefunds.Where(r => r.Method == m).Sum(r => r.Totals.Total)))
            .ToList();

        return new SaleDetailDto(
            receipt,
            sale.TerminalId,
            sale.DiscountKind,
            sale.DiscountRate,
            sale.VatRate,
            new RefundTotalsDto(sale.Total, sale.VatableSales, sale.VatAmount, sale.VatExemptSales, sale.ZeroRatedSales,
                sale.DiscountAmount, sale.LessVat),
            RefundCalculator.Sum(saleRefunds.Select(r => r.Totals)),
            lines,
            methods,
            saleRefunds);
    }
}
