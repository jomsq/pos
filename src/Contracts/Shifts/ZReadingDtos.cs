using Contracts.Sales;

namespace Contracts.Shifts;

/// <summary>
/// The counter is the caller's terminal at the counter. The back office passes TerminalId.
/// ApprovalToken (action EndOfDay) is needed when the role's EndOfDay permission is Pin.
/// </summary>
public sealed record RunZReadingRequest(Guid? TerminalId, string? ApprovalToken);

/// <summary>
/// BIR-style end-of-day reading for one counter. It covers everything since the counter's previous Z-reading.
/// Every amount is stored when the reading runs and never changes. See docs/phase3-api.md for each formula.
/// Field definitions must be confirmed with the POS accreditation provider before applying for a PTU.
/// </summary>
public sealed record ZReadingDto(
    Guid Id,
    bool IsPreview,
    Guid TerminalId,
    string TerminalCode,
    int ZCounter,
    int ResetCounter,
    DateOnly BusinessDate,
    DateTime ReportAt,
    DateTime? StartAt,
    DateTime EndAt,
    string? BeginSiNo,
    string? EndSiNo,
    string? BeginReturnNo,
    string? EndReturnNo,
    int TransactionCount,
    int ReturnCount,
    int ShiftCount,

    // Accumulated sales (grand total, never reset)
    decimal PreviousAccumulatedSales,
    decimal SalesForTheDay,
    decimal PresentAccumulatedSales,

    // Breakdown of sales, net of returns
    decimal VatableSales,
    decimal VatAmount,
    decimal VatExemptSales,
    decimal ZeroRatedSales,

    // Gross to net
    decimal GrossAmount,
    decimal LessDiscount,
    decimal LessReturn,
    decimal LessVatAdjustment,
    decimal NetAmount,

    // Discount summary
    decimal SeniorDiscount,
    decimal PwdDiscount,
    decimal ScPwdUnspecifiedDiscount,
    decimal OtherDiscount,
    int SeniorCount,
    int PwdCount,

    // VAT adjustments
    decimal SeniorVatExemption,
    decimal PwdVatExemption,
    decimal ScPwdUnspecifiedVatExemption,
    decimal VatOnReturns,

    // Lines removed before payment, for information (never part of gross)
    int VoidedLineCount,
    decimal VoidedLineTotal,

    // Transaction summary
    IReadOnlyList<PaymentSummaryDto> Payments,
    IReadOnlyList<PaymentSummaryDto> Refunds,
    decimal OpeningFund,
    decimal PaidOuts,
    decimal CashInDrawer,
    decimal ShortOver,

    string CreatedByName,
    string? ApprovedByName,
    int ReprintCount,
    ReceiptHeaderDto Header,
    IReadOnlyList<Contracts.EServices.EServiceSummaryLineDto>? EServices = null);

public sealed record ZReadingListItemDto(
    Guid Id,
    Guid TerminalId,
    string TerminalCode,
    int ZCounter,
    DateOnly BusinessDate,
    DateTime ReportAt,
    int TransactionCount,
    decimal NetAmount,
    decimal PresentAccumulatedSales,
    string CreatedByName);
