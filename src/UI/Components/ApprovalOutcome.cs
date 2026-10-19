namespace UI.Components;

/// <summary>
/// A manager approved. Online, <see cref="Token"/> is a single-use token the endpoint consumes. Offline (desktop),
/// the PIN was verified locally against the cached hash, so there is no live token: <see cref="OfflineApproverId"/>
/// carries the approver's id instead and travels on the request's <c>OfflineApproverId</c> field.
/// </summary>
public sealed record ApprovalOutcome(string Token, string ApproverName, string? Reason, Guid? OfflineApproverId = null);
