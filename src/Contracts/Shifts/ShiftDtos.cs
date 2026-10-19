using System.ComponentModel.DataAnnotations;
using Contracts.Common;

namespace Contracts.Shifts;

public sealed record DenominationCountDto(decimal Denomination, bool IsCoin, [property: Range(0, 100_000)] int Count);

public sealed record OpenShiftRequest
{
    [Required]
    public IReadOnlyList<DenominationCountDto> Counts { get; init; } = [];

    [Range(0, 100_000)]
    public decimal LooseCoins { get; init; }

    /// <summary>Terminal-assigned shift number, for an owned-sequence terminal. Null = the server allocates.</summary>
    public int? Number { get; init; }

    /// <summary>When the shift opened on the terminal. Null = the server clock.</summary>
    public DateTime? ClientOpenedAt { get; init; }
}

public sealed record ShiftDto(
    Guid Id,
    int Number,
    Guid TerminalId,
    string TerminalCode,
    Guid CashierId,
    string CashierName,
    DateTime OpenedAt,
    DateTime? ClosedAt,
    decimal OpeningFloat,
    ShiftStatus Status);

/// <summary>Shown on the opening screen so the cashier can compare the float with the last close.</summary>
public sealed record LastCloseDto(string ClosedByName, DateTime ClosedAt, decimal FloatLeft, decimal Variance);

public sealed record PaymentSummaryDto(PaymentMethod Method, int Count, decimal Amount);

public sealed record XReadingDto(
    ShiftDto Shift,
    decimal OpeningFloat,
    decimal CashSales,
    decimal CashRefunds,
    decimal PaidOuts,
    decimal ExpectedCash,
    IReadOnlyList<PaymentSummaryDto> Payments,
    int TransactionCount,
    decimal GrossSales,
    decimal TierSavings,
    int ScPwdCount,
    decimal ScPwdDiscounts,
    int VoidedLineCount,
    decimal VoidedLineTotal,
    decimal VatableSales,
    decimal VatAmount,
    decimal VatExemptSales,
    string? FirstSiNo,
    string? LastSiNo,
    int RefundCount = 0,
    decimal RefundTotal = 0m,
    decimal NonCashRefunds = 0m,
    decimal EServicesDrawerNet = 0m,
    decimal EServicesIncome = 0m,
    int EServicesCount = 0);

public sealed record CloseShiftRequest
{
    [Required]
    public IReadOnlyList<DenominationCountDto> Counts { get; init; } = [];

    [Range(0, 100_000)]
    public decimal LooseCoins { get; init; }

    /// <summary>Cash left in the drawer as the next shift's float.</summary>
    [Range(0, 10_000_000)]
    public decimal FloatLeft { get; init; }

    [StringLength(500)]
    public string? Note { get; init; }

    /// <summary>Required when the shortage exceeds the threshold in settings.</summary>
    public string? ApprovalToken { get; init; }

    /// <summary>When the shift closed on the terminal. Null = the server clock.</summary>
    public DateTime? ClientClosedAt { get; init; }

    /// <summary>Manager who approved a shortage offline, in place of a live token.</summary>
    public Guid? OfflineApproverId { get; init; }
}

public sealed record CloseShiftResponse(XReadingDto Reading, decimal CountedCash, decimal Variance);
