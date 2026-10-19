using Application.Common;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.Inventory;

public interface IStockCountService
{
    Task<IReadOnlyList<StockCountListItemDto>> ListAsync(StockCountStatus? status, CancellationToken ct);
    Task<StockCountDto> GetAsync(Guid id, CancellationToken ct);
    Task<StockCountDto> StartAsync(StartStockCountRequest request, CancellationToken ct);
    Task<StockCountLineDto> RecordAsync(Guid id, Guid productId, RecordCountRequest request, CancellationToken ct);
    Task<StockCountDto> PostAsync(Guid id, CancellationToken ct);
    Task<StockCountDto> CancelAsync(Guid id, CancellationToken ct);
}

public sealed class StockCountService(
    IAppDbContext db,
    IPermissionService permissions,
    ICurrentUser currentUser,
    IDocumentNumbers numbers,
    IStockLedger ledger,
    IValidator<StartStockCountRequest> startValidator,
    IValidator<RecordCountRequest> recordValidator,
    TimeProvider clock,
    ILogger<StockCountService> logger) : IStockCountService
{
    public const int ListLimit = 200;

    public async Task<IReadOnlyList<StockCountListItemDto>> ListAsync(StockCountStatus? status, CancellationToken ct)
    {
        await RequireViewAsync(ct);

        var query = db.StockCounts.AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(c => c.Status == s);
        }

        return await query
            .OrderByDescending(c => c.StartedAt).ThenByDescending(c => c.Number)
            .Take(ListLimit)
            .Select(c => new StockCountListItemDto(
                c.Id, c.Number, c.Name, c.Status, c.StartedAt, c.StartedBy!.DisplayName,
                c.Lines.Count, c.Lines.Count(l => l.CountedQty != null)))
            .ToListAsync(ct);
    }

    public async Task<StockCountDto> GetAsync(Guid id, CancellationToken ct)
    {
        await RequireViewAsync(ct);
        return await LoadDtoAsync(id, ct);
    }

    public async Task<StockCountDto> StartAsync(StartStockCountRequest request, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        await startValidator.ValidateAndThrowAsync(request, ct);

        if (request.CategoryId is { } categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
        {
            throw new BadRequestException("categoryId", "Category not found.");
        }

        var ids = request.ProductIds?.Distinct().ToList() ?? [];
        if (ids.Count > 0)
        {
            var found = await db.Products.CountAsync(p => ids.Contains(p.Id), ct);
            if (found != ids.Count)
            {
                throw new BadRequestException("productIds", "One or more products were not found.");
            }
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Allocating the number locks the COUNT sequence row, so concurrent starts can't both pass the overlap check.
        var number = (int)await numbers.NextAsync(DocumentKeys.StockCount, ct);

        var products = await SelectProducts(request.CategoryId, ids)
            .OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Name, p.StockOnHand })
            .ToListAsync(ct);
        if (products.Count == 0)
        {
            throw new BadRequestException("productIds", "There are no products to count.");
        }

        var productIds = products.Select(p => p.Id).ToList();
        var busy = await (
                from line in db.StockCountLines.AsNoTracking()
                join other in db.StockCounts on line.StockCountId equals other.Id
                where other.Status == StockCountStatus.InProgress && productIds.Contains(line.ProductId)
                select new { other.Number, line.ProductId })
            .FirstOrDefaultAsync(ct);
        if (busy is not null)
        {
            var name = products.First(p => p.Id == busy.ProductId).Name;
            throw new ConflictException($"{name} is already in count #{busy.Number}. Post or cancel that count first.");
        }

        var count = new StockCount
        {
            Id = Guid.CreateVersion7(),
            Number = number,
            Name = request.Name.Trim(),
            Status = StockCountStatus.InProgress,
            CategoryId = request.CategoryId,
            StartedAt = clock.GetUtcNow().UtcDateTime,
            StartedById = currentUser.UserId,
            Lines = products.Select(p => new StockCountLine
            {
                Id = Guid.CreateVersion7(),
                ProductId = p.Id,
                SystemQtyAtStart = p.StockOnHand,
            }).ToList(),
        };
        db.StockCounts.Add(count);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Stock count #{Number} started with {LineCount} products", count.Number, count.Lines.Count);
        return await LoadDtoAsync(count.Id, ct);
    }

    public async Task<StockCountLineDto> RecordAsync(Guid id, Guid productId, RecordCountRequest request, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        await recordValidator.ValidateAndThrowAsync(request, ct);

        // Locked like posting, so a recount can't slip in while the count is being posted.
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var count = await LockAsync(id, ct);
            EnsureInProgress(count);

            var line = await db.StockCountLines.FirstOrDefaultAsync(l => l.StockCountId == id && l.ProductId == productId, ct)
                ?? throw new NotFoundException("That product isn't in this count.");
            line.CountedQty = request.CountedQty;
            line.CountedAt = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        var dto = await LoadDtoAsync(id, ct);
        return dto.Lines.Single(l => l.ProductId == productId);
    }

    public async Task<StockCountDto> PostAsync(Guid id, CancellationToken ct)
    {
        await RequireManageAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var count = await LockAsync(id, ct);
        EnsureInProgress(count);

        var lines = await db.StockCountLines.Where(l => l.StockCountId == id && l.CountedQty != null && l.CountedAt != null)
            .OrderBy(l => l.ProductId)
            .ToListAsync(ct);
        var nets = await NetMovementsAsync(id, count.StartedAt, ct);
        var ids = lines.Select(l => l.ProductId).ToList();
        var costs = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.CostPrice, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var reference = new StockRef("count", count.Id, DocumentRefs.StockCount(count.Number), currentUser.UserId, now);
        var changed = 0;
        foreach (var line in lines)
        {
            var net = nets.GetValueOrDefault(line.ProductId);
            var variance = StockCountMath.Variance(line.SystemQtyAtStart, net, line.CountedQty!.Value);
            line.ExpectedAtCount = StockCountMath.Expected(line.SystemQtyAtStart, net);
            line.Variance = variance;
            line.VarianceValue = CartCalculator.Round(variance * costs.GetValueOrDefault(line.ProductId));
            if (variance == 0)
            {
                continue;
            }

            if (variance < 0)
            {
                // A count reconciles the shelf, so missing stock is taken from expired lots first.
                await ledger.TakeFromLotsAsync(line.ProductId, -variance, now, expiredLastOn: null, ct);
            }

            await ledger.ChangeAsync(line.ProductId, variance, StockMovementType.CountVariance, reference, ct);
            changed++;
        }

        count.Status = StockCountStatus.Posted;
        count.PostedAt = now;
        count.PostedById = currentUser.UserId;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Stock count #{Number} posted: {Counted} counted, {Changed} variances", count.Number, lines.Count, changed);
        return await LoadDtoAsync(id, ct);
    }

    public async Task<StockCountDto> CancelAsync(Guid id, CancellationToken ct)
    {
        await RequireManageAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var count = await LockAsync(id, ct);
        EnsureInProgress(count);
        count.Status = StockCountStatus.Cancelled;
        count.CancelledAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await LoadDtoAsync(id, ct);
    }

    private Task RequireViewAsync(CancellationToken ct) => permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);

    private Task RequireManageAsync(CancellationToken ct) => permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: false, ct);

    private static void EnsureInProgress(StockCount count)
    {
        if (count.Status != StockCountStatus.InProgress)
        {
            throw new ConflictException($"Count #{count.Number} is {count.Status.ToString().ToLowerInvariant()}; only a count in progress can change.");
        }
    }

    private IQueryable<Product> SelectProducts(Guid? categoryId, List<Guid> ids)
    {
        var query = db.Products.AsNoTracking();
        return (categoryId, ids.Count > 0) switch
        {
            (null, false) => query.Where(p => p.IsActive),
            (null, true) => query.Where(p => ids.Contains(p.Id)),
            ({ } cat, false) => query.Where(p => p.IsActive && p.CategoryId == cat),
            ({ } cat, true) => query.Where(p => ids.Contains(p.Id) || (p.IsActive && p.CategoryId == cat)),
        };
    }

    private async Task<StockCount> LockAsync(Guid id, CancellationToken ct) =>
        (await db.StockCounts.FromSql($"SELECT * FROM stock_counts WHERE id = {id} FOR UPDATE").ToListAsync(ct)).SingleOrDefault()
        ?? throw new NotFoundException("Stock count not found.");

    /// <summary>Σ(in − out) per counted product for movements after the start and up to the moment the line was counted.</summary>
    private async Task<Dictionary<Guid, decimal>> NetMovementsAsync(Guid countId, DateTime startedAt, CancellationToken ct) =>
        await db.StockCountLines.AsNoTracking()
            .Where(l => l.StockCountId == countId && l.CountedAt != null)
            .Select(l => new
            {
                l.ProductId,
                Net = db.StockMovements
                    .Where(m => m.ProductId == l.ProductId && m.CreatedAt > startedAt && m.CreatedAt <= l.CountedAt)
                    .Sum(m => (decimal?)(m.QtyIn - m.QtyOut)) ?? 0m,
            })
            .ToDictionaryAsync(x => x.ProductId, x => x.Net, ct);

    private async Task<StockCountDto> LoadDtoAsync(Guid id, CancellationToken ct)
    {
        var count = await db.StockCounts.AsNoTracking()
            .Include(c => c.StartedBy)
            .Include(c => c.Lines).ThenInclude(l => l.Product)
            .AsSplitQuery()
            .FirstOrDefaultAsync(c => c.Id == id, ct)
            ?? throw new NotFoundException("Stock count not found.");

        // Posted counts keep the variance they were posted with; otherwise it is calculated live.
        var nets = count.Status == StockCountStatus.Posted
            ? new Dictionary<Guid, decimal>()
            : await NetMovementsAsync(id, count.StartedAt, ct);

        var lines = count.Lines
            .OrderBy(l => l.Product?.Name).ThenBy(l => l.ProductId)
            .Select(l => ToLineDto(l, count.Status, nets))
            .ToList();

        return new StockCountDto(
            count.Id, count.Number, count.Name, count.Status, count.StartedAt, count.StartedBy?.DisplayName ?? "",
            count.PostedAt, lines.Count, lines.Count(l => l.CountedQty is not null), lines);
    }

    private static StockCountLineDto ToLineDto(StockCountLine l, StockCountStatus status, Dictionary<Guid, decimal> nets)
    {
        decimal? expected = null, variance = null, value = null;
        if (status == StockCountStatus.Posted)
        {
            (expected, variance, value) = (l.ExpectedAtCount, l.Variance, l.VarianceValue);
        }
        else if (l.CountedQty is { } counted && l.CountedAt is not null)
        {
            var net = nets.GetValueOrDefault(l.ProductId);
            expected = StockCountMath.Expected(l.SystemQtyAtStart, net);
            variance = StockCountMath.Variance(l.SystemQtyAtStart, net, counted);
            value = CartCalculator.Round(variance.Value * (l.Product?.CostPrice ?? 0m));
        }

        return new StockCountLineDto(
            l.ProductId, l.Product?.Name ?? "", l.Product?.Sku ?? "", l.Product?.BaseUnit ?? "",
            l.SystemQtyAtStart, l.CountedQty, l.CountedAt, expected, variance, value);
    }
}

public sealed class StartStockCountRequestValidator : AbstractValidator<StartStockCountRequest>
{
    public const int MaxProducts = 5000;

    public StartStockCountRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.ProductIds)
            .Must(ids => ids!.Count <= MaxProducts).WithMessage($"A count can have at most {MaxProducts} products.")
            .Must(ids => !ids!.Contains(Guid.Empty)).WithMessage("Product ids must not be empty.")
            .When(x => x.ProductIds is not null);
    }
}

public sealed class RecordCountRequestValidator : AbstractValidator<RecordCountRequest>
{
    public RecordCountRequestValidator()
    {
        RuleFor(x => x.CountedQty).InclusiveBetween(0, 9_999_999);
    }
}
