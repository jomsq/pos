using Application.Approvals;
using Application.Catalog;
using Application.Common;
using Application.Inventory;
using Application.Shifts;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.Sales;

public interface ISaleService
{
    /// <summary>Creates the sale, or returns the existing receipt when the id was already used (Created = false).</summary>
    Task<(ReceiptDto Receipt, bool Created)> CreateAsync(CreateSaleRequest request, CancellationToken ct);

    Task<ReceiptDto> GetReceiptAsync(Guid id, CancellationToken ct);
    Task<ReceiptDto?> GetLastAsync(CancellationToken ct);
    Task<ReceiptDto> ReprintAsync(Guid id, CancellationToken ct);
}

public sealed class SaleService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IApprovalService approvals,
    IOfflineApprovals offlineApprovals,
    IReceiptBuilder receipts,
    IStockLedger ledger,
    TimeProvider clock,
    ILogger<SaleService> logger) : ISaleService
{
    /// <summary>Largest allowed difference between the counter's total and the server's.</summary>
    public const decimal TotalTolerance = 0.01m;

    public async Task<(ReceiptDto Receipt, bool Created)> CreateAsync(CreateSaleRequest request, CancellationToken ct)
    {
        if (await db.Sales.AnyAsync(s => s.Id == request.Id, ct))
        {
            return (await receipts.BuildAsync(request.Id, ct), false);
        }

        var terminal = await terminals.GetCurrentAsync(ct);
        await permissions.AuthorizeAsync(PermissionKey.Sell, null, ct);

        // An offline-capable counter that reports its own SI number is the authority for its gap-free sequence;
        // every other terminal keeps the server-allocated path exactly.
        var owned = terminal.OwnsSequence && request.SiNumber is not null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        long siNumber;
        if (owned)
        {
            siNumber = await AllocateOwnedSiNumberAsync(terminal, request.SiNumber!.Value, ct);
        }
        else
        {
            // Locks the terminal row until commit: SI numbers stay gap-free and concurrent retries serialize here.
            siNumber = (await db.Database
                .SqlQuery<long>($"UPDATE terminals SET si_counter = si_counter + 1 WHERE id = {terminal.Id} RETURNING si_counter AS \"Value\"")
                .ToListAsync(ct)).Single();
        }

        if (await db.Sales.AnyAsync(s => s.Id == request.Id, ct))
        {
            await tx.RollbackAsync(ct);
            return (await receipts.BuildAsync(request.Id, ct), false);
        }

        // Owned-sequence sales bind to the shift the terminal reported (by number); others bind to the open shift.
        // FOR SHARE: a shift close waits for this sale, or this sale sees the shift closed and is rejected.
        var shift = owned && request.ShiftNumber is { } shiftNumber
            ? await db.ShiftByNumberForShareAsync(terminal.Id, shiftNumber, ct)
              ?? throw new ConflictException($"Shift {shiftNumber} was not found on {terminal.Code}.")
            : await db.OpenShiftForShareAsync(terminal.Id, ct)
              ?? throw new ConflictException($"Open a shift on {terminal.Code} before selling.");

        var settings = await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).FirstAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;

        if (request.CustomerId is { } customerId && !await db.Customers.AnyAsync(c => c.Id == customerId, ct))
        {
            throw new BadRequestException("customerId", "Customer not found.");
        }

        var lines = await PriceLinesAsync(request, ct);
        var (discount, discountRate, discountApprovalId) = await ResolveDiscountAsync(request.Discount, settings, owned, terminal.Id, ct);

        var totals = CartCalculator.Calculate(
            lines.Select(l => l.Input).ToList(),
            discount,
            new PricingRates(settings.VatRate, settings.ScPwdRate, settings.BnpcRate));

        if (Math.Abs(totals.Total - request.ExpectedTotal) > TotalTolerance)
        {
            // An offline sale is authoritative for the price the customer already paid: record it and log the drift
            // for the owner to review, but never reject it. Online terminals must still refresh and retry.
            if (!owned)
            {
                throw new ConflictException(
                    $"The total changed: the server computed {totals.Total:0.00} but the counter showed {request.ExpectedTotal:0.00}. Refresh prices and try again.");
            }

            logger.LogWarning(
                "Offline sale {SaleId} SI {SiNo} on {TerminalCode}: total mismatch, server {ServerTotal:0.00} vs counter {CounterTotal:0.00}",
                request.Id, CashMath.FormatSiNo(siNumber), terminal.Code, totals.Total, request.ExpectedTotal);
        }

        var (payments, change) = PaymentAllocator.Allocate(request.Payments, totals.Total);
        await EnsureReferencesUnusedAsync(payments, ct);

        var sale = new Sale
        {
            Id = request.Id,
            SiNumber = siNumber,
            ShiftId = shift.Id,
            TerminalId = terminal.Id,
            CashierId = currentUser.UserId,
            CustomerId = request.CustomerId,
            CustomerType = request.CustomerType,
            DiscountKind = discount.Kind,
            DiscountRate = discountRate,
            DiscountIdNumber = request.Discount is { Kind: DiscountKind.ScPwd or DiscountKind.Bnpc } d1 ? d1.IdNumber?.Trim() : null,
            DiscountIdName = request.Discount is { Kind: DiscountKind.ScPwd or DiscountKind.Bnpc } d2 ? d2.IdName?.Trim() : null,
            DiscountApprovalEventId = discountApprovalId,
            DiscountIdType = request.Discount is { Kind: DiscountKind.ScPwd or DiscountKind.Bnpc } d3 ? d3.IdType : null,
            VatRate = settings.VatRate,
            UnitCount = totals.UnitCount,
            LineCount = totals.LineCount,
            RetailGross = totals.RetailGross,
            TierSavings = totals.TierSavings,
            LessVat = totals.LessVat,
            DiscountAmount = totals.DiscountAmount,
            VatableSales = totals.VatableSales,
            VatAmount = totals.VatAmount,
            VatExemptSales = totals.VatExemptSales,
            ZeroRatedSales = totals.ZeroRatedSales,
            Total = totals.Total,
            CustomerSavings = totals.CustomerSavings,
            Change = change,
            CreatedAt = owned && request.ClientCreatedAt is { } clientTime ? AsUtc(clientTime) : now,
            Lines = lines.Select((l, i) => l.ToEntity(i + 1)).ToList(),
            Payments = payments.Select(p => new Payment
            {
                Id = Guid.CreateVersion7(),
                Method = p.Method,
                Amount = p.Amount,
                Tendered = p.Tendered,
                Change = p.Change,
                ReferenceNo = p.ReferenceNo,
                ApprovalCode = p.ApprovalCode,
                CardLast4 = p.CardLast4,
            }).ToList(),
            VoidedLines = await RecordVoidsAsync(request.VoidedLines, owned, terminal.Id, ct),
        };

        db.Sales.Add(sale);
        var stockRef = new StockRef("sale", sale.Id, DocumentRefs.Sale(siNumber), currentUser.UserId, now);

        // Products in id order so concurrent sales and receipts lock rows in the same order.
        foreach (var group in lines.GroupBy(l => l.Product.Id).OrderBy(g => g.Key))
        {
            var qty = group.Sum(l => l.Input.Qty);

            // Stock may go negative: a sale is never blocked by the stock count.
            await ledger.ChangeAsync(group.Key, -qty, StockMovementType.Sale, stockRef, ct);

            // Expiry-tracked stock also leaves its lots first-expiry-first-out, skipping lots that have already
            // expired while good stock is left (expired stock should be off the shelf). Lots never go below zero;
            // anything they don't cover is untracked stock, so this never blocks the sale either.
            if (group.First().Product.TrackExpiry)
            {
                await ledger.TakeFromLotsAsync(group.Key, qty, now, StoreTime.Today(clock), ct);
            }
        }

        await db.SaveChangesAsync(ct);

        var approvalIds = sale.VoidedLines.Select(v => v.ApprovalEventId).Append(discountApprovalId)
            .OfType<Guid>().ToList();
        if (approvalIds.Count > 0)
        {
            await db.ApprovalEvents.Where(e => approvalIds.Contains(e.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.SaleId, sale.Id), ct);
        }

        await tx.CommitAsync(ct);

        logger.LogInformation("Sale {SaleId} SI {SiNo} on {TerminalCode}: {Total}",
            sale.Id, CashMath.FormatSiNo(siNumber), terminal.Code, sale.Total);

        return (await receipts.BuildAsync(sale.Id, ct), true);
    }

    /// <summary>
    /// Validates and records a terminal-assigned SI number for an owned-sequence sale. Locks the terminal row so the
    /// high-water mark advances gap-free. Rejects a clash or a gap with a 409, which the batch surfaces as Rejected.
    /// </summary>
    private async Task<long> AllocateOwnedSiNumberAsync(Terminal terminal, long siNumber, CancellationToken ct)
    {
        // Locks the terminal row until commit and reads the current high-water mark.
        var current = (await db.Database
            .SqlQuery<long>($"SELECT si_counter AS \"Value\" FROM terminals WHERE id = {terminal.Id} FOR UPDATE")
            .ToListAsync(ct)).Single();

        if (await db.Sales.AnyAsync(s => s.TerminalId == terminal.Id && s.SiNumber == siNumber, ct))
        {
            throw new ConflictException("SI number already used.");
        }

        if (siNumber != current + 1)
        {
            throw new ConflictException($"SI number out of sequence; expected {current + 1}.");
        }

        await db.Database.ExecuteSqlAsync($"UPDATE terminals SET si_counter = {siNumber} WHERE id = {terminal.Id}", ct);
        return siNumber;
    }

    private static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        _ => value.ToUniversalTime(),
    };

    public Task<ReceiptDto> GetReceiptAsync(Guid id, CancellationToken ct) => receipts.BuildAsync(id, ct);

    public async Task<ReceiptDto?> GetLastAsync(CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        var id = await db.Sales.AsNoTracking()
            .Where(s => s.TerminalId == terminal.Id)
            .OrderByDescending(s => s.SiNumber)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);

        return id is null ? null : await receipts.BuildAsync(id.Value, ct);
    }

    public async Task<ReceiptDto> ReprintAsync(Guid id, CancellationToken ct)
    {
        var updated = await db.Sales.Where(s => s.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReprintCount, x => x.ReprintCount + 1), ct);
        if (updated == 0)
        {
            throw new NotFoundException("Sale not found.");
        }

        logger.LogInformation("Receipt reprint for sale {SaleId} by {UserId}", id, currentUser.UserId);
        return await receipts.BuildAsync(id, ct);
    }

    private sealed record PricedLine(Product Product, CartLineInput Input, TierResult Tier)
    {
        public SaleLine ToEntity(int lineNo) => new()
        {
            Id = Guid.CreateVersion7(),
            LineNo = lineNo,
            ProductId = Product.Id,
            NameSnapshot = Product.Name,
            Unit = Product.BaseUnit,
            Qty = Input.Qty,
            RetailPrice = Input.RetailPrice,
            UnitPrice = Input.UnitPrice,
            TierName = Tier.Tier?.Name,
            TierSource = Tier.Source,
            LineTotal = CartCalculator.LineTotal(Input.Qty, Input.UnitPrice),
            ScPwdEligible = Input.ScPwdEligible,
            BasicNecessity = Input.BasicNecessity,
            VatExempt = Input.VatExempt,
            UnitCost = Product.CostPrice,
        };
    }

    private async Task<List<PricedLine>> PriceLinesAsync(CreateSaleRequest request, CancellationToken ct)
    {
        if (request.Lines.Count == 0)
        {
            throw new BadRequestException("lines", "A sale needs at least one line.");
        }

        if (request.Lines.Any(l => l.TierOverride is not null))
        {
            await permissions.AuthorizeAsync(PermissionKey.OverrideTier, null, ct);
        }

        var ids = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Include(p => p.Tiers)
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        var result = new List<PricedLine>(request.Lines.Count);
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            if (!products.TryGetValue(line.ProductId, out var product) || !product.IsActive)
            {
                throw new BadRequestException($"lines[{i}].productId", "Product not found or inactive.");
            }

            if (line.Qty <= 0)
            {
                throw new BadRequestException($"lines[{i}].qty", "Quantity must be positive.");
            }

            var tiers = product.Tiers.Select(ProductService.ToTierDto).ToList();
            if (line.TierOverride is { } over
                && !string.Equals(over, TierResolver.RetailOverride, StringComparison.OrdinalIgnoreCase)
                && !tiers.Any(t => string.Equals(t.Name, over, StringComparison.OrdinalIgnoreCase)))
            {
                throw new BadRequestException($"lines[{i}].tierOverride", $"{product.Name} has no tier named \"{over}\".");
            }

            var tier = TierResolver.Resolve(product.RetailPrice, tiers, line.Qty, request.CustomerType, line.TierOverride);
            var input = new CartLineInput(line.Qty, product.RetailPrice, tier.UnitPrice, product.ScPwdEligible, product.BasicNecessity, product.VatExempt);
            result.Add(new PricedLine(product, input, tier));
        }

        return result;
    }

    private async Task<(DiscountInput Discount, decimal Rate, Guid? ApprovalId)> ResolveDiscountAsync(
        DiscountRequest? request, StoreSettings settings, bool owned, Guid terminalId, CancellationToken ct)
    {
        if (request is null || request.Kind == DiscountKind.None)
        {
            return (DiscountInput.None, 0m, null);
        }

        if (request.Kind is DiscountKind.ScPwd or DiscountKind.Bnpc)
        {
            if (string.IsNullOrWhiteSpace(request.IdNumber) || string.IsNullOrWhiteSpace(request.IdName))
            {
                throw new BadRequestException("discount.idNumber", "SC/PWD discounts need the ID number and the name on the ID.");
            }

            // SC/PWD is granted to cashiers by default; an offline sale carries no live token, so skip the token check.
            var approval = owned ? null : await permissions.AuthorizeAsync(PermissionKey.ScPwdDiscount, request.ApprovalToken, ct);
            var rate = request.Kind == DiscountKind.ScPwd ? settings.ScPwdRate : settings.BnpcRate;
            return (new DiscountInput(request.Kind), rate, approval?.Id);
        }

        // Manual discount.
        var manualRate = request.ManualRate ?? 0m;
        if (manualRate <= 0 || manualRate > 1)
        {
            throw new BadRequestException("discount.manualRate", "Enter a discount rate between 0 and 100%.");
        }

        var cap = settings.ManagerManualDiscountMax;
        Guid? approvalId = null;
        var unlimited = currentUser.Role == UserRole.Owner;

        if (!unlimited)
        {
            var mode = await permissions.GetModeAsync(currentUser.Role, PermissionKey.ManualDiscount, ct);
            if (mode == PermissionMode.Denied)
            {
                throw new ForbiddenException("Your role is not allowed to give a manual discount.");
            }

            // Offline: the approval was captured against the cached PIN hash and travels as an approver id.
            if (owned && request.OfflineApproverId is { } offlineApprover)
            {
                approvalId = await offlineApprovals.RecordAsync(
                    offlineApprover, ApprovalAction.ManualDiscount, PermissionKey.ManualDiscount, manualRate, terminalId, ct);
                unlimited = await offlineApprovals.RoleOfAsync(offlineApprover, ct) == UserRole.Owner;
            }
            else
            {
                var needsToken = mode == PermissionMode.Pin
                                 || (mode == PermissionMode.Allowed && manualRate > cap && !string.IsNullOrWhiteSpace(request.ApprovalToken));
                if (needsToken)
                {
                    var approval = await approvals.ConsumeAsync(request.ApprovalToken, ApprovalAction.ManualDiscount, ct);
                    approvalId = approval.Id;
                    unlimited = approval.Approver?.Role == UserRole.Owner;
                }
            }
        }

        if (!unlimited && manualRate > cap)
        {
            throw new ForbiddenException($"A manual discount above {cap:P0} needs the owner's approval.");
        }

        return (new DiscountInput(DiscountKind.Manual, manualRate), manualRate, approvalId);
    }

    private async Task<List<VoidedLine>> RecordVoidsAsync(
        IReadOnlyList<VoidedLineRequest>? voids, bool owned, Guid terminalId, CancellationToken ct)
    {
        var result = new List<VoidedLine>();
        if (voids is null || voids.Count == 0)
        {
            return result;
        }

        var mode = await permissions.GetModeAsync(currentUser.Role, PermissionKey.VoidLine, ct);
        if (mode == PermissionMode.Denied)
        {
            throw new ForbiddenException("Your role is not allowed to void lines.");
        }

        var ids = voids.Select(v => v.ProductId).Distinct().ToList();
        var names = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        foreach (var v in voids)
        {
            Guid? approvalId = null;
            if (owned && v.OfflineApproverId is { } offlineApprover)
            {
                approvalId = await offlineApprovals.RecordAsync(
                    offlineApprover, ApprovalAction.VoidLine, PermissionKey.VoidLine, v.Amount, terminalId, ct);
            }
            else if (mode == PermissionMode.Pin)
            {
                approvalId = (await approvals.ConsumeAsync(v.ApprovalToken, ApprovalAction.VoidLine, ct)).Id;
            }

            result.Add(new VoidedLine
            {
                Id = Guid.CreateVersion7(),
                ProductId = v.ProductId,
                NameSnapshot = names.GetValueOrDefault(v.ProductId, ""),
                Qty = v.Qty,
                Amount = v.Amount,
                Reason = v.Reason.Trim(),
                ApprovalEventId = approvalId,
            });
        }

        return result;
    }

    private async Task EnsureReferencesUnusedAsync(IReadOnlyList<AllocatedPayment> payments, CancellationToken ct)
    {
        foreach (var p in payments.Where(p => p.ReferenceNo is not null && p.Method is PaymentMethod.GCash or PaymentMethod.Maya))
        {
            if (await db.Payments.AnyAsync(x => x.Method == p.Method && x.ReferenceNo == p.ReferenceNo, ct))
            {
                throw new ConflictException($"{p.Method} reference {p.ReferenceNo} was already used on another sale.");
            }
        }
    }
}
