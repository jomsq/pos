using System.Linq.Expressions;
using Application.Common;
using Application.Email;
using Application.Inventory;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.Purchasing;

public interface IPurchaseOrderService
{
    Task<PurchasingSummaryDto> GetSummaryAsync(CancellationToken ct);
    Task<PagedResult<PurchaseOrderListItemDto>> ListAsync(PoStatus? status, Guid? supplierId, int page, int pageSize, CancellationToken ct);
    Task<PurchaseOrderDto> GetAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyList<PoSuggestionDto>> GetSuggestionsAsync(Guid? supplierId, CancellationToken ct);
    Task<PurchaseOrderDto> CreateAsync(SavePurchaseOrderRequest request, CancellationToken ct);
    Task<PurchaseOrderDto> UpdateAsync(Guid id, SavePurchaseOrderRequest request, CancellationToken ct);
    Task<PurchaseOrderDto> SendAsync(Guid id, SendPurchaseOrderRequest request, CancellationToken ct);
    Task<PurchaseOrderDto> CancelAsync(Guid id, CancellationToken ct);
}

public sealed class PurchaseOrderService(
    IAppDbContext db,
    IPermissionService permissions,
    ICurrentUser currentUser,
    IDocumentNumbers numbers,
    IEmailQueue emails,
    IValidator<SavePurchaseOrderRequest> validator,
    TimeProvider clock,
    ILogger<PurchaseOrderService> logger) : IPurchaseOrderService
{
    public const int MaxPageSize = 200;

    /// <summary>Draft, Sent and PartlyReceived POs are open (still expecting goods).</summary>
    public static readonly Expression<Func<PurchaseOrder, bool>> IsOpen =
        p => p.Status == PoStatus.Draft || p.Status == PoStatus.Sent || p.Status == PoStatus.PartlyReceived;

    public static string StatusText(PoStatus status) => status switch
    {
        PoStatus.Draft => "a draft",
        PoStatus.Sent => "already sent",
        PoStatus.PartlyReceived => "partly received",
        PoStatus.Received => "received",
        PoStatus.Cancelled => "cancelled",
        _ => status.ToString(),
    };

    public async Task<PurchasingSummaryDto> GetSummaryAsync(CancellationToken ct)
    {
        await RequireViewAsync(ct);

        var supplierCount = await db.Suppliers.CountAsync(s => s.IsActive, ct);
        var open = db.PurchaseOrders.AsNoTracking().Where(IsOpen);
        var openCount = await open.CountAsync(ct);
        var onOrder = await (
                from line in db.PurchaseOrderLines.AsNoTracking()
                join po in open on line.PurchaseOrderId equals po.Id
                where line.OrderedQty > line.ReceivedQty
                select (line.OrderedQty - line.ReceivedQty) * line.CostPerUnit)
            .SumAsync(ct);

        return new PurchasingSummaryDto(supplierCount, openCount, CartCalculator.Round(onOrder));
    }

    public async Task<PagedResult<PurchaseOrderListItemDto>> ListAsync(
        PoStatus? status, Guid? supplierId, int page, int pageSize, CancellationToken ct)
    {
        await RequireViewAsync(ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.PurchaseOrders.AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(p => p.Status == s);
        }

        if (supplierId is { } sid)
        {
            query = query.Where(p => p.SupplierId == sid);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Number)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new PurchaseOrderListItemDto(
                p.Id, p.Number, p.SupplierId, p.Supplier!.Name, p.Status, p.ExpectedDate, p.Total, p.Lines.Count, p.CreatedAt))
            .ToListAsync(ct);

        return new PagedResult<PurchaseOrderListItemDto>(items, total, page, pageSize);
    }

    public async Task<PurchaseOrderDto> GetAsync(Guid id, CancellationToken ct)
    {
        await RequireViewAsync(ct);
        return await LoadDtoAsync(id, ct);
    }

    public async Task<IReadOnlyList<PoSuggestionDto>> GetSuggestionsAsync(Guid? supplierId, CancellationToken ct)
    {
        await RequireViewAsync(ct);
        if (supplierId is not { } id)
        {
            throw new BadRequestException("supplierId", "Pick a supplier to get suggestions for.");
        }

        if (!await db.Suppliers.AnyAsync(s => s.Id == id, ct))
        {
            throw new NotFoundException("Supplier not found.");
        }

        var products = await db.Products.AsNoTracking().Include(p => p.Units)
            .Where(p => p.IsActive && p.PreferredSupplierId == id && p.StockOnHand < p.ReorderLevel)
            .OrderBy(p => p.Name).ThenBy(p => p.Id)
            .ToListAsync(ct);

        return products.Select(p =>
        {
            var (unitName, size) = ProductUnits.Largest(p);
            var qty = ReorderMath.SuggestPurchaseUnits(p.StockOnHand, p.ReorderLevel, p.ReorderQty, size);
            return new PoSuggestionDto(p.Id, p.Name, unitName, size, qty, CartCalculator.Round(p.CostPrice * size), p.StockOnHand, p.ReorderLevel);
        }).ToList();
    }

    public async Task<PurchaseOrderDto> CreateAsync(SavePurchaseOrderRequest request, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        await validator.ValidateAndThrowAsync(request, ct);
        await RequireActiveSupplierAsync(request.SupplierId, ct);
        var lines = await BuildLinesAsync(request.Lines, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var number = DocumentRefs.PurchaseOrder(await numbers.NextAsync(DocumentKeys.PurchaseOrder, ct));
        var po = new PurchaseOrder
        {
            Id = Guid.CreateVersion7(),
            Number = number,
            SupplierId = request.SupplierId,
            Status = PoStatus.Draft,
            ExpectedDate = request.ExpectedDate,
            Note = Clean(request.Note),
            Total = Total(lines),
            CreatedAt = now,
            CreatedById = currentUser.UserId,
            UpdatedAt = now,
            Lines = lines,
        };
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Purchase order {Number} created for supplier {SupplierId}", number, po.SupplierId);
        return await LoadDtoAsync(po.Id, ct);
    }

    public async Task<PurchaseOrderDto> UpdateAsync(Guid id, SavePurchaseOrderRequest request, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        await validator.ValidateAndThrowAsync(request, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(id, ct);
        if (po.Status != PoStatus.Draft)
        {
            throw new ConflictException($"{po.Number} is {StatusText(po.Status)}; only a draft PO can be edited.");
        }

        if (po.SupplierId != request.SupplierId)
        {
            await RequireActiveSupplierAsync(request.SupplierId, ct);
        }

        var lines = await BuildLinesAsync(request.Lines, ct);
        await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == id).ExecuteDeleteAsync(ct);
        foreach (var line in lines)
        {
            line.PurchaseOrderId = id;
            db.PurchaseOrderLines.Add(line);
        }

        po.SupplierId = request.SupplierId;
        po.ExpectedDate = request.ExpectedDate;
        po.Note = Clean(request.Note);
        po.Total = Total(lines);
        po.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await LoadDtoAsync(id, ct);
    }

    public async Task<PurchaseOrderDto> SendAsync(Guid id, SendPurchaseOrderRequest request, CancellationToken ct)
    {
        await RequireManageAsync(ct);

        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var po = await LockAsync(id, ct);
            var resend = po.Status == PoStatus.Sent && request.Email;
            if (!resend)
            {
                if (po.Status != PoStatus.Draft)
                {
                    throw new ConflictException($"{po.Number} is {StatusText(po.Status)}; only a draft PO can be sent.");
                }

                if (!await db.PurchaseOrderLines.AnyAsync(l => l.PurchaseOrderId == id, ct))
                {
                    throw new ConflictException($"Add at least one line to {po.Number} before sending it.");
                }

                var now = clock.GetUtcNow().UtcDateTime;
                po.Status = PoStatus.Sent;
                po.SentAt = now;
                po.UpdatedAt = now;
                await db.SaveChangesAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        var dto = await LoadDtoAsync(id, ct);
        if (request.Email)
        {
            if (string.IsNullOrWhiteSpace(dto.SupplierEmail))
            {
                logger.LogInformation("Purchase order {Number} sent without email: supplier {SupplierId} has no email address",
                    dto.Number, dto.SupplierId);
            }
            else
            {
                var storeName = await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).Select(s => s.StoreName).FirstAsync(ct);
                await emails.EnqueueAsync(PurchaseOrderEmail.Build(dto, storeName), ct);
                logger.LogInformation("Purchase order {Number} email queued for supplier {SupplierId}", dto.Number, dto.SupplierId);
            }
        }

        return dto;
    }

    public async Task<PurchaseOrderDto> CancelAsync(Guid id, CancellationToken ct)
    {
        await RequireManageAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var po = await LockAsync(id, ct);
        if (po.Status is not (PoStatus.Draft or PoStatus.Sent))
        {
            throw new ConflictException($"{po.Number} is {StatusText(po.Status)}; only a draft or sent PO can be cancelled.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        po.Status = PoStatus.Cancelled;
        po.CancelledAt = now;
        po.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await LoadDtoAsync(id, ct);
    }

    public static PurchaseOrderDto ToDto(PurchaseOrder po) => new(
        po.Id,
        po.Number,
        po.SupplierId,
        po.Supplier?.Name ?? "",
        po.Supplier?.Email,
        po.Supplier?.PaymentTerms,
        po.Status,
        po.ExpectedDate,
        po.Note,
        po.Total,
        po.CreatedAt,
        po.CreatedBy?.DisplayName ?? "",
        po.SentAt,
        po.Lines.OrderBy(l => l.Position).Select(l => new PurchaseOrderLineDto(
            l.Id,
            l.ProductId,
            l.Product?.Name ?? "",
            l.Product?.Sku ?? "",
            l.UnitName,
            l.QtyInBase,
            l.OrderedQty,
            l.ReceivedQty,
            l.CostPerUnit,
            CartCalculator.LineTotal(l.OrderedQty, l.CostPerUnit),
            l.Product?.StockOnHand ?? 0m,
            l.Product?.ReorderLevel ?? 0m,
            l.Note)).ToList());

    private Task RequireViewAsync(CancellationToken ct) => permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);

    private Task RequireManageAsync(CancellationToken ct) => permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: false, ct);

    private async Task<PurchaseOrderDto> LoadDtoAsync(Guid id, CancellationToken ct)
    {
        var po = await db.PurchaseOrders.AsNoTracking()
            .Include(p => p.Supplier)
            .Include(p => p.CreatedBy)
            .Include(p => p.Lines).ThenInclude(l => l.Product)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException("Purchase order not found.");
        return ToDto(po);
    }

    /// <summary>Locks the PO row until commit so status changes and receipts don't race.</summary>
    private async Task<PurchaseOrder> LockAsync(Guid id, CancellationToken ct) =>
        (await db.PurchaseOrders.FromSql($"SELECT * FROM purchase_orders WHERE id = {id} FOR UPDATE").ToListAsync(ct)).SingleOrDefault()
        ?? throw new NotFoundException("Purchase order not found.");

    private async Task RequireActiveSupplierAsync(Guid supplierId, CancellationToken ct)
    {
        var active = await db.Suppliers.Where(s => s.Id == supplierId).Select(s => (bool?)s.IsActive).FirstOrDefaultAsync(ct);
        if (active is null)
        {
            throw new BadRequestException("supplierId", "Supplier not found.");
        }

        if (active == false)
        {
            throw new BadRequestException("supplierId", "This supplier is inactive.");
        }
    }

    private async Task<List<PurchaseOrderLine>> BuildLinesAsync(IReadOnlyList<SavePurchaseOrderLineRequest> requested, CancellationToken ct)
    {
        var ids = requested.Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Include(p => p.Units)
            .Where(p => ids.Contains(p.Id))
            .AsSplitQuery()
            .ToDictionaryAsync(p => p.Id, ct);

        var lines = new List<PurchaseOrderLine>(requested.Count);
        for (var i = 0; i < requested.Count; i++)
        {
            var line = requested[i];
            if (!products.TryGetValue(line.ProductId, out var product) || !product.IsActive)
            {
                throw new BadRequestException($"lines[{i}].productId", "Product not found or inactive.");
            }

            var unit = ProductUnits.Resolve(product, line.UnitName)
                ?? throw new BadRequestException($"lines[{i}].unitName",
                    $"{product.Name} has no unit \"{line.UnitName}\". Use {product.BaseUnit} or one of its units.");

            lines.Add(new PurchaseOrderLine
            {
                Id = Guid.CreateVersion7(),
                Position = i + 1,
                ProductId = product.Id,
                UnitName = unit.Name,
                QtyInBase = unit.QtyInBase,
                OrderedQty = line.OrderedQty,
                CostPerUnit = line.CostPerUnit,
                Note = Clean(line.Note),
            });
        }

        return lines;
    }

    private static decimal Total(IEnumerable<PurchaseOrderLine> lines) =>
        lines.Sum(l => CartCalculator.LineTotal(l.OrderedQty, l.CostPerUnit));

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class SavePurchaseOrderRequestValidator : AbstractValidator<SavePurchaseOrderRequest>
{
    public const int MaxLines = 200;

    public SavePurchaseOrderRequestValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.Lines).NotNull()
            .Must(l => l.Count <= MaxLines).WithMessage($"A purchase order can have at most {MaxLines} lines.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.UnitName).NotEmpty().MaximumLength(20);
            line.RuleFor(l => l.OrderedQty).GreaterThan(0).LessThanOrEqualTo(999_999);
            line.RuleFor(l => l.CostPerUnit).InclusiveBetween(0, 9_999_999);
            line.RuleFor(l => l.Note).MaximumLength(120);
        });
    }
}
