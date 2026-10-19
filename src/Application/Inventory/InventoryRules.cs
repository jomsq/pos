using Application.Approvals;
using Application.Common;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;

namespace Application.Inventory;

public static class ExpiryRules
{
    /// <summary>Lots expiring within this many days are listed on the expiry screen.</summary>
    public const int ListWindowDays = 30;

    public static int? DaysToExpiry(DateOnly? expiry, DateOnly today) => expiry is { } e ? e.DayNumber - today.DayNumber : null;

    /// <summary>Expired once the expiry date has passed; a lot that expires today is still within 7 days.</summary>
    public static ExpiryStatus Status(DateOnly? expiry, DateOnly today) => DaysToExpiry(expiry, today) switch
    {
        null => ExpiryStatus.Later,
        < 0 => ExpiryStatus.Expired,
        <= 7 => ExpiryStatus.Within7Days,
        <= ListWindowDays => ExpiryStatus.Within30Days,
        _ => ExpiryStatus.Later,
    };
}

public static class MovementTypes
{
    public static MovementType ToContract(StockMovementType type) => type switch
    {
        StockMovementType.Opening => MovementType.Opening,
        StockMovementType.Sale => MovementType.Sale,
        StockMovementType.Adjust => MovementType.Adjust,
        StockMovementType.StockIn => MovementType.StockIn,
        StockMovementType.CountVariance => MovementType.CountVariance,
        StockMovementType.WriteOff => MovementType.WriteOff,
        StockMovementType.Return => MovementType.Return,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static StockMovementType FromContract(MovementType type) => type switch
    {
        MovementType.Opening => StockMovementType.Opening,
        MovementType.Sale => StockMovementType.Sale,
        MovementType.Adjust => StockMovementType.Adjust,
        MovementType.StockIn => StockMovementType.StockIn,
        MovementType.CountVariance => StockMovementType.CountVariance,
        MovementType.WriteOff => StockMovementType.WriteOff,
        MovementType.Return => StockMovementType.Return,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}

public static class ProductUnits
{
    /// <summary>The base unit (pack size 1) or one of the product's units, matched ignoring case. Null when unknown.</summary>
    public static (string Name, decimal QtyInBase)? Resolve(Product product, string? unitName)
    {
        var name = unitName?.Trim() ?? "";
        if (string.Equals(name, product.BaseUnit, StringComparison.OrdinalIgnoreCase))
        {
            return (product.BaseUnit, 1m);
        }

        var unit = product.Units.FirstOrDefault(u => string.Equals(u.Name, name, StringComparison.OrdinalIgnoreCase));
        return unit is null ? null : (unit.Name, unit.QtyInBase);
    }

    /// <summary>The biggest pack size (e.g. box of 72), or the base unit when the product has none.</summary>
    public static (string Name, decimal QtyInBase) Largest(Product product)
    {
        var unit = product.Units.Where(u => u.QtyInBase > 0).OrderByDescending(u => u.QtyInBase).FirstOrDefault();
        return unit is null ? (product.BaseUnit, 1m) : (unit.Name, unit.QtyInBase);
    }
}

/// <summary>Who approved a stock removal: the creator, or the manager behind a consumed PIN approval.</summary>
public sealed record StockApproval(Guid ApprovedById, Guid? ApprovalEventId);

public interface IStockApprovals
{
    /// <summary>403 when the role's ManageStock permission is Denied. Called before the request is validated.</summary>
    Task EnsureNotDeniedAsync(CancellationToken ct);

    /// <summary>
    /// Cashiers, and any role whose ManageStock is Pin, need a manager-PIN token for the action (403 without it).
    /// Managers and Owners with Allowed approve their own adjustments. Consumes the token in the caller's transaction.
    /// </summary>
    Task<StockApproval> ApproveAsync(ApprovalAction action, string? approvalToken, CancellationToken ct);
}

public sealed class StockApprovals(IPermissionService permissions, IApprovalService approvals, ICurrentUser currentUser) : IStockApprovals
{
    public async Task EnsureNotDeniedAsync(CancellationToken ct)
    {
        if (await permissions.GetModeAsync(currentUser.Role, PermissionKey.ManageStock, ct) == PermissionMode.Denied)
        {
            throw new ForbiddenException("Your role is not allowed to manage stock.");
        }
    }

    public async Task<StockApproval> ApproveAsync(ApprovalAction action, string? approvalToken, CancellationToken ct)
    {
        var mode = await permissions.GetModeAsync(currentUser.Role, PermissionKey.ManageStock, ct);
        if (mode == PermissionMode.Denied)
        {
            throw new ForbiddenException("Your role is not allowed to manage stock.");
        }

        var needsToken = currentUser.Role == UserRole.Cashier || mode == PermissionMode.Pin;
        if (!needsToken)
        {
            return new StockApproval(currentUser.UserId, null);
        }

        var approval = await approvals.ConsumeAsync(approvalToken, action, ct);
        return new StockApproval(approval.ApproverId, approval.Id);
    }
}
