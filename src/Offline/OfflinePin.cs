using Contracts.Sync;
using Microsoft.AspNetCore.Identity;

namespace Offline;

/// <summary>
/// Verifies a manager/owner approval PIN offline against the cached <see cref="ApproverPinDto.PinHash"/>.
/// The hash was produced by the server's ASP.NET Core Identity <see cref="PasswordHasher{TUser}"/> with its
/// default options (PBKDF2, IdentityV3 format). The hash string carries its own format marker, salt and iteration
/// count, so verification is independent of the <c>TUser</c> type and of the current default iteration count —
/// a <see cref="PasswordHasher{TUser}"/> with default options here verifies what the server hashed.
/// </summary>
public sealed class OfflinePin
{
    /// <summary>Marker user type; the default Identity hasher never reads it.</summary>
    private sealed class Approver;

    private readonly ILocalStore _store;
    private readonly PasswordHasher<Approver> _hasher = new();
    private static readonly Approver Dummy = new();

    public OfflinePin(ILocalStore store) => _store = store;

    /// <summary>Loads the cached approver and returns it when the PIN matches; otherwise null.</summary>
    public async Task<ApproverPinDto?> VerifyAsync(Guid approverId, string pin, CancellationToken cancellationToken = default)
    {
        var approver = await _store.GetApproverAsync(approverId, cancellationToken).ConfigureAwait(false);
        return approver is not null && Verify(approver.PinHash, pin) ? approver : null;
    }

    /// <summary>True when <paramref name="pin"/> matches the stored Identity hash.</summary>
    public bool Verify(string pinHash, string pin)
    {
        if (string.IsNullOrEmpty(pinHash))
        {
            return false;
        }

        var result = _hasher.VerifyHashedPassword(Dummy, pinHash, pin);
        return result is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
    }
}
