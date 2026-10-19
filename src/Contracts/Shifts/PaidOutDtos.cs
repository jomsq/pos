using System.ComponentModel.DataAnnotations;

namespace Contracts.Shifts;

/// <summary>Cash taken out of the drawer for a store expense, e.g. "Ice delivery".</summary>
public sealed record CreatePaidOutRequest(
    [property: Required] Guid Id,
    [property: Range(0.01, 1_000_000)] decimal Amount,
    [property: Required, StringLength(120, MinimumLength = 2)] string Description,
    string? ApprovalToken);

public sealed record PaidOutDto(
    Guid Id,
    Guid ShiftId,
    string TerminalCode,
    decimal Amount,
    string Description,
    DateTime CreatedAt,
    string CashierName,
    string? ApprovedByName);
