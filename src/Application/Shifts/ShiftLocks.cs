using Application.Common;
using Contracts.Common;
using Contracts.EServices;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Shifts;

/// <summary>
/// Row locks that keep shift close and the transactions of a shift apart. Closing takes the shift row FOR UPDATE;
/// sales, refunds and paid-outs take it FOR SHARE and re-check it is open, so each one either lands before the
/// close (and is counted in its reading) or is rejected with 409. All of these must run inside a transaction.
/// </summary>
public static class ShiftLocks
{
    /// <summary>The terminal's open shift locked FOR SHARE until commit (not tracked), or null when none is open.</summary>
    public static async Task<Shift?> OpenShiftForShareAsync(this IAppDbContext db, Guid terminalId, CancellationToken ct)
    {
        EnsureTransaction(db);
        var open = nameof(ShiftStatus.Open);
        return (await db.Shifts
            .FromSql($"SELECT * FROM shifts WHERE terminal_id = {terminalId} AND status = {open} FOR SHARE")
            .AsNoTracking()
            .ToListAsync(ct)).SingleOrDefault();
    }

    /// <summary>
    /// The terminal's open shift locked FOR NO KEY UPDATE (tracked), for callers that also update the shift row
    /// (held-sale codes). Taking the stronger lock up front avoids a SHARE → UPDATE upgrade deadlock.
    /// </summary>
    public static async Task<Shift?> OpenShiftForUpdateAsync(this IAppDbContext db, Guid terminalId, CancellationToken ct)
    {
        EnsureTransaction(db);
        var open = nameof(ShiftStatus.Open);
        return (await db.Shifts
            .FromSql($"SELECT * FROM shifts WHERE terminal_id = {terminalId} AND status = {open} FOR NO KEY UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
    }

    /// <summary>
    /// A specific numbered shift on a terminal, locked FOR SHARE until commit (not tracked), for binding an
    /// owned-sequence (offline) sale to the shift the terminal reported, regardless of which shift is currently open.
    /// </summary>
    public static async Task<Shift?> ShiftByNumberForShareAsync(
        this IAppDbContext db, Guid terminalId, int number, CancellationToken ct)
    {
        EnsureTransaction(db);
        return (await db.Shifts
            .FromSql($"SELECT * FROM shifts WHERE terminal_id = {terminalId} AND number = {number} FOR SHARE")
            .AsNoTracking()
            .ToListAsync(ct)).SingleOrDefault();
    }

    /// <summary>A shift locked FOR UPDATE until commit (tracked), or null.</summary>
    public static async Task<Shift?> LockShiftAsync(this IAppDbContext db, Guid shiftId, CancellationToken ct)
    {
        EnsureTransaction(db);
        return (await db.Shifts.FromSql($"SELECT * FROM shifts WHERE id = {shiftId} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
    }

    /// <summary>
    /// Serializes paid-outs of one shift (a transaction-scoped advisory lock), so two at once can't both pass the
    /// drawer-cash check.
    /// </summary>
    public static async Task LockPaidOutsAsync(this IAppDbContext db, Guid shiftId, CancellationToken ct)
    {
        EnsureTransaction(db);
        var key = "paid-out:" + shiftId.ToString("N");
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct);
    }

    /// <summary>Opening float + cash kept from sales − cash refunds − paid-outs + e-services drawer net, for one shift.</summary>
    public static async Task<decimal> ExpectedCashAsync(this IAppDbContext db, Shift shift, CancellationToken ct)
    {
        var cashSales = await db.Payments
            .Where(p => p.Method == PaymentMethod.Cash && db.Sales.Any(s => s.Id == p.SaleId && s.ShiftId == shift.Id))
            .SumAsync(p => p.Amount, ct);
        var cashRefunds = await db.Refunds.Where(r => r.ShiftId == shift.Id && r.Method == PaymentMethod.Cash).SumAsync(r => r.Total, ct);
        var paidOuts = await db.PaidOuts.Where(p => p.ShiftId == shift.Id).SumAsync(p => p.Amount, ct);
        var eServices = await db.EServiceTransactions.Where(e => e.ShiftId == shift.Id).SumAsync(e => e.DrawerDelta, ct);
        return CashMath.ExpectedCash(shift.OpeningFloat, cashSales, cashRefunds, paidOuts, eServices);
    }

    /// <summary>A wallet row locked FOR UPDATE until commit (tracked), or null. Take it after the terminal and shift locks.</summary>
    public static async Task<Wallet?> LockWalletAsync(this IAppDbContext db, WalletKind kind, CancellationToken ct)
    {
        EnsureTransaction(db);
        var name = kind.ToString();
        return (await db.Wallets.FromSql($"SELECT * FROM wallets WHERE kind = {name} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
    }

    private static void EnsureTransaction(IAppDbContext db)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Shift row locks must be taken inside a transaction.");
        }
    }
}
