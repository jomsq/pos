using Contracts.Common;
using Contracts.Settings;

namespace UI.Services.Auth;

/// <summary>
/// Resolves the Settings permission matrix for a role. Rows missing from the matrix fall back to the seeded defaults
/// (Owner and Manager allowed, Cashier needs a PIN for voids/refunds/discounts/paid-outs/end of day and is denied the back office tasks).
/// The API enforces the same rules; this only drives what the UI offers.
/// </summary>
public static class PermissionRules
{
    private static readonly Dictionary<(UserRole, PermissionKey), PermissionMode> Defaults = new()
    {
        [(UserRole.Cashier, PermissionKey.ManualDiscount)] = PermissionMode.Pin,
        [(UserRole.Cashier, PermissionKey.VoidLine)] = PermissionMode.Pin,
        [(UserRole.Cashier, PermissionKey.Refund)] = PermissionMode.Pin,
        [(UserRole.Cashier, PermissionKey.NoSaleDrawer)] = PermissionMode.Pin,
        [(UserRole.Cashier, PermissionKey.PaidOut)] = PermissionMode.Pin,
        [(UserRole.Cashier, PermissionKey.EndOfDay)] = PermissionMode.Pin,
        [(UserRole.Cashier, PermissionKey.EditProducts)] = PermissionMode.Denied,
        [(UserRole.Cashier, PermissionKey.ManageStock)] = PermissionMode.Denied,
        [(UserRole.Cashier, PermissionKey.ViewReports)] = PermissionMode.Denied,
        [(UserRole.Cashier, PermissionKey.ManageSettings)] = PermissionMode.Denied,
        [(UserRole.Manager, PermissionKey.ManageSettings)] = PermissionMode.Denied,
        [(UserRole.Cashier, PermissionKey.ManageWallets)] = PermissionMode.Denied,
    };

    /// <summary>Allowed, needs a manager PIN, or Denied. Owners can do everything.</summary>
    public static PermissionMode Resolve(UserRole role, IReadOnlyList<PermissionDto> matrix, PermissionKey key)
    {
        if (role == UserRole.Owner)
        {
            return PermissionMode.Allowed;
        }

        var match = matrix.FirstOrDefault(p => p.Role == role && p.Key == key);
        if (match is not null)
        {
            return match.Mode;
        }

        return Defaults.TryGetValue((role, key), out var mode) ? mode : PermissionMode.Allowed;
    }

    /// <summary>
    /// Stock adjustments and lot write-offs need a manager PIN for cashiers, and for any role whose ManageStock is Pin.
    /// Managers and owners with Allowed post directly.
    /// </summary>
    public static bool StockActionNeedsPin(UserRole role, PermissionMode manageStock) =>
        role == UserRole.Cashier || manageStock == PermissionMode.Pin;
}
