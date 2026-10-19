using Application.Approvals;
using Application.Common;
using Contracts.Common;
using Contracts.Shifts;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Shifts;

public interface IShiftService
{
    Task<ShiftDto?> GetCurrentAsync(CancellationToken ct);
    Task<LastCloseDto?> GetLastCloseAsync(CancellationToken ct);
    Task<ShiftDto> OpenAsync(OpenShiftRequest request, CancellationToken ct);
    Task<XReadingDto> GetXReadingAsync(Guid id, CancellationToken ct);
    Task<CloseShiftResponse> CloseAsync(Guid id, CloseShiftRequest request, CancellationToken ct);

    /// <summary>Closes the terminal's currently open shift. Used by batch sync, where the close op carries no id.</summary>
    Task<CloseShiftResponse> CloseCurrentAsync(CloseShiftRequest request, CancellationToken ct);
}

public sealed class ShiftService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICurrentUser currentUser,
    IApprovalService approvals,
    IOfflineApprovals offlineApprovals,
    IPermissionService permissions,
    TimeProvider clock) : IShiftService
{
    public async Task<ShiftDto?> GetCurrentAsync(CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        var shift = await ShiftQuery().FirstOrDefaultAsync(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open, ct);
        return shift is null ? null : ToDto(shift);
    }

    public async Task<LastCloseDto?> GetLastCloseAsync(CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        return await db.Shifts.AsNoTracking()
            .Where(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Closed)
            .OrderByDescending(s => s.ClosedAt)
            .Select(s => new LastCloseDto(
                s.ClosedBy != null ? s.ClosedBy.DisplayName : s.Cashier!.DisplayName,
                s.ClosedAt!.Value,
                s.FloatLeft ?? 0m,
                s.Variance ?? 0m))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ShiftDto> OpenAsync(OpenShiftRequest request, CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Serializes with a Z-reading running on this terminal (it locks the same row).
        await db.Database.ExecuteSqlAsync($"SELECT id FROM terminals WHERE id = {terminal.Id} FOR UPDATE", ct);

        var owned = terminal.OwnsSequence && request.Number is not null;

        // Offline terminals assign their own shift number; a resent open for the same number returns the stored shift.
        if (owned && await db.Shifts.FirstOrDefaultAsync(s => s.TerminalId == terminal.Id && s.Number == request.Number, ct) is { } existing)
        {
            return ToDto(await ShiftQuery().FirstAsync(s => s.Id == existing.Id, ct));
        }

        if (await db.Shifts.AnyAsync(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open, ct))
        {
            throw new ConflictException($"A shift is already open on {terminal.Code}.");
        }

        var number = owned
            ? request.Number!.Value
            : (await db.Shifts.Where(s => s.TerminalId == terminal.Id).MaxAsync(s => (int?)s.Number, ct) ?? 0) + 1;
        var shift = new Shift
        {
            Id = Guid.CreateVersion7(),
            Number = number,
            TerminalId = terminal.Id,
            CashierId = currentUser.UserId,
            OpenedAt = owned && request.ClientOpenedAt is { } openedAt ? AsUtc(openedAt) : clock.GetUtcNow().UtcDateTime,
            OpeningFloat = CashMath.Total(request.Counts, request.LooseCoins),
            OpeningLooseCoins = request.LooseCoins,
            Status = ShiftStatus.Open,
            CashCounts = ToCounts(request.Counts, CashCountPhase.Open),
        };
        db.Shifts.Add(shift);

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException)
        {
            // The partial unique index on open shifts caught a concurrent open.
            throw new ConflictException($"A shift is already open on {terminal.Code}.");
        }

        return ToDto(await ShiftQuery().FirstAsync(s => s.Id == shift.Id, ct));
    }

    public async Task<XReadingDto> GetXReadingAsync(Guid id, CancellationToken ct)
    {
        var shift = await ShiftQuery().FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Shift not found.");
        await EnsureCanReadAsync(shift, ct);
        return await BuildReadingAsync(shift, ct);
    }

    /// <summary>
    /// A counter reads only its own shifts; the back office (no terminal in the token) needs ViewReports.
    /// </summary>
    private async Task EnsureCanReadAsync(Shift shift, CancellationToken ct)
    {
        if (currentUser.TokenTerminalId is { } terminalId)
        {
            if (terminalId != shift.TerminalId)
            {
                throw new ForbiddenException("This shift belongs to another counter.");
            }

            return;
        }

        await permissions.RequireAnyAsync([PermissionKey.ViewReports], allowPin: true, ct);
    }

    public async Task<CloseShiftResponse> CloseCurrentAsync(CloseShiftRequest request, CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        var id = await db.Shifts.AsNoTracking()
            .Where(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct) ?? throw new ConflictException($"No shift is open on {terminal.Code}.");
        return await CloseAsync(id, request, ct);
    }

    public async Task<CloseShiftResponse> CloseAsync(Guid id, CloseShiftRequest request, CancellationToken ct)
    {
        if (!await db.Shifts.AnyAsync(s => s.Id == id, ct))
        {
            throw new NotFoundException("Shift not found.");
        }

        var settings = await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).FirstAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // FOR UPDATE first: sales, holds, refunds and paid-outs in flight finish before the reading is taken,
        // and any that come later see the shift closed.
        var shift = await db.LockShiftAsync(id, ct) ?? throw new NotFoundException("Shift not found.");
        if (shift.Status != ShiftStatus.Open)
        {
            throw new ConflictException("This shift is already closed.");
        }

        if (currentUser.Role == UserRole.Cashier)
        {
            var terminal = await terminals.GetCurrentAsync(ct);
            if (terminal.Id != shift.TerminalId)
            {
                throw new ForbiddenException("This shift belongs to another counter.");
            }
        }

        var before = await BuildReadingAsync(await ShiftQuery().FirstAsync(s => s.Id == id, ct), ct);
        var counted = CashMath.Total(request.Counts, request.LooseCoins);
        var variance = CashMath.Variance(counted, before.ExpectedCash);

        var owned = shift.Terminal?.OwnsSequence
                    ?? await db.Terminals.AsNoTracking().Where(t => t.Id == shift.TerminalId).Select(t => t.OwnsSequence).FirstAsync(ct);

        if (CashMath.ShortageNeedsApproval(variance, settings.ShortageApprovalThreshold))
        {
            if (owned && request.OfflineApproverId is { } offlineApprover)
            {
                await offlineApprovals.RecordAsync(
                    offlineApprover, ApprovalAction.ShiftCloseShortage, PermissionKey.EndOfDay, -variance, shift.TerminalId, ct);
                shift.ApprovedById = offlineApprover;
            }
            else if (string.IsNullOrWhiteSpace(request.ApprovalToken))
            {
                throw new ForbiddenException(
                    $"The drawer is short by {-variance:0.00}, above the {settings.ShortageApprovalThreshold:0.00} limit. A manager PIN is needed to close.");
            }
            else
            {
                var approval = await approvals.ConsumeAsync(request.ApprovalToken, ApprovalAction.ShiftCloseShortage, ct);
                shift.ApprovedById = approval.ApproverId;
            }
        }

        shift.CountedCash = counted;
        shift.ClosingLooseCoins = request.LooseCoins;
        shift.ExpectedCash = before.ExpectedCash;
        shift.Variance = variance;
        shift.FloatLeft = request.FloatLeft;
        shift.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        shift.ClosedAt = owned && request.ClientClosedAt is { } closedAt ? AsUtc(closedAt) : clock.GetUtcNow().UtcDateTime;
        shift.ClosedById = currentUser.UserId;
        shift.Status = ShiftStatus.Closed;
        db.ShiftCashCounts.AddRange(ToCounts(request.Counts, CashCountPhase.Close).Select(c =>
        {
            c.ShiftId = shift.Id;
            return c;
        }));

        await db.SaveChangesAsync(ct);
        await db.HeldSales.Where(h => h.ShiftId == shift.Id).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);

        var reading = await BuildReadingAsync(await ShiftQuery().FirstAsync(s => s.Id == id, ct), ct);
        return new CloseShiftResponse(reading, counted, variance);
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        _ => value.ToUniversalTime(),
    };

    public static ShiftDto ToDto(Shift s) => new(
        s.Id, s.Number, s.TerminalId, s.Terminal?.Code ?? "", s.CashierId, s.Cashier?.DisplayName ?? "",
        s.OpenedAt, s.ClosedAt, s.OpeningFloat, s.Status);

    private IQueryable<Shift> ShiftQuery() =>
        db.Shifts.AsNoTracking().Include(s => s.Terminal).Include(s => s.Cashier);

    private static List<ShiftCashCount> ToCounts(IEnumerable<DenominationCountDto> counts, CashCountPhase phase) =>
        counts.Where(c => c.Count > 0).Select(c => new ShiftCashCount
        {
            Id = Guid.CreateVersion7(),
            Phase = phase,
            Denomination = c.Denomination,
            IsCoin = c.IsCoin,
            Count = c.Count,
        }).ToList();

    private async Task<XReadingDto> BuildReadingAsync(Shift shift, CancellationToken ct)
    {
        var sales = await db.Sales.AsNoTracking()
            .Where(s => s.ShiftId == shift.Id)
            .Select(s => new
            {
                s.SiNumber,
                s.RetailGross,
                s.TierSavings,
                s.DiscountKind,
                s.DiscountAmount,
                s.LessVat,
                s.VatableSales,
                s.VatAmount,
                s.VatExemptSales,
            })
            .ToListAsync(ct);

        var payments = await db.Payments.AsNoTracking()
            .Where(p => db.Sales.Any(s => s.Id == p.SaleId && s.ShiftId == shift.Id))
            .Select(p => new { p.Method, p.Amount })
            .ToListAsync(ct);

        var voided = await db.VoidedLines.AsNoTracking()
            .Where(v => db.Sales.Any(s => s.Id == v.SaleId && s.ShiftId == shift.Id))
            .Select(v => v.Amount)
            .ToListAsync(ct);

        var summaries = Enum.GetValues<PaymentMethod>()
            .Select(m => new PaymentSummaryDto(m, payments.Count(p => p.Method == m), payments.Where(p => p.Method == m).Sum(p => p.Amount)))
            .ToList();

        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.ShiftId == shift.Id)
            .Select(r => new { r.Method, r.Total })
            .ToListAsync(ct);
        var paidOuts = await db.PaidOuts.AsNoTracking().Where(p => p.ShiftId == shift.Id).SumAsync(p => p.Amount, ct);
        var eServices = await db.EServiceTransactions.AsNoTracking()
            .Where(e => e.ShiftId == shift.Id)
            .Select(e => new { e.DrawerDelta, e.Fee, e.Margin })
            .ToListAsync(ct);
        var eServicesNet = eServices.Sum(e => e.DrawerDelta);

        // Cash payments are stored net of change, so their sum is the cash kept from sales.
        var cashSales = payments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.Amount);
        var cashRefunds = refunds.Where(r => r.Method == PaymentMethod.Cash).Sum(r => r.Total);
        var refundTotal = refunds.Sum(r => r.Total);
        var scPwd = sales.Where(s => s.DiscountKind is DiscountKind.ScPwd or DiscountKind.Bnpc).ToList();

        return new XReadingDto(
            Shift: ToDto(shift),
            OpeningFloat: shift.OpeningFloat,
            CashSales: cashSales,
            CashRefunds: cashRefunds,
            PaidOuts: paidOuts,
            ExpectedCash: CashMath.ExpectedCash(shift.OpeningFloat, cashSales, cashRefunds, paidOuts, eServicesNet),
            Payments: summaries,
            TransactionCount: sales.Count,
            GrossSales: sales.Sum(s => s.RetailGross),
            TierSavings: sales.Sum(s => s.TierSavings),
            ScPwdCount: scPwd.Count,
            ScPwdDiscounts: scPwd.Sum(s => s.DiscountAmount),
            VoidedLineCount: voided.Count,
            VoidedLineTotal: voided.Sum(),
            VatableSales: sales.Sum(s => s.VatableSales),
            VatAmount: sales.Sum(s => s.VatAmount),
            VatExemptSales: sales.Sum(s => s.VatExemptSales),
            FirstSiNo: sales.Count == 0 ? null : CashMath.FormatSiNo(sales.Min(s => s.SiNumber)),
            LastSiNo: sales.Count == 0 ? null : CashMath.FormatSiNo(sales.Max(s => s.SiNumber)),
            RefundCount: refunds.Count,
            RefundTotal: refundTotal,
            NonCashRefunds: refundTotal - cashRefunds,
            EServicesDrawerNet: eServicesNet,
            EServicesIncome: eServices.Sum(e => e.Fee + e.Margin),
            EServicesCount: eServices.Count);
    }
}
