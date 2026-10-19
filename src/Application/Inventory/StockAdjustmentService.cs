using Application.Common;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.Inventory;

public interface IStockAdjustmentService
{
    Task<PagedResult<StockAdjustmentDto>> ListAsync(Guid? productId, int page, int pageSize, CancellationToken ct);
    Task<StockAdjustmentDto> GetAsync(Guid id, CancellationToken ct);
    Task<StockAdjustmentDto> CreateAsync(CreateAdjustmentRequest request, CancellationToken ct);

    /// <summary>Writes off a lot's remaining quantity as an Expired adjustment (movement type WriteOff).</summary>
    Task<StockAdjustmentDto> WriteOffLotAsync(Guid lotId, LotWriteOffRequest request, CancellationToken ct);
}

public sealed class StockAdjustmentService(
    IAppDbContext db,
    IPermissionService permissions,
    IStockApprovals stockApprovals,
    ICurrentUser currentUser,
    IDocumentNumbers numbers,
    IStockLedger ledger,
    IValidator<CreateAdjustmentRequest> validator,
    TimeProvider clock,
    ILogger<StockAdjustmentService> logger) : IStockAdjustmentService
{
    public const int MaxPageSize = 200;

    public async Task<PagedResult<StockAdjustmentDto>> ListAsync(Guid? productId, int page, int pageSize, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.StockAdjustments.AsNoTracking();
        if (productId is { } pid)
        {
            query = query.Where(a => a.ProductId == pid);
        }

        var total = await query.CountAsync(ct);
        var items = await Project(query
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Number)
                .Skip((page - 1) * pageSize).Take(pageSize))
            .ToListAsync(ct);

        return new PagedResult<StockAdjustmentDto>(items, total, page, pageSize);
    }

    public async Task<StockAdjustmentDto> GetAsync(Guid id, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);
        return await LoadDtoAsync(id, ct);
    }

    public async Task<StockAdjustmentDto> CreateAsync(CreateAdjustmentRequest request, CancellationToken ct)
    {
        await stockApprovals.EnsureNotDeniedAsync(ct);
        await validator.ValidateAndThrowAsync(request, ct);

        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.ProductId, ct)
            ?? throw new BadRequestException("productId", "Product not found.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var approval = await stockApprovals.ApproveAsync(ApprovalAction.StockAdjustment, request.ApprovalToken, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        if (request.Qty < 0)
        {
            var remove = -request.Qty;
            if (request.LotId is { } lotId)
            {
                var lot = await ledger.LockLotAsync(lotId, ct);
                if (lot is null || lot.ProductId != product.Id)
                {
                    throw new BadRequestException("lotId", $"That lot isn't a lot of {product.Name}.");
                }

                if (lot.QtyRemaining < remove)
                {
                    throw new BadRequestException("qty", $"That lot only has {lot.QtyRemaining:0.###} {product.BaseUnit} left.");
                }

                lot.QtyRemaining -= remove;
                lot.UpdatedAt = now;
            }
            else
            {
                // An Expired adjustment removes expired stock first; breakage, loss and corrections come from good stock.
                var expiredLastOn = request.Reason == AdjustmentReason.Expired ? (DateOnly?)null : StoreTime.Today(clock);
                await ledger.TakeFromLotsAsync(product.Id, remove, now, expiredLastOn, ct);
            }
        }

        var adjustment = await AddAsync(product, request.LotId, request.Reason, request.Qty, request.Note, approval,
            StockMovementType.Adjust, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Adjustment {Number}: {Qty} {Unit} of {ProductId} ({Reason}) by {UserId}, approved by {ApproverId}",
            adjustment.Number, adjustment.Qty, product.BaseUnit, product.Id, adjustment.Reason, adjustment.CreatedById, adjustment.ApprovedById);
        return await LoadDtoAsync(adjustment.Id, ct);
    }

    public async Task<StockAdjustmentDto> WriteOffLotAsync(Guid lotId, LotWriteOffRequest request, CancellationToken ct)
    {
        await stockApprovals.EnsureNotDeniedAsync(ct);
        if (request.Note is { Length: > 300 })
        {
            throw new BadRequestException("note", "The note can be at most 300 characters.");
        }

        var productId = await db.Lots.AsNoTracking().Where(l => l.Id == lotId).Select(l => (Guid?)l.ProductId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Lot not found.");
        var product = await db.Products.AsNoTracking().FirstAsync(p => p.Id == productId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var approval = await stockApprovals.ApproveAsync(ApprovalAction.LotWriteOff, request.ApprovalToken, ct);

        var lot = await ledger.LockLotAsync(lotId, ct) ?? throw new NotFoundException("Lot not found.");
        if (lot.QtyRemaining <= 0)
        {
            throw new ConflictException("This lot has nothing left to write off.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var qty = lot.QtyRemaining;
        lot.QtyRemaining = 0;
        lot.UpdatedAt = now;

        var adjustment = await AddAsync(product, lot.Id, AdjustmentReason.Expired, -qty, request.Note, approval,
            StockMovementType.WriteOff, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Lot {LotId} written off as {Number}: {Qty} {Unit} of {ProductId}",
            lot.Id, adjustment.Number, qty, product.BaseUnit, product.Id);
        return await LoadDtoAsync(adjustment.Id, ct);
    }

    /// <summary>Adds the adjustment, changes stock on hand, and writes its movement. The caller saves.</summary>
    private async Task<StockAdjustment> AddAsync(
        Product product, Guid? lotId, AdjustmentReason reason, decimal qty, string? note, StockApproval approval,
        StockMovementType movementType, DateTime now, CancellationToken ct)
    {
        var adjustment = new StockAdjustment
        {
            Id = Guid.CreateVersion7(),
            Number = DocumentRefs.Adjustment(await numbers.NextAsync(DocumentKeys.Adjustment, ct)),
            ProductId = product.Id,
            LotId = lotId,
            Reason = reason,
            Qty = qty,
            ValueAtCost = CartCalculator.Round(Math.Abs(qty) * product.CostPrice),
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedAt = now,
            CreatedById = currentUser.UserId,
            ApprovedById = approval.ApprovedById,
            ApprovalEventId = approval.ApprovalEventId,
        };
        db.StockAdjustments.Add(adjustment);

        await ledger.ChangeAsync(product.Id, qty, movementType,
            new StockRef("adjustment", adjustment.Id, DocumentRefs.AdjustmentMovement(adjustment.Number, reason), currentUser.UserId, now), ct);
        return adjustment;
    }

    private async Task<StockAdjustmentDto> LoadDtoAsync(Guid id, CancellationToken ct) =>
        await Project(db.StockAdjustments.AsNoTracking().Where(a => a.Id == id)).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Adjustment not found.");

    private static IQueryable<StockAdjustmentDto> Project(IQueryable<StockAdjustment> query) =>
        query.Select(a => new StockAdjustmentDto(
            a.Id,
            a.Number,
            a.ProductId,
            a.Product!.Name,
            a.Product.BaseUnit,
            a.LotId,
            a.Reason,
            a.Qty,
            a.ValueAtCost,
            a.Note,
            a.CreatedAt,
            a.CreatedBy!.DisplayName,
            a.ApprovedBy != null ? a.ApprovedBy.DisplayName : null));
}

public sealed class CreateAdjustmentRequestValidator : AbstractValidator<CreateAdjustmentRequest>
{
    public CreateAdjustmentRequestValidator()
    {
        RuleFor(x => x.ProductId).NotEmpty();
        RuleFor(x => x.Reason).IsInEnum();
        RuleFor(x => x.Qty).NotEqual(0).WithMessage("Enter a quantity other than zero.")
            .InclusiveBetween(-999_999, 999_999);
        RuleFor(x => x.Qty).LessThan(0)
            .WithMessage("Damaged, expired and lost or stolen stock is removed: enter a negative quantity.")
            .When(x => x.Qty != 0 && x.Reason is AdjustmentReason.Damaged or AdjustmentReason.Expired or AdjustmentReason.LostStolen);
        RuleFor(x => x.LotId).Null().WithMessage("Only stock removals (negative quantities) can name a lot.")
            .When(x => x.Qty > 0);
        RuleFor(x => x.Note).MaximumLength(300);
    }
}
