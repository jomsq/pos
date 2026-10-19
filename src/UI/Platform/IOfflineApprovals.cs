using Contracts.Auth;
using Contracts.Common;

namespace UI.Platform;

/// <summary>
/// Verifies a manager/owner approval PIN locally against the cached Identity hash when the counter is offline-capable
/// (the desktop). Only used when <see cref="IOfflineCapability.IsOfflineCapable"/> is true; the web host does not
/// register it and approvals go through the online <c>IApprovalClient</c> as before.
/// </summary>
public interface IOfflineApprovals
{
    /// <summary>The approver's display name when the PIN matches and the role may perform the action; otherwise null.</summary>
    Task<string?> VerifyAsync(ApprovalRequest request, CancellationToken cancellationToken = default);

    /// <summary>The managers/owners cached in the store who may approve, so the offline PIN picker has tiles to show.
    /// The PIN hash never leaves the store; only the display name and role come back.</summary>
    Task<IReadOnlyList<ApprovalApprover>> GetApproversAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// An approver the PIN dialog can offer, from either source. It mirrors the online <c>CounterUserDto</c> fields the
/// dialog binds to (id, display name, role) so the picker renders the same whether the list came from the server or
/// the local store.
/// </summary>
public sealed record ApprovalApprover(Guid Id, string DisplayName, UserRole Role);
