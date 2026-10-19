using Domain.Entities;
using Microsoft.AspNetCore.Identity;

namespace Application.Common;

public enum PinCheckResult
{
    Ok,
    Invalid,
    Locked,
}

/// <summary>Verifies a 4-digit PIN with lockout: 5 bad PINs lock the user for 5 minutes.</summary>
public sealed class PinChecker(IPasswordHasher<AppUser> hasher, TimeProvider clock)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    public string Hash(AppUser user, string pin) => hasher.HashPassword(user, pin);

    /// <summary>Updates the user's failure counters; the caller saves the changes.</summary>
    public PinCheckResult Check(AppUser user, string pin)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        if (user.PinLockedUntil is { } until && until > now)
        {
            return PinCheckResult.Locked;
        }

        if (user.PinHash is null)
        {
            return PinCheckResult.Invalid;
        }

        var result = hasher.VerifyHashedPassword(user, user.PinHash, pin);
        if (result == PasswordVerificationResult.Failed)
        {
            user.PinFailedCount++;
            if (user.PinFailedCount >= MaxFailures)
            {
                user.PinFailedCount = 0;
                user.PinLockedUntil = now + LockDuration;
                return PinCheckResult.Locked;
            }

            return PinCheckResult.Invalid;
        }

        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PinHash = hasher.HashPassword(user, pin);
        }

        user.PinFailedCount = 0;
        user.PinLockedUntil = null;
        return PinCheckResult.Ok;
    }
}
