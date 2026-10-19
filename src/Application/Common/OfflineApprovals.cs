using Contracts.Common;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Application.Common;

/// <summary>
/// Records an approval that was captured offline against a cached manager/owner PIN hash. No live token is issued
/// or consumed: the server trusts the terminal's captured approver id, but still checks the approver is an active
/// manager/owner and that the permission matrix allows the role to approve.
/// </summary>
public interface IOfflineApprovals
{
    Task<Guid> RecordAsync(
        Guid approverId, ApprovalAction action, PermissionKey key, decimal? amount, Guid? terminalId, CancellationToken ct);

    /// <summary>The approver's role when the offline approval is recorded (so callers can widen owner limits).</summary>
    Task<UserRole> RoleOfAsync(Guid approverId, CancellationToken ct);
}

public sealed class OfflineApprovals(
    IAppDbContext db,
    ICurrentUser currentUser,
    IPermissionService permissions,
    TimeProvider clock) : IOfflineApprovals
{
    public async Task<Guid> RecordAsync(
        Guid approverId, ApprovalAction action, PermissionKey key, decimal? amount, Guid? terminalId, CancellationToken ct)
    {
        var approver = await EnsureApproverAsync(approverId, ct);

        // The matrix still gates offline approvals: the approver's role must not be denied the permission.
        if (await permissions.GetModeAsync(approver.Role, key, ct) == PermissionMode.Denied)
        {
            throw new ForbiddenException($"The approver's role is not allowed to {key}.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var evt = new ApprovalEvent
        {
            Id = Guid.CreateVersion7(),
            Action = action,
            CashierId = currentUser.UserId,
            ApproverId = approver.Id,
            TerminalId = terminalId,
            Amount = amount,
            Offline = true,

            // A unique placeholder: offline approvals are never looked up by token, but the column is unique and required.
            TokenHash = SecureTokens.Hash("offline:" + Guid.NewGuid().ToString("N")),
            CreatedAt = now,
            ExpiresAt = now,
            ConsumedAt = now,
        };
        db.ApprovalEvents.Add(evt);
        return evt.Id;
    }

    public async Task<UserRole> RoleOfAsync(Guid approverId, CancellationToken ct) =>
        (await EnsureApproverAsync(approverId, ct)).Role;

    private async Task<AppUser> EnsureApproverAsync(Guid approverId, CancellationToken ct)
    {
        var approver = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == approverId, ct);
        if (approver is null || !approver.IsActive || approver.Role is not (UserRole.Manager or UserRole.Owner))
        {
            throw new ForbiddenException("The offline approver must be an active manager or owner.");
        }

        return approver;
    }
}
