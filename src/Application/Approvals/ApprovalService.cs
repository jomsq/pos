using Application.Common;
using Contracts.Auth;
using Contracts.Common;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Application.Approvals;

public interface IApprovalService
{
    Task<IReadOnlyList<CounterUserDto>> GetApproversAsync(CancellationToken ct);

    Task<ApprovalResponse> CreateAsync(ApprovalRequest request, CancellationToken ct);

    /// <summary>
    /// Marks a token as used. It must belong to the current user, match the action, and be unexpired.
    /// Runs inside the caller's transaction when there is one. Throws 403 otherwise.
    /// </summary>
    Task<ApprovalEvent> ConsumeAsync(string? token, ApprovalAction action, CancellationToken ct);

    /// <summary>
    /// Like <see cref="ConsumeAsync(string?, ApprovalAction, CancellationToken)"/>, bound to what was approved:
    /// when <paramref name="expectedContext"/> is given the event's Context must equal it exactly, and when
    /// <paramref name="minAmount"/> is given the event's Amount must be at least it (minus 0.01). A token that fails
    /// either check is not consumed and returns 403.
    /// </summary>
    Task<ApprovalEvent> ConsumeAsync(string? token, ApprovalAction action, string? expectedContext, decimal? minAmount, CancellationToken ct);
}

public sealed class ApprovalService(
    IAppDbContext db,
    ICurrentUser currentUser,
    PinChecker pinChecker,
    TimeProvider clock,
    ILogger<ApprovalService> logger) : IApprovalService
{
    public static readonly TimeSpan TokenLifetime = TimeSpan.FromMinutes(2);

    public async Task<IReadOnlyList<CounterUserDto>> GetApproversAsync(CancellationToken ct) =>
        await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.PinHash != null && (u.Role == UserRole.Manager || u.Role == UserRole.Owner))
            .OrderBy(u => u.Role).ThenBy(u => u.DisplayName)
            .Select(u => new CounterUserDto(u.Id, u.DisplayName, u.Initials, u.Role))
            .ToListAsync(ct);

    public async Task<ApprovalResponse> CreateAsync(ApprovalRequest request, CancellationToken ct)
    {
        var approver = await db.Users.FirstOrDefaultAsync(u => u.Id == request.ApproverId, ct);
        if (approver is null || !approver.IsActive || approver.Role is not (UserRole.Manager or UserRole.Owner))
        {
            throw new ForbiddenException("The approver must be an active manager or owner.");
        }

        var result = pinChecker.Check(approver, request.Pin);
        await db.SaveChangesAsync(ct);
        switch (result)
        {
            case PinCheckResult.Locked:
                throw new LockedException("Too many wrong PINs. Try again in 5 minutes.", approver.PinLockedUntil ?? DateTime.UtcNow);
            case PinCheckResult.Invalid:
                throw new ForbiddenException("Wrong approver PIN.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var token = SecureTokens.Create();
        var evt = new ApprovalEvent
        {
            Id = Guid.CreateVersion7(),
            Action = request.Action,
            CashierId = currentUser.UserId,
            ApproverId = approver.Id,
            TerminalId = currentUser.TokenTerminalId,
            Reason = request.Reason,
            Amount = request.Amount,
            Context = request.Context,
            TokenHash = SecureTokens.Hash(token),
            CreatedAt = now,
            ExpiresAt = now + TokenLifetime,
        };
        db.ApprovalEvents.Add(evt);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Approval {Action} by {ApproverId} for {CashierId} ({EventId})",
            request.Action, approver.Id, currentUser.UserId, evt.Id);

        return new ApprovalResponse(token, evt.ExpiresAt, approver.DisplayName);
    }

    /// <summary>How far below the bound amount an approved amount may be (rounding on the counter).</summary>
    public const decimal AmountTolerance = 0.01m;

    public Task<ApprovalEvent> ConsumeAsync(string? token, ApprovalAction action, CancellationToken ct) =>
        ConsumeAsync(token, action, null, null, ct);

    public async Task<ApprovalEvent> ConsumeAsync(
        string? token, ApprovalAction action, string? expectedContext, decimal? minAmount, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ForbiddenException($"{action} needs a manager PIN approval.");
        }

        var hash = SecureTokens.Hash(token);
        var now = clock.GetUtcNow().UtcDateTime;
        var cashierId = currentUser.UserId;

        var query = db.ApprovalEvents
            .Where(e => e.TokenHash == hash && e.Action == action && e.CashierId == cashierId
                        && e.ConsumedAt == null && e.ExpiresAt > now);
        if (expectedContext is not null)
        {
            query = query.Where(e => e.Context == expectedContext);
        }

        if (minAmount is { } min)
        {
            var floor = min - AmountTolerance;
            query = query.Where(e => e.Amount != null && e.Amount >= floor);
        }

        var updated = await query.ExecuteUpdateAsync(s => s.SetProperty(e => e.ConsumedAt, now), ct);

        if (updated != 1)
        {
            throw new ForbiddenException(expectedContext is null && minAmount is null
                ? "The approval is invalid, expired, or already used."
                : "The approval is invalid, expired, already used, or was given for something else.");
        }

        return await db.ApprovalEvents.AsNoTracking().Include(e => e.Approver).FirstAsync(e => e.TokenHash == hash, ct);
    }
}
