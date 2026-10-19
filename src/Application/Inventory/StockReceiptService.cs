using Application.Common;
using Application.Purchasing;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.Inventory;

public interface IStockReceiptService
{
    Task<PagedResult<StockReceiptDto>> ListAsync(ReceiptStatus? status, int page, int pageSize, CancellationToken ct);
    Task<StockReceiptDto> GetAsync(Guid id, CancellationToken ct);
    Task<StockReceiptDto> CreateAsync(SaveStockReceiptRequest request, CancellationToken ct);
    Task<StockReceiptDto> UpdateAsync(Guid id, SaveStockReceiptRequest request, CancellationToken ct);
    Task<StockReceiptDto> PostAsync(Guid id, CancellationToken ct);
}

public sealed class StockReceiptService(
    IAppDbContext db,
    IPermissionService permissions,
    ICurrentUser currentUser,
    IDocumentNumbers numbers,
    IStockLedger ledger,
    IValidator<SaveStockReceiptRequest> validator,
    TimeProvider clock,
    ILogger<StockReceiptService> logger) : IStockReceiptService
{
    public const int MaxPageSize = 200;

    public async Task<PagedResult<StockReceiptDto>> ListAsync(ReceiptStatus? status, int page, int pageSize, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.StockReceipts.AsNoTracking();
        if (status is { } s)
        {
            query = query.Where(r => r.Status == s);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Number)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(r => new
            {
                Receipt = r,
                SupplierName = r.Supplier!.Name,
                PoNumber = r.PurchaseOrder != null ? r.PurchaseOrder.Number : null,
                CreatedByName = r.CreatedBy!.DisplayName,
            })
            .ToListAsync(ct);

        var items = rows.Select(x => new StockReceiptDto(
            x.Receipt.Id, x.Receipt.Number, x.Receipt.SupplierId, x.SupplierName, x.Receipt.PurchaseOrderId, x.PoNumber,
            x.Receipt.SupplierInvoiceNo, x.Receipt.ReceivedDate, x.Receipt.Status, x.Receipt.Total, x.Receipt.CreatedAt,
            x.CreatedByName, x.Receipt.PostedAt, [])).ToList();
        return new PagedResult<StockReceiptDto>(items, total, page, pageSize);
    }

    public async Task<StockReceiptDto> GetAsync(Guid id, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: true, ct);
        return await LoadDtoAsync(id, ct);
    }

    public async Task<StockReceiptDto> CreateAsync(SaveStockReceiptRequest request, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        await validator.ValidateAndThrowAsync(request, ct);
        var lines = await BuildLinesAsync(request, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receipt = new StockReceipt
        {
            Id = Guid.CreateVersion7(),
            Number = DocumentRefs.StockReceipt(await numbers.NextAsync(DocumentKeys.StockReceipt, ct)),
            Status = ReceiptStatus.Draft,
            CreatedAt = now,
            CreatedById = currentUser.UserId,
            Lines = lines,
        };
        Apply(receipt, request, lines, now);
        db.StockReceipts.Add(receipt);
        await db.SaveChangesAsync(ct);

        if (request.Post)
        {
            await PostCoreAsync(receipt.Id, ct);
        }

        await tx.CommitAsync(ct);
        return await LoadDtoAsync(receipt.Id, ct);
    }

    public async Task<StockReceiptDto> UpdateAsync(Guid id, SaveStockReceiptRequest request, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        await validator.ValidateAndThrowAsync(request, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receipt = await LockAsync(id, ct);
        if (receipt.Status != ReceiptStatus.Draft)
        {
            throw new ConflictException($"{receipt.Number} is already posted; only a draft receipt can be edited.");
        }

        var lines = await BuildLinesAsync(request, ct);
        await db.StockReceiptLines.Where(l => l.StockReceiptId == id).ExecuteDeleteAsync(ct);
        foreach (var line in lines)
        {
            line.StockReceiptId = id;
            db.StockReceiptLines.Add(line);
        }

        Apply(receipt, request, lines, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);

        if (request.Post)
        {
            await PostCoreAsync(id, ct);
        }

        await tx.CommitAsync(ct);
        return await LoadDtoAsync(id, ct);
    }

    public async Task<StockReceiptDto> PostAsync(Guid id, CancellationToken ct)
    {
        await RequireManageAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await PostCoreAsync(id, ct);
        await tx.CommitAsync(ct);
        return await LoadDtoAsync(id, ct);
    }

    public static StockReceiptDto ToDto(StockReceipt r) => new(
        r.Id,
        r.Number,
        r.SupplierId,
        r.Supplier?.Name ?? "",
        r.PurchaseOrderId,
        r.PurchaseOrder?.Number,
        r.SupplierInvoiceNo,
        r.ReceivedDate,
        r.Status,
        r.Total,
        r.CreatedAt,
        r.CreatedBy?.DisplayName ?? "",
        r.PostedAt,
        r.Lines.OrderBy(l => l.Position).Select(l => new StockReceiptLineDto(
            l.Id,
            l.ProductId,
            l.Product?.Name ?? "",
            l.PurchaseOrderLineId,
            l.UnitName,
            l.QtyInBase,
            l.OrderedQty,
            l.ReceivedQty,
            BaseQty(l),
            l.CostPerUnit,
            l.ExpiryDate,
            CartCalculator.LineTotal(l.ReceivedQty, l.CostPerUnit))).ToList());

    public static decimal BaseQty(StockReceiptLine line) => Math.Round(line.ReceivedQty * line.QtyInBase, 3, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Posts a draft inside the caller's transaction. Per received line: weighted average cost, stock on hand + a StockIn
    /// movement, a lot for expiry-tracked products, and the PO line's received quantity. Then the PO status.
    /// </summary>
    private async Task PostCoreAsync(Guid id, CancellationToken ct)
    {
        var receipt = await LockAsync(id, ct);
        if (receipt.Status != ReceiptStatus.Draft)
        {
            throw new ConflictException($"{receipt.Number} is already posted.");
        }

        var lines = await db.StockReceiptLines.Where(l => l.StockReceiptId == id).OrderBy(l => l.Position).ToListAsync(ct);
        var received = lines.Where(l => l.ReceivedQty > 0).ToList();
        if (received.Count == 0)
        {
            throw new BadRequestException("lines", "Receive at least one item before posting.");
        }

        PurchaseOrder? po = null;
        var poLines = new List<PurchaseOrderLine>();
        if (receipt.PurchaseOrderId is { } poId)
        {
            po = (await db.PurchaseOrders.FromSql($"SELECT * FROM purchase_orders WHERE id = {poId} FOR UPDATE").ToListAsync(ct)).Single();
            EnsureCanReceive(po);
            poLines = await db.PurchaseOrderLines.Where(l => l.PurchaseOrderId == poId).ToListAsync(ct);
        }

        // Lock the products in id order so concurrent receipts and sales can't deadlock.
        var ids = received.Select(l => l.ProductId).Distinct().OrderBy(x => x).ToArray();
        var products = (await db.Products
                .FromSql($"SELECT * FROM products WHERE id = ANY({ids}) ORDER BY id FOR UPDATE")
                .ToListAsync(ct))
            .ToDictionary(p => p.Id);

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.ReceivedQty > 0 && products[line.ProductId].TrackExpiry && line.ExpiryDate is null)
            {
                throw new BadRequestException($"lines[{i}].expiryDate",
                    $"{products[line.ProductId].Name} tracks expiry dates. Enter the expiry date before posting.");
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var reference = new StockRef("receipt", receipt.Id, po?.Number ?? receipt.Number, currentUser.UserId, now);
        foreach (var line in received)
        {
            var product = products[line.ProductId];
            var baseQty = BaseQty(line);
            var unitCost = line.CostPerUnit / line.QtyInBase;

            product.CostPrice = CostMath.WeightedAverage(product.StockOnHand, product.CostPrice, baseQty, unitCost);
            product.StockOnHand += baseQty;
            ledger.Record(product.Id, baseQty, product.StockOnHand, StockMovementType.StockIn, reference);

            if (product.TrackExpiry)
            {
                db.Lots.Add(new Lot
                {
                    Id = Guid.CreateVersion7(),
                    ProductId = product.Id,
                    StockReceiptId = receipt.Id,
                    ReceivedDate = receipt.ReceivedDate,
                    ReceivedAt = now,
                    ExpiryDate = line.ExpiryDate,
                    QtyReceived = baseQty,
                    QtyRemaining = baseQty,
                    CostPerBase = Math.Round(unitCost, 4, MidpointRounding.AwayFromZero),
                    Flag = LotFlag.None,
                    UpdatedAt = now,
                });
            }

            if (line.PurchaseOrderLineId is { } poLineId && poLines.FirstOrDefault(l => l.Id == poLineId) is { } poLine)
            {
                poLine.ReceivedQty += poLine.QtyInBase == line.QtyInBase
                    ? line.ReceivedQty
                    : Math.Round(baseQty / poLine.QtyInBase, 3, MidpointRounding.AwayFromZero);
            }
        }

        if (po is not null)
        {
            po.Status = poLines.All(l => l.ReceivedQty >= l.OrderedQty) ? PoStatus.Received : PoStatus.PartlyReceived;
            po.UpdatedAt = now;
        }

        receipt.Status = ReceiptStatus.Posted;
        receipt.PostedAt = now;
        receipt.PostedById = currentUser.UserId;
        receipt.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Stock receipt {Number} posted: {LineCount} lines, PO {PoNumber} now {PoStatus}",
            receipt.Number, received.Count, po?.Number, po?.Status);
    }

    private Task RequireManageAsync(CancellationToken ct) => permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: false, ct);

    private static void EnsureCanReceive(PurchaseOrder po)
    {
        if (po.Status is not (PoStatus.Draft or PoStatus.Sent or PoStatus.PartlyReceived))
        {
            throw new ConflictException($"{po.Number} is {PurchaseOrderService.StatusText(po.Status)}; it can't receive more stock.");
        }
    }

    private async Task<StockReceipt> LockAsync(Guid id, CancellationToken ct) =>
        (await db.StockReceipts.FromSql($"SELECT * FROM stock_receipts WHERE id = {id} FOR UPDATE").ToListAsync(ct)).SingleOrDefault()
        ?? throw new NotFoundException("Stock receipt not found.");

    private async Task<StockReceiptDto> LoadDtoAsync(Guid id, CancellationToken ct)
    {
        var receipt = await db.StockReceipts.AsNoTracking()
            .Include(r => r.Supplier)
            .Include(r => r.PurchaseOrder)
            .Include(r => r.CreatedBy)
            .Include(r => r.Lines).ThenInclude(l => l.Product)
            .AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NotFoundException("Stock receipt not found.");
        return ToDto(receipt);
    }

    private void Apply(StockReceipt receipt, SaveStockReceiptRequest request, List<StockReceiptLine> lines, DateTime now)
    {
        receipt.SupplierId = request.SupplierId;
        receipt.PurchaseOrderId = request.PurchaseOrderId;
        receipt.SupplierInvoiceNo = string.IsNullOrWhiteSpace(request.SupplierInvoiceNo) ? null : request.SupplierInvoiceNo.Trim();
        receipt.ReceivedDate = request.ReceivedDate == default ? StoreTime.Today(clock) : request.ReceivedDate;
        receipt.Total = lines.Sum(l => CartCalculator.LineTotal(l.ReceivedQty, l.CostPerUnit));
        receipt.UpdatedAt = now;
    }

    private async Task<List<StockReceiptLine>> BuildLinesAsync(SaveStockReceiptRequest request, CancellationToken ct)
    {
        if (!await db.Suppliers.AnyAsync(s => s.Id == request.SupplierId, ct))
        {
            throw new BadRequestException("supplierId", "Supplier not found.");
        }

        PurchaseOrder? po = null;
        var poLines = new List<PurchaseOrderLine>();
        if (request.PurchaseOrderId is { } poId)
        {
            po = await db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(p => p.Id == poId, ct)
                ?? throw new BadRequestException("purchaseOrderId", "Purchase order not found.");
            if (po.SupplierId != request.SupplierId)
            {
                throw new BadRequestException("purchaseOrderId", $"{po.Number} is for another supplier.");
            }

            EnsureCanReceive(po);
            poLines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.PurchaseOrderId == poId).ToListAsync(ct);
        }

        var ids = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Include(p => p.Units)
            .Where(p => ids.Contains(p.Id))
            .AsSplitQuery()
            .ToDictionaryAsync(p => p.Id, ct);

        var lines = new List<StockReceiptLine>(request.Lines.Count);
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            if (!products.TryGetValue(line.ProductId, out var product))
            {
                throw new BadRequestException($"lines[{i}].productId", "Product not found.");
            }

            var unit = ProductUnits.Resolve(product, line.UnitName)
                ?? throw new BadRequestException($"lines[{i}].unitName",
                    $"{product.Name} has no unit \"{line.UnitName}\". Use {product.BaseUnit} or one of its units.");

            PurchaseOrderLine? poLine = null;
            if (line.PurchaseOrderLineId is { } poLineId)
            {
                if (po is null)
                {
                    throw new BadRequestException($"lines[{i}].purchaseOrderLineId", "Pick the purchase order before linking its lines.");
                }

                poLine = poLines.FirstOrDefault(l => l.Id == poLineId)
                    ?? throw new BadRequestException($"lines[{i}].purchaseOrderLineId", $"This line isn't on {po.Number}.");
                if (poLine.ProductId != product.Id)
                {
                    throw new BadRequestException($"lines[{i}].purchaseOrderLineId", $"That {po.Number} line is for another product.");
                }
            }

            // Default the ordered quantity to what is still open on the PO line (same pack size only).
            var ordered = line.OrderedQty;
            if (ordered == 0 && poLine is not null && poLine.QtyInBase == unit.QtyInBase)
            {
                ordered = Math.Max(poLine.OrderedQty - poLine.ReceivedQty, 0m);
            }

            lines.Add(new StockReceiptLine
            {
                Id = Guid.CreateVersion7(),
                Position = i + 1,
                ProductId = product.Id,
                PurchaseOrderLineId = poLine?.Id,
                UnitName = unit.Name,
                QtyInBase = unit.QtyInBase,
                OrderedQty = ordered,
                ReceivedQty = line.ReceivedQty,
                CostPerUnit = line.CostPerUnit,
                ExpiryDate = line.ExpiryDate,
            });
        }

        return lines;
    }
}

public sealed class SaveStockReceiptRequestValidator : AbstractValidator<SaveStockReceiptRequest>
{
    public const int MaxLines = 200;

    public SaveStockReceiptRequestValidator()
    {
        RuleFor(x => x.SupplierId).NotEmpty();
        RuleFor(x => x.SupplierInvoiceNo).MaximumLength(60);
        RuleFor(x => x.Lines).NotEmpty().WithMessage("Add at least one line.")
            .Must(l => l.Count <= MaxLines).WithMessage($"A receipt can have at most {MaxLines} lines.");
        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(l => l.ProductId).NotEmpty();
            line.RuleFor(l => l.UnitName).NotEmpty().MaximumLength(20);
            line.RuleFor(l => l.OrderedQty).InclusiveBetween(0, 999_999);
            line.RuleFor(l => l.ReceivedQty).InclusiveBetween(0, 999_999);
            line.RuleFor(l => l.CostPerUnit).InclusiveBetween(0, 9_999_999);
        });
        RuleFor(x => x.Lines)
            .Must(l => l.Any(x => x.ReceivedQty > 0)).WithMessage("Receive at least one item before posting.")
            .When(x => x.Post && x.Lines is { Count: > 0 });
    }
}
