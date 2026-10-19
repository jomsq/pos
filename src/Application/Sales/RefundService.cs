using System.Text.RegularExpressions;
using Application.Common;
using Application.Inventory;
using Application.Shifts;
using Contracts.Common;
using Contracts.Sales;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.Sales;

public interface IRefundService
{
    /// <summary>Creates the refund, or returns the existing one when the id was already used (Created = false).</summary>
    Task<(RefundDto Refund, bool Created)> CreateAsync(CreateRefundRequest request, CancellationToken ct);

    Task<RefundDto> GetAsync(Guid id, CancellationToken ct);

    /// <summary>Increments the refund's reprint count (logged) and returns the slip.</summary>
    Task<RefundDto> ReprintAsync(Guid id, CancellationToken ct);

    /// <summary>Every refund of a sale, oldest first. No access check: callers check access to the sale.</summary>
    Task<IReadOnlyList<RefundDto>> ForSaleAsync(Guid saleId, CancellationToken ct);
}

public sealed partial class RefundService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IReceiptBuilder receipts,
    IStockLedger ledger,
    TimeProvider clock,
    ILogger<RefundService> logger) : IRefundService
{
    /// <summary>Largest allowed difference between the counter's refund total and the server's.</summary>
    public const decimal TotalTolerance = 0.01m;

    [GeneratedRegex("^[0-9]{13}$")]
    private static partial Regex WalletReference();

    public async Task<(RefundDto Refund, bool Created)> CreateAsync(CreateRefundRequest request, CancellationToken ct)
    {
        if (await db.Refunds.AnyAsync(r => r.Id == request.Id, ct))
        {
            return (await LoadAsync(request.Id, ct), false);
        }

        if (currentUser.TokenTerminalId is null && string.IsNullOrWhiteSpace(currentUser.TerminalKey))
        {
            throw new BadRequestException("terminal", "Refunds are done at a counter.");
        }

        var terminal = await terminals.GetCurrentAsync(ct);
        var mode = await permissions.RequireNotDeniedAsync(PermissionKey.Refund, ct);
        var referenceNo = CheckReference(request.Method, request.ReferenceNo);
        if (request.Lines.Count == 0)
        {
            throw new BadRequestException("lines", "Pick at least one item to refund.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Two refunds of the same sale queue up here; a retry of this refund waits and then finds it.
        var sale = (await db.Sales.FromSql($"SELECT * FROM sales WHERE id = {request.SaleId} FOR UPDATE").AsNoTracking().ToListAsync(ct))
            .SingleOrDefault() ?? throw new NotFoundException("Sale not found.");
        if (await db.Refunds.AnyAsync(r => r.Id == request.Id, ct))
        {
            await tx.RollbackAsync(ct);
            return (await LoadAsync(request.Id, ct), false);
        }

        // Gap-free per-counter number; also locks the terminal row (same order as sales: terminal, then shift).
        var number = (await db.Database
            .SqlQuery<long>($"UPDATE terminals SET refund_counter = refund_counter + 1 WHERE id = {terminal.Id} RETURNING refund_counter AS \"Value\"")
            .ToListAsync(ct)).Single();

        var shift = await db.OpenShiftForShareAsync(terminal.Id, ct)
            ?? throw new ConflictException($"Open a shift on {terminal.Code} before giving a refund.");

        var saleLines = await db.SaleLines.AsNoTracking().Where(l => l.SaleId == sale.Id).OrderBy(l => l.LineNo).ToListAsync(ct);
        var earlier = await db.Refunds.AsNoTracking().Include(r => r.Lines).Where(r => r.SaleId == sale.Id).ToListAsync(ct);
        var refundedQty = earlier.SelectMany(r => r.Lines).GroupBy(l => l.SaleLineId).ToDictionary(g => g.Key, g => g.Sum(l => l.Qty));

        var qtyNow = new Dictionary<Guid, decimal>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            var saleLine = saleLines.FirstOrDefault(l => l.Id == line.SaleLineId)
                ?? throw new BadRequestException($"lines[{i}].saleLineId", "That item isn't on this sale.");
            if (qtyNow.ContainsKey(saleLine.Id))
            {
                throw new BadRequestException($"lines[{i}].saleLineId", $"{saleLine.NameSnapshot} is listed twice.");
            }

            var left = saleLine.Qty - refundedQty.GetValueOrDefault(saleLine.Id);
            if (line.Qty <= 0 || line.Qty > left)
            {
                throw new BadRequestException($"lines[{i}].qty",
                    $"Refund between 0 and {left:0.###} {saleLine.Unit} of {saleLine.NameSnapshot}.");
            }

            qtyNow[saleLine.Id] = line.Qty;
        }

        var saleTotals = new RefundTotalsDto(sale.Total, sale.VatableSales, sale.VatAmount, sale.VatExemptSales,
            sale.ZeroRatedSales, sale.DiscountAmount, sale.LessVat);
        var totals = RefundCalculator.Calculate(
            saleLines.Select(l => new RefundLineInput(l.Qty, refundedQty.GetValueOrDefault(l.Id), qtyNow.GetValueOrDefault(l.Id),
                l.RetailPrice, l.UnitPrice, l.ScPwdEligible, l.BasicNecessity, l.VatExempt)).ToList(),
            sale.DiscountKind, sale.DiscountRate, sale.VatRate, saleTotals, RefundCalculator.Sum(earlier.Select(Totals)));

        if (Math.Abs(totals.Total - request.ExpectedTotal) > TotalTolerance)
        {
            throw new ConflictException(
                $"The refund total changed: the server computed {totals.Total:0.00} but the counter showed {request.ExpectedTotal:0.00}.");
        }

        if (request.Method != PaymentMethod.Cash)
        {
            var paid = await db.Payments.Where(p => p.SaleId == sale.Id && p.Method == request.Method).SumAsync(p => (decimal?)p.Amount, ct);
            if (paid is null)
            {
                throw new BadRequestException("method", $"This sale wasn't paid by {request.Method}. Refund it in cash.");
            }

            var back = earlier.Where(r => r.Method == request.Method).Sum(r => r.Total);
            if (paid.Value - back < totals.Total)
            {
                throw new BadRequestException("method",
                    $"Only {paid.Value - back:0.00} of the {request.Method} payment is left to refund. Refund the rest in cash.");
            }
        }

        // Pin: the token must be for this sale and cover this amount.
        var approval = mode == PermissionMode.Allowed
            ? null
            : await permissions.AuthorizeAsync(PermissionKey.Refund, request.ApprovalToken, sale.Id.ToString(), totals.Total, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var refund = new Refund
        {
            Id = request.Id,
            Number = number,
            SaleId = sale.Id,
            ShiftId = shift.Id,
            TerminalId = terminal.Id,
            CashierId = currentUser.UserId,
            ApprovedById = approval?.ApproverId ?? currentUser.UserId,
            ApprovalEventId = approval?.Id,
            Reason = request.Reason,
            ReturnToStock = request.ReturnToStock,
            Method = request.Method,
            ReferenceNo = referenceNo,
            Total = totals.Total,
            VatableSales = totals.VatableSales,
            VatAmount = totals.VatAmount,
            VatExemptSales = totals.VatExemptSales,
            ZeroRatedSales = totals.ZeroRatedSales,
            DiscountAmount = totals.DiscountAmount,
            LessVat = totals.LessVat,
            CreatedAt = now,
            Lines = saleLines.Where(l => qtyNow.ContainsKey(l.Id)).Select((l, i) => new RefundLine
            {
                Id = Guid.CreateVersion7(),
                LineNo = i + 1,
                SaleLineId = l.Id,
                ProductId = l.ProductId,
                NameSnapshot = l.NameSnapshot,
                Unit = l.Unit,
                Qty = qtyNow[l.Id],
                UnitPrice = l.UnitPrice,
                TierName = l.TierName,
                Amount = CartCalculator.LineTotal(qtyNow[l.Id], l.UnitPrice),
                UnitCost = l.UnitCost,
            }).ToList(),
        };
        db.Refunds.Add(refund);

        if (request.ReturnToStock)
        {
            // Back on the shelf as untracked stock: sales don't record which lot they came from.
            var stockRef = new StockRef("refund", refund.Id, DocumentRefs.Refund(number), currentUser.UserId, now);
            foreach (var group in refund.Lines.GroupBy(l => l.ProductId).OrderBy(g => g.Key))
            {
                await ledger.ChangeAsync(group.Key, group.Sum(l => l.Qty), StockMovementType.Return, stockRef, ct);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Refund {RefundId} RF {Number} of sale {SaleId} on {TerminalCode}: {Total} by {Method}, approved by {ApproverId}",
            refund.Id, CashMath.FormatSiNo(number), sale.Id, terminal.Code, refund.Total, refund.Method, refund.ApprovedById);
        return (await LoadAsync(refund.Id, ct), true);
    }

    public async Task<RefundDto> GetAsync(Guid id, CancellationToken ct)
    {
        await EnsureCanReadAsync(id, ct);
        return await LoadAsync(id, ct);
    }

    public async Task<RefundDto> ReprintAsync(Guid id, CancellationToken ct)
    {
        await EnsureCanReadAsync(id, ct);
        await db.Refunds.Where(r => r.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ReprintCount, r => r.ReprintCount + 1), ct);
        logger.LogInformation("Refund slip reprint for refund {RefundId} by {UserId}", id, currentUser.UserId);
        return await LoadAsync(id, ct);
    }

    public async Task<IReadOnlyList<RefundDto>> ForSaleAsync(Guid saleId, CancellationToken ct)
    {
        var ids = await db.Refunds.AsNoTracking().Where(r => r.SaleId == saleId)
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Number).Select(r => r.Id).ToListAsync(ct);
        var result = new List<RefundDto>(ids.Count);
        foreach (var id in ids)
        {
            result.Add(await LoadAsync(id, ct));
        }

        return result;
    }

    public static RefundTotalsDto Totals(Refund r) =>
        new(r.Total, r.VatableSales, r.VatAmount, r.VatExemptSales, r.ZeroRatedSales, r.DiscountAmount, r.LessVat);

    /// <summary>Cash needs nothing; GCash and Maya need the 13-digit reference; card 4 to 40 characters.</summary>
    public static string? CheckReference(PaymentMethod method, string? referenceNo)
    {
        var reference = string.IsNullOrWhiteSpace(referenceNo) ? null : referenceNo.Trim();
        switch (method)
        {
            case PaymentMethod.Cash:
                return null;
            case PaymentMethod.GCash or PaymentMethod.Maya when reference is null || !WalletReference().IsMatch(reference):
                throw new BadRequestException("referenceNo", $"{method} refunds need the 13-digit reference number.");
            case PaymentMethod.Card when reference is null || reference.Length is < 4 or > 40:
                throw new BadRequestException("referenceNo", "Card refunds need the reference number (4 to 40 characters).");
            default:
                return reference;
        }
    }

    /// <summary>A counter reads refunds made there or of its own sales; the back office needs ViewReports.</summary>
    private async Task EnsureCanReadAsync(Guid id, CancellationToken ct)
    {
        var row = await db.Refunds.AsNoTracking().Where(r => r.Id == id)
            .Select(r => new { r.TerminalId, SaleTerminalId = r.Sale!.TerminalId })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Refund not found.");

        var scope = await permissions.CounterOrReportsAsync(currentUser, PermissionKey.Sell, ct);
        if (scope is { } terminalId && row.TerminalId != terminalId && row.SaleTerminalId != terminalId)
        {
            throw new ForbiddenException("This refund belongs to another counter.");
        }
    }

    private async Task<RefundDto> LoadAsync(Guid id, CancellationToken ct)
    {
        var refund = await db.Refunds.AsNoTracking()
            .Include(r => r.Lines)
            .Include(r => r.Sale)
            .Include(r => r.Terminal)
            .Include(r => r.Cashier)
            .Include(r => r.ApprovedBy)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NotFoundException("Refund not found.");

        var header = await receipts.HeaderAsync(refund.Terminal!, ct);
        return new RefundDto(
            refund.Id,
            CashMath.FormatSiNo(refund.Number),
            refund.SaleId,
            CashMath.FormatSiNo(refund.Sale!.SiNumber),
            refund.Sale.CreatedAt,
            refund.CreatedAt,
            refund.Terminal!.Code,
            refund.Cashier?.DisplayName ?? "",
            refund.ApprovedBy?.DisplayName,
            refund.Reason,
            refund.ReturnToStock,
            refund.Method,
            refund.ReferenceNo,
            refund.Lines.OrderBy(l => l.LineNo)
                .Select(l => new RefundLineDto(l.SaleLineId, l.NameSnapshot, l.Unit, l.Qty, l.UnitPrice, l.TierName, l.Amount))
                .ToList(),
            Totals(refund),
            header);
    }
}
