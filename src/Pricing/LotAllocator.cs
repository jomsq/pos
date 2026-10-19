namespace Pricing;

public sealed record LotBalance(Guid LotId, DateOnly? ExpiryDate, DateTime ReceivedAt, decimal QtyRemaining);

public sealed record LotDeduction(Guid LotId, decimal Qty);

/// <summary>Deductions per lot, plus any quantity no lot could cover (untracked stock).</summary>
public sealed record LotAllocation(IReadOnlyList<LotDeduction> Deductions, decimal Untracked);

public static class LotAllocator
{
    /// <summary>
    /// First-expiry-first-out: soonest expiry first (no date last), then oldest receipt. Lots never go below zero.
    /// When <paramref name="expiredLastOn"/> is given, lots that expired before that date are used last: expired stock
    /// should already be off the shelf, so a sale or breakage is assumed to come from good stock, and the expired lot
    /// stays on the Expiry tab until someone writes it off.
    /// </summary>
    public static LotAllocation Allocate(IEnumerable<LotBalance> lots, decimal qty, DateOnly? expiredLastOn = null)
    {
        var remaining = qty;
        var deductions = new List<LotDeduction>();

        var ordered = lots
            .Where(l => l.QtyRemaining > 0)
            .OrderBy(l => expiredLastOn is { } today && l.ExpiryDate < today)
            .ThenBy(l => l.ExpiryDate is null)
            .ThenBy(l => l.ExpiryDate)
            .ThenBy(l => l.ReceivedAt);

        foreach (var lot in ordered)
        {
            if (remaining <= 0)
            {
                break;
            }

            var take = Math.Min(lot.QtyRemaining, remaining);
            deductions.Add(new LotDeduction(lot.LotId, take));
            remaining -= take;
        }

        return new LotAllocation(deductions, Math.Max(remaining, 0m));
    }
}
