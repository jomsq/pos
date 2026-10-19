using Application.Approvals;
using Contracts.Common;
using Contracts.Settings;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Application.Common;

public interface IPermissionService
{
    Task<PermissionMode> GetModeAsync(UserRole role, PermissionKey key, CancellationToken ct);

    /// <summary>
    /// Checks the current user's permission. Allowed returns null; Pin consumes the approval token
    /// and returns its event; Denied (or Pin without a valid token) throws 403.
    /// </summary>
    Task<ApprovalEvent?> AuthorizeAsync(PermissionKey key, string? approvalToken, CancellationToken ct);

    /// <summary>As above; in Pin mode the token must also be bound to the context and amount (see IApprovalService).</summary>
    Task<ApprovalEvent?> AuthorizeAsync(
        PermissionKey key, string? approvalToken, string? expectedContext, decimal? minAmount, CancellationToken ct);

    /// <summary>403 when the current role's permission for the key is Denied; returns the mode otherwise.</summary>
    Task<PermissionMode> RequireNotDeniedAsync(PermissionKey key, CancellationToken ct);

    /// <summary>
    /// Passes when the current role has any of the keys Allowed, or Pin when <paramref name="allowPin"/> is true
    /// (read-only access: a PIN gates actions, not viewing). Throws 403 otherwise.
    /// </summary>
    Task RequireAnyAsync(IReadOnlyList<PermissionKey> keys, bool allowPin, CancellationToken ct);
}

public sealed class PermissionService(IAppDbContext db, ICurrentUser currentUser, IApprovalService approvals) : IPermissionService
{
    /// <summary>The approval action a manager PIN unlocks for a permission in Pin mode.</summary>
    public static ApprovalAction? ApprovalFor(PermissionKey key) => key switch
    {
        PermissionKey.ManualDiscount => ApprovalAction.ManualDiscount,
        PermissionKey.VoidLine => ApprovalAction.VoidLine,
        PermissionKey.Refund => ApprovalAction.Refund,
        PermissionKey.NoSaleDrawer => ApprovalAction.NoSaleDrawer,
        PermissionKey.PaidOut => ApprovalAction.PaidOut,
        PermissionKey.EndOfDay => ApprovalAction.EndOfDay,
        PermissionKey.ManageWallets => ApprovalAction.WalletAdjust,
        _ => null,
    };

    public async Task<PermissionMode> GetModeAsync(UserRole role, PermissionKey key, CancellationToken ct)
    {
        if (role == UserRole.Owner)
        {
            return PermissionMode.Allowed;
        }

        var mode = await db.RolePermissions.AsNoTracking()
            .Where(p => p.Role == role && p.Key == key)
            .Select(p => (PermissionMode?)p.Mode)
            .FirstOrDefaultAsync(ct);

        return mode ?? PermissionMode.Denied;
    }

    public Task<ApprovalEvent?> AuthorizeAsync(PermissionKey key, string? approvalToken, CancellationToken ct) =>
        AuthorizeAsync(key, approvalToken, null, null, ct);

    public async Task<PermissionMode> RequireNotDeniedAsync(PermissionKey key, CancellationToken ct)
    {
        var mode = await GetModeAsync(currentUser.Role, key, ct);
        if (mode == PermissionMode.Denied || (mode == PermissionMode.Pin && ApprovalFor(key) is null))
        {
            throw new ForbiddenException($"Your role is not allowed to {key}.");
        }

        return mode;
    }

    public async Task<ApprovalEvent?> AuthorizeAsync(
        PermissionKey key, string? approvalToken, string? expectedContext, decimal? minAmount, CancellationToken ct)
    {
        var mode = await GetModeAsync(currentUser.Role, key, ct);
        switch (mode)
        {
            case PermissionMode.Allowed:
                return null;
            case PermissionMode.Pin when ApprovalFor(key) is { } action:
                if (string.IsNullOrWhiteSpace(approvalToken))
                {
                    throw new ForbiddenException($"{key} needs a manager PIN approval.");
                }

                return await approvals.ConsumeAsync(approvalToken, action, expectedContext, minAmount, ct);
            default:
                throw new ForbiddenException($"Your role is not allowed to {key}.");
        }
    }

    public async Task RequireAnyAsync(IReadOnlyList<PermissionKey> keys, bool allowPin, CancellationToken ct)
    {
        var sawPin = false;
        foreach (var key in keys)
        {
            var mode = await GetModeAsync(currentUser.Role, key, ct);
            if (mode == PermissionMode.Allowed || (allowPin && mode == PermissionMode.Pin))
            {
                return;
            }

            sawPin |= mode == PermissionMode.Pin;
        }

        var names = string.Join(" or ", keys);
        throw new ForbiddenException(sawPin
            ? $"{names} needs a manager or owner for this action."
            : $"Your role is not allowed to {names}.");
    }
}

public static class PermissionDefaults
{
    /// <summary>Default matrix: Owner everything, Manager all but settings, Cashier selling with PIN for sensitive actions.</summary>
    public static IEnumerable<PermissionDto> All()
    {
        foreach (var key in Enum.GetValues<PermissionKey>())
        {
            yield return new PermissionDto(UserRole.Owner, key, PermissionMode.Allowed);
            yield return new PermissionDto(UserRole.Manager, key,
                key == PermissionKey.ManageSettings ? PermissionMode.Denied : PermissionMode.Allowed);
            yield return new PermissionDto(UserRole.Cashier, key, key switch
            {
                PermissionKey.Sell or PermissionKey.ScPwdDiscount or PermissionKey.OverrideTier or PermissionKey.EServices => PermissionMode.Allowed,
                PermissionKey.ManualDiscount or PermissionKey.VoidLine or PermissionKey.Refund or PermissionKey.NoSaleDrawer
                    or PermissionKey.PaidOut or PermissionKey.EndOfDay => PermissionMode.Pin,
                _ => PermissionMode.Denied,
            });
        }
    }
}
