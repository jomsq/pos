using Application.Common;
using Contracts.Common;
using Contracts.Shifts;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Application.Shifts;

public interface IPaidOutService
{
    /// <summary>Records the paid-out, or returns the existing one when the id was already used (Created = false).</summary>
    Task<(PaidOutDto PaidOut, bool Created)> CreateAsync(CreatePaidOutRequest request, CancellationToken ct);

    /// <summary>Paid-outs of a shift, oldest first. No shift id = the caller's open shift (empty when none).</summary>
    Task<IReadOnlyList<PaidOutDto>> ListAsync(Guid? shiftId, CancellationToken ct);
}

public sealed class PaidOutService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICurrentUser currentUser,
    IPermissionService permissions,
    TimeProvider clock,
    ILogger<PaidOutService> logger) : IPaidOutService
{
    public async Task<(PaidOutDto PaidOut, bool Created)> CreateAsync(CreatePaidOutRequest request, CancellationToken ct)
    {
        if (await db.PaidOuts.AnyAsync(p => p.Id == request.Id, ct))
        {
            return (await LoadAsync(request.Id, ct), false);
        }

        var terminal = await terminals.GetCurrentAsync(ct);
        var mode = await permissions.RequireNotDeniedAsync(PermissionKey.PaidOut, ct);
        var description = request.Description?.Trim() ?? "";
        if (description.Length is < 2 or > 120)
        {
            throw new BadRequestException("description", "Describe the expense (2 to 120 characters).");
        }

        if (request.Amount <= 0)
        {
            throw new BadRequestException("amount", "Enter an amount above zero.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var shift = await db.OpenShiftForShareAsync(terminal.Id, ct)
            ?? throw new ConflictException($"Open a shift on {terminal.Code} before a paid-out.");

        // One paid-out at a time per shift, so two can't both pass the drawer check.
        await db.LockPaidOutsAsync(shift.Id, ct);
        if (await db.PaidOuts.AnyAsync(p => p.Id == request.Id, ct))
        {
            await tx.RollbackAsync(ct);
            return (await LoadAsync(request.Id, ct), false);
        }

        var expected = await db.ExpectedCashAsync(shift, ct);
        if (request.Amount > expected)
        {
            throw new BadRequestException("amount", $"Not enough cash in the drawer (expected {expected:0.00}).");
        }

        var approval = mode == PermissionMode.Allowed
            ? null
            : await permissions.AuthorizeAsync(PermissionKey.PaidOut, request.ApprovalToken, null, request.Amount, ct);

        var paidOut = new PaidOut
        {
            Id = request.Id,
            ShiftId = shift.Id,
            TerminalId = terminal.Id,
            Amount = request.Amount,
            Description = description,
            CashierId = currentUser.UserId,
            ApprovedById = approval?.ApproverId ?? currentUser.UserId,
            ApprovalEventId = approval?.Id,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        };
        db.PaidOuts.Add(paidOut);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        logger.LogInformation("Paid-out {PaidOutId} of {Amount} on {TerminalCode} shift {ShiftId}, approved by {ApproverId}",
            paidOut.Id, paidOut.Amount, terminal.Code, shift.Id, paidOut.ApprovedById);
        return (await LoadAsync(paidOut.Id, ct), true);
    }

    public async Task<IReadOnlyList<PaidOutDto>> ListAsync(Guid? shiftId, CancellationToken ct)
    {
        var scope = await permissions.CounterOrReportsAsync(currentUser, PermissionKey.Sell, ct);
        Guid id;
        if (shiftId is { } given)
        {
            var shiftTerminal = await db.Shifts.AsNoTracking().Where(s => s.Id == given).Select(s => (Guid?)s.TerminalId).FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Shift not found.");
            if (scope is { } counter && counter != shiftTerminal)
            {
                throw new ForbiddenException("This shift belongs to another counter.");
            }

            id = given;
        }
        else
        {
            var terminal = await terminals.GetCurrentAsync(ct);
            var open = await db.Shifts.AsNoTracking()
                .Where(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open)
                .Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
            if (open is null)
            {
                return [];
            }

            id = open.Value;
        }

        return await Project(db.PaidOuts.AsNoTracking().Where(p => p.ShiftId == id).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id))
            .ToListAsync(ct);
    }

    private async Task<PaidOutDto> LoadAsync(Guid id, CancellationToken ct) =>
        await Project(db.PaidOuts.AsNoTracking().Where(p => p.Id == id)).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Paid-out not found.");

    private static IQueryable<PaidOutDto> Project(IQueryable<PaidOut> query) =>
        query.Select(p => new PaidOutDto(
            p.Id,
            p.ShiftId,
            p.Terminal!.Code,
            p.Amount,
            p.Description,
            p.CreatedAt,
            p.Cashier!.DisplayName,
            p.ApprovedBy != null ? p.ApprovedBy.DisplayName : null));
}
