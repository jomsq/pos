using System.Globalization;
using Application.Common;
using Application.Shifts;
using Contracts.Common;
using Contracts.EServices;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.EServices;

public interface IEServiceService
{
    /// <summary>Records the e-service, or returns the existing one when the id was already used (Created = false).</summary>
    Task<(EServiceDto EService, bool Created)> CreateAsync(CreateEServiceRequest request, CancellationToken ct);

    /// <summary>Newest first. A counter sees its own; the back office needs ViewReports.</summary>
    Task<PagedResult<EServiceDto>> ListAsync(EServiceQuery query, CancellationToken ct);

    /// <summary>The counter's current shift: wallets, drawer cash, lines per type, count and income.</summary>
    Task<EServiceTodayDto> TodayAsync(CancellationToken ct);
}

public sealed class EServiceService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICurrentUser currentUser,
    IPermissionService permissions,
    TimeProvider clock,
    ILogger<EServiceService> logger) : IEServiceService
{
    public const int MaxPageSize = 200;

    /// <summary>How far the counter's totals may be from the server's.</summary>
    public const decimal Tolerance = 0.01m;

    public const string DuplicateReference = "That reference no. was already used.";

    public async Task<(EServiceDto EService, bool Created)> CreateAsync(CreateEServiceRequest request, CancellationToken ct)
    {
        if (await db.EServiceTransactions.AnyAsync(e => e.Id == request.Id, ct))
        {
            return (await LoadAsync(request.Id, ct), false);
        }

        await permissions.RequireNotDeniedAsync(PermissionKey.EServices, ct);
        var terminal = await terminals.GetCurrentAsync(ct);
        var settings = await EServiceSettingsStore.GetAsync(db, ct);
        var draft = await ValidateAsync(request, ct);
        var figures = EServiceMath.Calculate(
            request.Type, draft.Amount, settings.CashInOutFeePer500, settings.LoadMargin, request.FeeMode, draft.BillerFee);

        if (Math.Abs(request.ExpectedCollect - figures.Collect) > Tolerance || Math.Abs(request.ExpectedGive - figures.Give) > Tolerance)
        {
            throw new ConflictException(
                $"The totals changed: collect {EServiceRules.Peso(figures.Collect)}, give {EServiceRules.Peso(figures.Give)}. Check and record again.");
        }

        if (draft.ReferenceNo is { } reference
            && await db.EServiceTransactions.AnyAsync(e => e.Type == request.Type && e.ReferenceNo == reference, ct))
        {
            throw new ConflictException(DuplicateReference);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Lock order: shift (FOR SHARE, so a close waits or this is rejected), the drawer, then the wallet.
        var shift = await db.OpenShiftForShareAsync(terminal.Id, ct)
            ?? throw new ConflictException($"Open a shift on {terminal.Code} before recording e-services.");
        if (figures.DrawerDelta < 0)
        {
            // Serialized with paid-outs and other cash outs of the shift, so two can't both pass the drawer check.
            await db.LockPaidOutsAsync(shift.Id, ct);
        }

        var wallet = await db.LockWalletAsync(figures.Wallet, ct)
            ?? throw new ConflictException($"The {EServiceRules.DefaultWalletName(figures.Wallet)} is not set up.");
        if (await db.EServiceTransactions.AnyAsync(e => e.Id == request.Id, ct))
        {
            await tx.RollbackAsync(ct);
            return (await LoadAsync(request.Id, ct), false);
        }

        var balanceAfter = wallet.Balance + figures.WalletDelta;
        if (balanceAfter < 0)
        {
            throw new ConflictException($"Not enough {EServiceRules.BalanceName(wallet.Kind)} balance ({EServiceRules.Peso(wallet.Balance)}).");
        }

        if (figures.DrawerDelta < 0)
        {
            var drawer = await db.ExpectedCashAsync(shift, ct);
            if (drawer + figures.DrawerDelta < 0)
            {
                throw new ConflictException($"Not enough cash in drawer ({EServiceRules.Peso(drawer)}).");
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var entity = new EServiceTransaction
        {
            Id = request.Id,
            Type = request.Type,
            ShiftId = shift.Id,
            TerminalId = terminal.Id,
            CashierId = currentUser.UserId,
            Amount = draft.Amount,
            Fee = figures.Fee,
            Margin = figures.Margin,
            Collect = figures.Collect,
            Give = figures.Give,
            DrawerDelta = figures.DrawerDelta,
            Wallet = figures.Wallet,
            WalletDelta = figures.WalletDelta,
            WalletBalanceAfter = balanceAfter,
            CustomerNumber = draft.CustomerNumber,
            CustomerName = Clean(request.CustomerName),
            FeeMode = request.Type == EServiceType.CashOut ? request.FeeMode : null,
            Network = draft.Network,
            LoadPromoId = draft.LoadPromoId,
            ProductLabel = draft.ProductLabel,
            BillerId = draft.BillerId,
            BillerName = draft.BillerName,
            AccountNo = draft.AccountNo,
            AccountName = draft.AccountName,
            DueDate = request.Type == EServiceType.Bills ? request.DueDate : null,
            ReferenceNo = draft.ReferenceNo,
            CreatedAt = now,
        };
        wallet.Balance = balanceAfter;
        wallet.UpdatedAt = now;
        db.EServiceTransactions.Add(entity);
        db.WalletMovements.Add(new WalletMovement
        {
            Id = Guid.CreateVersion7(),
            WalletId = wallet.Id,
            Kind = wallet.Kind,
            Type = WalletMovementType.Transaction,
            Delta = figures.WalletDelta,
            BalanceAfter = balanceAfter,
            Note = MovementNote(entity),
            RefNo = draft.ReferenceNo,
            EServiceTransactionId = entity.Id,
            ById = currentUser.UserId,
            CreatedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            // A concurrent request with the same id (a retry) or the same reference won the race.
            await tx.RollbackAsync(CancellationToken.None);
            if (await db.EServiceTransactions.AnyAsync(e => e.Id == request.Id, ct))
            {
                return (await LoadAsync(request.Id, ct), false);
            }

            throw new ConflictException(DuplicateReference);
        }

        logger.LogInformation("E-service {EServiceId} {Type} of {Amount} on {TerminalCode} shift {ShiftId}: drawer {DrawerDelta}, {Wallet} {WalletDelta}",
            entity.Id, entity.Type, entity.Amount, terminal.Code, shift.Id, entity.DrawerDelta, entity.Wallet, entity.WalletDelta);
        return (await LoadAsync(entity.Id, ct), true);
    }

    public async Task<PagedResult<EServiceDto>> ListAsync(EServiceQuery q, CancellationToken ct)
    {
        var scope = await permissions.CounterOrReportsAsync(currentUser, PermissionKey.EServices, ct);
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, MaxPageSize);
        if (q.From is { } f && q.To is { } t && f > t)
        {
            throw new BadRequestException("from", "The start date must be on or before the end date.");
        }

        var query = db.EServiceTransactions.AsNoTracking();
        if (scope is { } terminalId)
        {
            query = query.Where(e => e.TerminalId == terminalId);
        }

        if (q.From is { } from)
        {
            var start = StoreTime.StartOfDayUtc(from);
            query = query.Where(e => e.CreatedAt >= start);
        }

        if (q.To is { } to)
        {
            var end = StoreTime.StartOfDayUtc(to.AddDays(1));
            query = query.Where(e => e.CreatedAt < end);
        }

        if (q.Type is { } type)
        {
            query = query.Where(e => e.Type == type);
        }

        if (q.ShiftId is { } shiftId)
        {
            query = query.Where(e => e.ShiftId == shiftId);
        }

        var total = await query.CountAsync(ct);
        var items = await Project(query.OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(ct);
        return new PagedResult<EServiceDto>(items, total, page, pageSize);
    }

    public async Task<EServiceTodayDto> TodayAsync(CancellationToken ct)
    {
        await permissions.RequireNotDeniedAsync(PermissionKey.EServices, ct);
        var terminal = await terminals.GetCurrentAsync(ct);
        var settings = await EServiceSettingsStore.GetAsync(db, ct);
        var wallets = (await db.Wallets.AsNoTracking().ToListAsync(ct))
            .OrderBy(w => w.Kind).Select(w => EServiceRules.ToDto(w, settings)).ToList();

        var shift = await db.Shifts.AsNoTracking().FirstOrDefaultAsync(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open, ct);
        if (shift is null)
        {
            return new EServiceTodayDto(wallets, 0m, Summarize([]), 0, 0m);
        }

        var rows = await db.EServiceTransactions.AsNoTracking()
            .Where(e => e.ShiftId == shift.Id)
            .Select(e => new EServiceRow(e.Type, e.Amount, e.Fee, e.Margin, e.DrawerDelta))
            .ToListAsync(ct);
        var drawer = await db.ExpectedCashAsync(shift, ct);
        return new EServiceTodayDto(wallets, drawer, Summarize(rows), rows.Count, rows.Sum(r => r.Fee + r.Margin));
    }

    /// <summary>One line per type (all four, zeros included).</summary>
    public static IReadOnlyList<EServiceSummaryLineDto> Summarize(IReadOnlyList<EServiceRow> rows) =>
        Enum.GetValues<EServiceType>()
            .Select(t =>
            {
                var of = rows.Where(r => r.Type == t).ToList();
                return new EServiceSummaryLineDto(t, of.Count, of.Sum(r => r.Amount), of.Sum(r => r.Fee), of.Sum(r => r.Margin), of.Sum(r => r.DrawerDelta));
            })
            .ToList();

    private sealed record Draft(
        decimal Amount,
        string? CustomerNumber,
        MobileNetwork? Network,
        Guid? LoadPromoId,
        string? ProductLabel,
        Guid? BillerId,
        string? BillerName,
        decimal BillerFee,
        string? AccountNo,
        string? AccountName,
        string? ReferenceNo);

    /// <summary>The required fields per type (400 with the field key) and the values that will be stored.</summary>
    private async Task<Draft> ValidateAsync(CreateEServiceRequest r, CancellationToken ct)
    {
        if (!Enum.IsDefined(r.Type))
        {
            throw new BadRequestException("type", "Pick cash in, cash out, load or bills.");
        }

        var reference = Clean(r.ReferenceNo);
        switch (r.Type)
        {
            case EServiceType.CashIn:
            case EServiceType.CashOut:
                {
                    var number = RequireMobile(r.CustomerNumber, "Enter the customer's 11-digit GCash number (09…).");
                    if (reference is null)
                    {
                        throw new BadRequestException("referenceNo", "Enter the GCash reference no.");
                    }

                    if (!Enum.IsDefined(r.FeeMode))
                    {
                        throw new BadRequestException("feeMode", "Pick how the fee is paid.");
                    }

                    return new Draft(r.Amount, number, null, null, null, null, null, 0m, null, null, reference);
                }

            case EServiceType.Load:
                {
                    var number = RequireMobile(r.CustomerNumber, "Enter the 11-digit mobile number (09…).");
                    var network = r.Network ?? EServiceMath.NetworkFromNumber(number)
                        ?? throw new BadRequestException("network", "Pick the network for this number.");
                    decimal amount;
                    string label;
                    if (r.LoadPromoId is { } promoId)
                    {
                        var promo = await db.LoadPromos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == promoId && p.IsActive, ct)
                            ?? throw new BadRequestException("loadPromoId", "That promo is not available.");
                        amount = promo.Price;
                        label = string.IsNullOrWhiteSpace(promo.Validity) ? promo.Label : $"{promo.Label}, {promo.Validity}";
                    }
                    else
                    {
                        if (!EServiceMath.RegularLoadAmounts.Contains(r.Amount))
                        {
                            throw new BadRequestException("amount",
                                "Pick a regular load amount (" + string.Join(", ", EServiceMath.RegularLoadAmounts.Select(a => a.ToString("0", CultureInfo.InvariantCulture))) + ") or a promo.");
                        }

                        amount = r.Amount;
                        label = $"Regular {EServiceRules.Peso(amount)}";
                    }

                    return new Draft(amount, number, network, r.LoadPromoId, label, null, null, 0m, null, null, reference);
                }

            default:
                {
                    if (r.BillerId is not { } billerId)
                    {
                        throw new BadRequestException("billerId", "Pick the biller.");
                    }

                    var biller = await db.Billers.AsNoTracking().FirstOrDefaultAsync(b => b.Id == billerId && b.IsActive, ct)
                        ?? throw new BadRequestException("billerId", "That biller is not available.");
                    var accountNo = Clean(r.AccountNo) ?? throw new BadRequestException("accountNo", $"Enter the {biller.AccountLabel}.");
                    var accountName = Clean(r.AccountName) ?? throw new BadRequestException("accountName", "Enter the account name.");
                    if (reference is null)
                    {
                        throw new BadRequestException("referenceNo", "Enter the payment reference no.");
                    }

                    return new Draft(r.Amount, null, null, null, null, biller.Id, biller.Name, biller.Fee, accountNo, accountName, reference);
                }
        }
    }

    private static string RequireMobile(string? number, string message) =>
        EServiceRules.NormalizeMobile(number) ?? throw new BadRequestException("customerNumber", message);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string MovementNote(EServiceTransaction e) => e.Type switch
    {
        EServiceType.CashIn => $"Cash in {e.CustomerNumber}",
        EServiceType.CashOut => $"Cash out {e.CustomerNumber}",
        EServiceType.Load => $"Load {e.CustomerNumber}",
        _ => $"Bills {e.BillerName} {e.AccountNo}",
    };

    private async Task<EServiceDto> LoadAsync(Guid id, CancellationToken ct) =>
        await Project(db.EServiceTransactions.AsNoTracking().Where(e => e.Id == id)).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("E-service not found.");

    private static IQueryable<EServiceDto> Project(IQueryable<EServiceTransaction> query) =>
        query.Select(e => new EServiceDto(
            e.Id, e.Type, e.CreatedAt, e.ShiftId, e.Terminal!.Code, e.Cashier!.DisplayName,
            e.Amount, e.Fee, e.Margin, e.Collect, e.Give, e.DrawerDelta, e.Wallet, e.WalletDelta, e.WalletBalanceAfter,
            e.CustomerNumber, e.CustomerName, e.FeeMode, e.Network, e.ProductLabel, e.BillerName, e.AccountNo, e.AccountName,
            e.DueDate, e.ReferenceNo));
}

public sealed record EServiceRow(EServiceType Type, decimal Amount, decimal Fee, decimal Margin, decimal DrawerDelta);
