using Application.Common;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Pricing;

namespace Application.Inventory;

public interface IStockMovementService
{
    Task<PagedResult<StockMovementDto>> ListAsync(StockMovementQuery query, CancellationToken ct);
}

public interface ILotService
{
    Task<ExpirySummaryDto> GetExpiryAsync(CancellationToken ct);
    Task<LotDto> FlagAsync(Guid id, LotFlagRequest request, CancellationToken ct);
}

public interface IInventorySummaryService
{
    Task<InventorySummaryDto> GetAsync(CancellationToken ct);
}

public sealed class StockMovementService(IAppDbContext db, IPermissionService permissions) : IStockMovementService
{
    public const int MaxPageSize = 200;

    public async Task<PagedResult<StockMovementDto>> ListAsync(StockMovementQuery q, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, MaxPageSize);

        var query = db.StockMovements.AsNoTracking();
        if (q.ProductId is { } productId)
        {
            query = query.Where(m => m.ProductId == productId);
        }

        if (q.Type is { } type)
        {
            var domainType = MovementTypes.FromContract(type);
            query = query.Where(m => m.Type == domainType);
        }

        // From and To are store dates (Asia/Manila), both inclusive.
        if (q.From is { } from)
        {
            var start = StoreTime.StartOfDayUtc(from);
            query = query.Where(m => m.CreatedAt >= start);
        }

        if (q.To is { } to)
        {
            var end = StoreTime.StartOfDayUtc(to.AddDays(1));
            query = query.Where(m => m.CreatedAt < end);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(m => new
            {
                Movement = m,
                ByName = db.Users.Where(u => u.Id == m.UserId).Select(u => u.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(ct);

        var items = rows.Select(x => new StockMovementDto(
            x.Movement.Id, x.Movement.ProductId, MovementTypes.ToContract(x.Movement.Type), x.Movement.RefNo,
            x.Movement.QtyIn, x.Movement.QtyOut, x.Movement.BalanceAfter, x.ByName, x.Movement.CreatedAt)).ToList();
        return new PagedResult<StockMovementDto>(items, total, page, pageSize);
    }
}

public sealed class LotService(IAppDbContext db, IPermissionService permissions, TimeProvider clock) : ILotService
{
    private static readonly ExpiryStatus[] Buckets = [ExpiryStatus.Expired, ExpiryStatus.Within7Days, ExpiryStatus.Within30Days];

    public async Task<ExpirySummaryDto> GetExpiryAsync(CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);
        var today = StoreTime.Today(clock);
        var limit = today.AddDays(ExpiryRules.ListWindowDays);

        var rows = await Project(db.Lots.AsNoTracking()
                .Where(l => l.QtyRemaining > 0 && l.ExpiryDate != null && l.ExpiryDate <= limit)
                .OrderBy(l => l.ExpiryDate).ThenBy(l => l.ReceivedAt).ThenBy(l => l.Id))
            .ToListAsync(ct);

        var lots = rows.Select(r => ToDto(r, today)).ToList();
        var buckets = Buckets
            .Select(status =>
            {
                var inBucket = lots.Where(l => l.Status == status).ToList();
                return new ExpiryBucketDto(status, inBucket.Count, inBucket.Sum(l => l.ValueAtCost));
            })
            .ToList();
        return new ExpirySummaryDto(buckets, lots);
    }

    public async Task<LotDto> FlagAsync(Guid id, LotFlagRequest request, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: false, ct);
        if (!Enum.IsDefined(request.Flag))
        {
            throw new BadRequestException("flag", "Unknown lot flag.");
        }

        var updated = await db.Lots.Where(l => l.Id == id).ExecuteUpdateAsync(s => s
            .SetProperty(l => l.Flag, request.Flag)
            .SetProperty(l => l.UpdatedAt, clock.GetUtcNow().UtcDateTime), ct);
        if (updated == 0)
        {
            throw new NotFoundException("Lot not found.");
        }

        var row = await Project(db.Lots.AsNoTracking().Where(l => l.Id == id)).FirstAsync(ct);
        return ToDto(row, StoreTime.Today(clock));
    }

    /// <summary>Lots with their product and where they came from. ValueAtCost uses the product's current cost.</summary>
    internal sealed record LotRow(Lot Lot, string ProductName, string BaseUnit, decimal CostPrice, string? ReceiptNumber, string? PurchaseOrderNumber);

    internal static IQueryable<LotRow> Project(IQueryable<Lot> query) =>
        query.Select(l => new LotRow(
            l,
            l.Product!.Name,
            l.Product.BaseUnit,
            l.Product.CostPrice,
            l.StockReceipt != null ? l.StockReceipt.Number : null,
            l.StockReceipt != null && l.StockReceipt.PurchaseOrder != null ? l.StockReceipt.PurchaseOrder.Number : null));

    internal static LotDto ToDto(LotRow r, DateOnly today) => new(
        r.Lot.Id,
        r.Lot.ProductId,
        r.ProductName,
        r.BaseUnit,
        r.ReceiptNumber,
        r.PurchaseOrderNumber,
        r.Lot.ReceivedDate,
        r.Lot.ExpiryDate,
        r.Lot.QtyReceived,
        r.Lot.QtyRemaining,
        CartCalculator.Round(r.Lot.QtyRemaining * r.CostPrice),
        ExpiryRules.DaysToExpiry(r.Lot.ExpiryDate, today),
        ExpiryRules.Status(r.Lot.ExpiryDate, today),
        r.Lot.Flag);
}

public sealed class InventorySummaryService(IAppDbContext db, IPermissionService permissions, TimeProvider clock) : IInventorySummaryService
{
    public async Task<InventorySummaryDto> GetAsync(CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);

        var products = await db.Products.AsNoTracking()
            .Where(p => p.IsActive)
            .Select(p => new { p.StockOnHand, p.CostPrice, p.ReorderLevel })
            .ToListAsync(ct);

        var today = StoreTime.Today(clock);
        var limit = today.AddDays(ExpiryRules.ListWindowDays);
        var expiries = await db.Lots.AsNoTracking()
            .Where(l => l.QtyRemaining > 0 && l.ExpiryDate != null && l.ExpiryDate <= limit)
            .Select(l => l.ExpiryDate)
            .ToListAsync(ct);
        var statuses = expiries.Select(e => ExpiryRules.Status(e, today)).ToList();

        return new InventorySummaryDto(
            products.Sum(p => CostMath.StockValue(p.StockOnHand, p.CostPrice)),
            products.Count,
            products.Count(p => p.StockOnHand > 0 && p.StockOnHand < p.ReorderLevel),
            products.Count(p => p.StockOnHand <= 0),
            statuses.Count(s => s == ExpiryStatus.Expired),
            statuses.Count(s => s is ExpiryStatus.Within7Days or ExpiryStatus.Within30Days));
    }
}
