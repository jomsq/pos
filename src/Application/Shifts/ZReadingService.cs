using Application.Common;
using Application.EServices;
using Application.Sales;
using Contracts.Common;
using Contracts.EServices;
using Contracts.Sales;
using Contracts.Shifts;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pricing;

namespace Application.Shifts;

public interface IZReadingService
{
    /// <summary>What a Z-reading would show now (not saved). Works while a shift is open.</summary>
    Task<ZReadingDto> PreviewAsync(Guid? terminalId, CancellationToken ct);

    Task<ZReadingDto> RunAsync(RunZReadingRequest request, CancellationToken ct);
    Task<PagedResult<ZReadingListItemDto>> ListAsync(Guid? terminalId, int page, int pageSize, CancellationToken ct);
    Task<ZReadingDto> GetAsync(Guid id, CancellationToken ct);

    /// <summary>The stored reading with ReprintCount + 1 (logged). Never recomputed.</summary>
    Task<ZReadingDto> ReprintAsync(Guid id, CancellationToken ct);
}

public sealed class ZReadingService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IReceiptBuilder receipts,
    TimeProvider clock,
    ILogger<ZReadingService> logger) : IZReadingService
{
    public const int MaxPageSize = 200;

    /// <summary>Lower bound of the first reading's period (before any data this system can hold).</summary>
    private static readonly DateTime BeginningOfTime = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public async Task<ZReadingDto> PreviewAsync(Guid? terminalId, CancellationToken ct)
    {
        await permissions.RequireNotDeniedAsync(PermissionKey.EndOfDay, ct);
        var terminal = await ResolveTerminalAsync(terminalId, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        var previousEnd = await PreviousEndAsync(terminal.Id, ct);
        var period = await LoadPeriodAsync(terminal.Id, previousEnd, now, ct);
        var reading = ZReadingMath.Compute(period, terminal.ZCounter, terminal.ResetCounter, terminal.AccumulatedSales, now);
        var header = await receipts.HeaderAsync(terminal, ct);
        var name = await db.Users.AsNoTracking().Where(u => u.Id == currentUser.UserId).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) ?? "";
        var eServices = await EServiceLinesAsync(terminal.Id, previousEnd, now, ct);
        return ToDto(reading, isPreview: true, terminal.Code, name, null, header, eServices);
    }

    public async Task<ZReadingDto> RunAsync(RunZReadingRequest request, CancellationToken ct)
    {
        var mode = await permissions.RequireNotDeniedAsync(PermissionKey.EndOfDay, ct);
        var resolved = await ResolveTerminalAsync(request.TerminalId, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Locks the terminal row: sales and refunds (which update it) and shift opens wait for this reading.
        await db.Database.ExecuteSqlAsync($"SELECT id FROM terminals WHERE id = {resolved.Id} FOR UPDATE", ct);
        var terminal = await db.Terminals.AsNoTracking().FirstAsync(t => t.Id == resolved.Id, ct);

        if (await db.Shifts.AnyAsync(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open, ct))
        {
            throw new ConflictException($"Close the open shift on {terminal.Code} before the end-of-day reading.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var previous = await db.ZReadings.AsNoTracking()
            .Where(z => z.TerminalId == terminal.Id)
            .OrderByDescending(z => z.ZCounter)
            .Select(z => new { z.EndAt, z.BusinessDate })
            .FirstOrDefaultAsync(ct);
        var period = await LoadPeriodAsync(terminal.Id, previous?.EndAt, now, ct);
        if (previous is not null && previous.BusinessDate == StoreTime.DateOf(now) && period.IsEmpty)
        {
            throw new ConflictException("Already run today and nothing has happened since.");
        }

        var approval = mode == PermissionMode.Allowed
            ? null
            : await permissions.AuthorizeAsync(PermissionKey.EndOfDay, request.ApprovalToken, ct);

        var reading = ZReadingMath.Compute(period, terminal.ZCounter, terminal.ResetCounter, terminal.AccumulatedSales, now);
        var header = await receipts.HeaderAsync(terminal, ct);
        reading.Id = Guid.CreateVersion7();
        reading.TerminalId = terminal.Id;
        reading.CreatedById = currentUser.UserId;
        reading.ApprovedById = approval?.ApproverId ?? currentUser.UserId;
        reading.ApprovalEventId = approval?.Id;
        reading.CreatedAt = now;
        reading.HeaderStoreName = header.StoreName;
        reading.HeaderOperatorName = header.OperatorName;
        reading.HeaderAddress = header.Address;
        reading.HeaderVatRegTin = header.VatRegTin;
        reading.HeaderMachineId = header.MachineId;
        reading.HeaderSerialNo = header.SerialNo;
        reading.HeaderPtuNo = header.PtuNo;
        reading.HeaderPosProviderName = header.PosProviderName;
        reading.HeaderAccreditationNo = header.AccreditationNo;
        reading.HeaderReceiptFooter = header.ReceiptFooter;
        foreach (var method in reading.Methods)
        {
            method.Id = Guid.CreateVersion7();
        }

        db.ZReadings.Add(reading);
        await db.SaveChangesAsync(ct);
        await db.Terminals.Where(t => t.Id == terminal.Id).ExecuteUpdateAsync(s => s
            .SetProperty(t => t.ZCounter, reading.ZCounter)
            .SetProperty(t => t.AccumulatedSales, reading.PresentAccumulatedSales), ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Z-reading {ZCounter} on {TerminalCode} ({ZReadingId}): net {Net}, accumulated {Accumulated}, by {UserId}",
            reading.ZCounter, terminal.Code, reading.Id, reading.NetAmount, reading.PresentAccumulatedSales, currentUser.UserId);
        return await LoadAsync(reading.Id, ct);
    }

    public async Task<PagedResult<ZReadingListItemDto>> ListAsync(Guid? terminalId, int page, int pageSize, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ViewReports, PermissionKey.EndOfDay], allowPin: true, ct);
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

        var query = db.ZReadings.AsNoTracking();
        var filter = currentUser.TokenTerminalId ?? terminalId;
        if (filter is { } id)
        {
            query = query.Where(z => z.TerminalId == id);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(z => z.ReportAt).ThenByDescending(z => z.ZCounter)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(z => new ZReadingListItemDto(
                z.Id, z.TerminalId, z.Terminal!.Code, z.ZCounter, z.BusinessDate, z.ReportAt, z.TransactionCount,
                z.NetAmount, z.PresentAccumulatedSales, z.CreatedBy!.DisplayName))
            .ToListAsync(ct);
        return new PagedResult<ZReadingListItemDto>(items, total, page, pageSize);
    }

    public async Task<ZReadingDto> GetAsync(Guid id, CancellationToken ct)
    {
        await EnsureCanReadAsync(id, ct);
        return await LoadAsync(id, ct);
    }

    public async Task<ZReadingDto> ReprintAsync(Guid id, CancellationToken ct)
    {
        await EnsureCanReadAsync(id, ct);
        await db.ZReadings.Where(z => z.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(z => z.ReprintCount, z => z.ReprintCount + 1), ct);
        logger.LogInformation("Z-reading reprint {ZReadingId} by {UserId}", id, currentUser.UserId);
        return await LoadAsync(id, ct);
    }

    /// <summary>The counter's own terminal, or (back office) the terminal asked for.</summary>
    private async Task<Terminal> ResolveTerminalAsync(Guid? terminalId, CancellationToken ct)
    {
        if (currentUser.TokenTerminalId is not null)
        {
            return await terminals.GetCurrentAsync(ct);
        }

        if (terminalId is { } id)
        {
            return await db.Terminals.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct)
                ?? throw new NotFoundException("Counter not found.");
        }

        if (!string.IsNullOrWhiteSpace(currentUser.TerminalKey))
        {
            return await terminals.GetCurrentAsync(ct);
        }

        throw new BadRequestException("terminalId", "Pick the counter for the end-of-day reading.");
    }

    private async Task EnsureCanReadAsync(Guid id, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ViewReports, PermissionKey.EndOfDay], allowPin: true, ct);
        var terminalId = await db.ZReadings.AsNoTracking().Where(z => z.Id == id).Select(z => (Guid?)z.TerminalId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Z-reading not found.");
        if (currentUser.TokenTerminalId is { } counter && counter != terminalId)
        {
            throw new ForbiddenException("This Z-reading belongs to another counter.");
        }
    }

    private async Task<DateTime?> PreviousEndAsync(Guid terminalId, CancellationToken ct) =>
        await db.ZReadings.AsNoTracking()
            .Where(z => z.TerminalId == terminalId)
            .OrderByDescending(z => z.ZCounter)
            .Select(z => (DateTime?)z.EndAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>Everything on the terminal with created_at after the previous Z's EndAt (or from the start) up to now.</summary>
    private async Task<ZPeriod> LoadPeriodAsync(Guid terminalId, DateTime? after, DateTime now, CancellationToken ct)
    {
        var start = after ?? BeginningOfTime;
        var sales = db.Sales.AsNoTracking().Where(s => s.TerminalId == terminalId && s.CreatedAt > start && s.CreatedAt <= now);

        var saleRows = await sales
            .Select(s => new ZSaleRow(s.Id, s.SiNumber, s.CreatedAt, s.Total, s.DiscountAmount, s.LessVat, s.VatableSales,
                s.VatAmount, s.VatExemptSales, s.ZeroRatedSales, s.DiscountKind, s.DiscountIdType))
            .ToListAsync(ct);
        var payments = await db.Payments.AsNoTracking()
            .Where(p => sales.Any(s => s.Id == p.SaleId))
            .Select(p => new ZPaymentRow(p.SaleId, p.Method, p.Amount))
            .ToListAsync(ct);
        var voided = await db.VoidedLines.AsNoTracking()
            .Where(v => sales.Any(s => s.Id == v.SaleId))
            .Select(v => v.Amount)
            .ToListAsync(ct);
        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.TerminalId == terminalId && r.CreatedAt > start && r.CreatedAt <= now)
            .Select(r => new ZRefundRow(r.Number, r.CreatedAt, r.Method, r.Total, r.VatableSales, r.VatAmount, r.VatExemptSales, r.ZeroRatedSales))
            .ToListAsync(ct);
        var paidOuts = await db.PaidOuts.AsNoTracking()
            .Where(p => p.TerminalId == terminalId && p.CreatedAt > start && p.CreatedAt <= now)
            .Select(p => new ZPaidOutRow(p.CreatedAt, p.Amount))
            .ToListAsync(ct);
        var shifts = await db.Shifts.AsNoTracking()
            .Where(s => s.TerminalId == terminalId && s.Status == ShiftStatus.Closed && s.ClosedAt > start && s.ClosedAt <= now)
            .Select(s => new ZShiftRow(s.OpenedAt, s.OpeningFloat, s.CountedCash, s.Variance))
            .ToListAsync(ct);

        return new ZPeriod(saleRows, refunds, payments, voided, paidOuts, shifts);
    }

    private async Task<ZReadingDto> LoadAsync(Guid id, CancellationToken ct)
    {
        var z = await db.ZReadings.AsNoTracking()
            .Include(x => x.Methods)
            .Include(x => x.Terminal)
            .Include(x => x.CreatedBy)
            .Include(x => x.ApprovedBy)
            .AsSplitQuery()
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Z-reading not found.");

        var header = new ReceiptHeaderDto(
            z.HeaderStoreName, z.HeaderOperatorName, z.HeaderAddress, z.HeaderVatRegTin, z.HeaderMachineId, z.HeaderSerialNo,
            z.HeaderPtuNo, z.HeaderPosProviderName, z.HeaderAccreditationNo, z.HeaderReceiptFooter);
        var previousEnd = await db.ZReadings.AsNoTracking()
            .Where(x => x.TerminalId == z.TerminalId && x.ZCounter < z.ZCounter)
            .OrderByDescending(x => x.ZCounter)
            .Select(x => (DateTime?)x.EndAt)
            .FirstOrDefaultAsync(ct);
        var eServices = await EServiceLinesAsync(z.TerminalId, previousEnd, z.EndAt, ct);
        return ToDto(z, isPreview: false, z.Terminal!.Code, z.CreatedBy?.DisplayName ?? "", z.ApprovedBy?.DisplayName, header, eServices);
    }

    /// <summary>E-services in the reading's period, one line per type. Information only: not part of gross or net.</summary>
    private async Task<IReadOnlyList<EServiceSummaryLineDto>> EServiceLinesAsync(Guid terminalId, DateTime? after, DateTime end, CancellationToken ct)
    {
        var start = after ?? BeginningOfTime;
        var rows = await db.EServiceTransactions.AsNoTracking()
            .Where(e => e.TerminalId == terminalId && e.CreatedAt > start && e.CreatedAt <= end)
            .Select(e => new EServiceRow(e.Type, e.Amount, e.Fee, e.Margin, e.DrawerDelta))
            .ToListAsync(ct);
        return EServiceService.Summarize(rows);
    }

    private static string? Number(long? n) => n is { } v ? CashMath.FormatSiNo(v) : null;

    private static IReadOnlyList<PaymentSummaryDto> Summaries(ZReading z, ZMethodKind kind) =>
        Enum.GetValues<PaymentMethod>()
            .Select(m => z.Methods.FirstOrDefault(x => x.Kind == kind && x.Method == m) is { } row
                ? new PaymentSummaryDto(m, row.Count, row.Amount)
                : new PaymentSummaryDto(m, 0, 0m))
            .ToList();

    private static ZReadingDto ToDto(
        ZReading z, bool isPreview, string terminalCode, string createdByName, string? approvedByName, ReceiptHeaderDto header,
        IReadOnlyList<EServiceSummaryLineDto> eServices) => new(
        Id: z.Id,
        IsPreview: isPreview,
        TerminalId: z.TerminalId,
        TerminalCode: terminalCode,
        ZCounter: z.ZCounter,
        ResetCounter: z.ResetCounter,
        BusinessDate: z.BusinessDate,
        ReportAt: z.ReportAt,
        StartAt: z.StartAt,
        EndAt: z.EndAt,
        BeginSiNo: Number(z.BeginSiNo),
        EndSiNo: Number(z.EndSiNo),
        BeginReturnNo: Number(z.BeginReturnNo),
        EndReturnNo: Number(z.EndReturnNo),
        TransactionCount: z.TransactionCount,
        ReturnCount: z.ReturnCount,
        ShiftCount: z.ShiftCount,
        PreviousAccumulatedSales: z.PreviousAccumulatedSales,
        SalesForTheDay: z.SalesForTheDay,
        PresentAccumulatedSales: z.PresentAccumulatedSales,
        VatableSales: z.VatableSales,
        VatAmount: z.VatAmount,
        VatExemptSales: z.VatExemptSales,
        ZeroRatedSales: z.ZeroRatedSales,
        GrossAmount: z.GrossAmount,
        LessDiscount: z.LessDiscount,
        LessReturn: z.LessReturn,
        LessVatAdjustment: z.LessVatAdjustment,
        NetAmount: z.NetAmount,
        SeniorDiscount: z.SeniorDiscount,
        PwdDiscount: z.PwdDiscount,
        ScPwdUnspecifiedDiscount: z.ScPwdUnspecifiedDiscount,
        OtherDiscount: z.OtherDiscount,
        SeniorCount: z.SeniorCount,
        PwdCount: z.PwdCount,
        SeniorVatExemption: z.SeniorVatExemption,
        PwdVatExemption: z.PwdVatExemption,
        ScPwdUnspecifiedVatExemption: z.ScPwdUnspecifiedVatExemption,
        VatOnReturns: z.VatOnReturns,
        VoidedLineCount: z.VoidedLineCount,
        VoidedLineTotal: z.VoidedLineTotal,
        Payments: Summaries(z, ZMethodKind.Payment),
        Refunds: Summaries(z, ZMethodKind.Refund),
        OpeningFund: z.OpeningFund,
        PaidOuts: z.PaidOuts,
        CashInDrawer: z.CashInDrawer,
        ShortOver: z.ShortOver,
        CreatedByName: createdByName,
        ApprovedByName: approvedByName,
        ReprintCount: z.ReprintCount,
        Header: header,
        EServices: eServices);
}
