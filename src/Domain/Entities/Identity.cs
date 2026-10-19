using Contracts.Common;
using Microsoft.AspNetCore.Identity;

namespace Domain.Entities;

public class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public string Initials { get; set; } = "";
    public UserRole Role { get; set; }
    public string? PinHash { get; set; }
    public int PinFailedCount { get; set; }
    public DateTime? PinLockedUntil { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public string TokenHash { get; set; } = "";
    public Guid? TerminalId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? ReplacedById { get; set; }
}

public class RolePermission
{
    public Guid Id { get; set; }
    public UserRole Role { get; set; }
    public PermissionKey Key { get; set; }
    public PermissionMode Mode { get; set; }
}

public class ApprovalEvent
{
    public Guid Id { get; set; }
    public ApprovalAction Action { get; set; }
    public Guid CashierId { get; set; }
    public Guid ApproverId { get; set; }
    public AppUser? Approver { get; set; }
    public Guid? TerminalId { get; set; }
    public string? Reason { get; set; }
    public decimal? Amount { get; set; }
    public string? Context { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime ExpiresAt { get; set; }
    public DateTime? ConsumedAt { get; set; }
    public Guid? SaleId { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// True when the approval was captured offline against a cached PIN hash (no live token was issued or consumed).
    /// </summary>
    public bool Offline { get; set; }
}

/// <summary>
/// Server-side idempotency record for one synced offline operation. Keyed by the terminal's ClientId so a resent
/// batch returns the stored outcome instead of applying anything twice.
/// </summary>
public class SyncOpLog
{
    public Guid ClientId { get; set; }
    public Guid TerminalId { get; set; }
    public string Kind { get; set; } = "";

    /// <summary>The terminal-reported FIFO order the op was sent in.</summary>
    public long Seq { get; set; }

    /// <summary>Accepted, AlreadyApplied or Rejected (stored as text).</summary>
    public string Status { get; set; } = "";

    public string? Message { get; set; }
    public string? SiNo { get; set; }
    public DateTime CreatedAt { get; set; }
}
