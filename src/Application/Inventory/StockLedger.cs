using Application.Common;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Inventory;

/// <summary>Where a stock change came from, as shown in the movement history.</summary>
public sealed record StockRef(string RefType, Guid? RefId, string RefNo, Guid? UserId, DateTime At);

/// <summary>
/// Every stock change goes through here: stock on hand, the movement row, and lots.
/// Callers run inside a transaction and save the changes.
/// </summary>
public interface IStockLedger
{
    /// <summary>Adds (positive) or removes (negative) base units atomically and records the movement. Returns the balance after.</summary>
    Task<decimal> ChangeAsync(Guid productId, decimal qty, StockMovementType type, StockRef reference, CancellationToken ct);

    /// <summary>Records the movement for a change the caller already applied while holding the product row lock.</summary>
    void Record(Guid productId, decimal qty, decimal balanceAfter, StockMovementType type, StockRef reference);

    /// <summary>Locks one lot until commit and returns it tracked, or null.</summary>
    Task<Lot?> LockLotAsync(Guid lotId, CancellationToken ct);

    /// <summary>
    /// Takes qty from the product's lots first-expiry-first-out (<see cref="LotAllocator"/>), locking them until commit.
    /// Lots never go below zero; whatever no lot covers is untracked stock.
    /// Pass <paramref name="expiredLastOn"/> (the store's today) for sales and breakage so lots that have already
    /// expired are used last; pass null for expiry write-offs and counts, which take expired stock first.
    /// </summary>
    Task<LotAllocation> TakeFromLotsAsync(Guid productId, decimal qty, DateTime at, DateOnly? expiredLastOn, CancellationToken ct);
}

public sealed class StockLedger(IAppDbContext db) : IStockLedger
{
    public async Task<decimal> ChangeAsync(Guid productId, decimal qty, StockMovementType type, StockRef reference, CancellationToken ct)
    {
        var balance = (await db.Database
            .SqlQuery<decimal>($"UPDATE products SET stock_on_hand = stock_on_hand + {qty} WHERE id = {productId} RETURNING stock_on_hand AS \"Value\"")
            .ToListAsync(ct)).Single();

        Record(productId, qty, balance, type, reference);
        return balance;
    }

    public void Record(Guid productId, decimal qty, decimal balanceAfter, StockMovementType type, StockRef reference) =>
        db.StockMovements.Add(new StockMovement
        {
            Id = Guid.CreateVersion7(),
            ProductId = productId,
            Type = type,
            RefType = reference.RefType,
            RefId = reference.RefId,
            RefNo = reference.RefNo,
            QtyIn = qty > 0 ? qty : 0m,
            QtyOut = qty < 0 ? -qty : 0m,
            BalanceAfter = balanceAfter,
            UserId = reference.UserId,
            CreatedAt = reference.At,
        });

    public async Task<Lot?> LockLotAsync(Guid lotId, CancellationToken ct) =>
        (await db.Lots.FromSql($"SELECT * FROM lots WHERE id = {lotId} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();

    public async Task<LotAllocation> TakeFromLotsAsync(Guid productId, decimal qty, DateTime at, DateOnly? expiredLastOn, CancellationToken ct)
    {
        if (qty <= 0)
        {
            return new LotAllocation([], 0m);
        }

        var lots = await db.Lots
            .FromSql($"SELECT * FROM lots WHERE product_id = {productId} AND qty_remaining > 0 ORDER BY id FOR UPDATE")
            .ToListAsync(ct);
        if (lots.Count == 0)
        {
            return new LotAllocation([], qty);
        }

        var allocation = LotAllocator.Allocate(
            lots.Select(l => new LotBalance(l.Id, l.ExpiryDate, l.ReceivedAt, l.QtyRemaining)), qty, expiredLastOn);
        foreach (var deduction in allocation.Deductions)
        {
            var lot = lots.Single(l => l.Id == deduction.LotId);
            lot.QtyRemaining -= deduction.Qty;
            lot.UpdatedAt = at;
        }

        return allocation;
    }
}
