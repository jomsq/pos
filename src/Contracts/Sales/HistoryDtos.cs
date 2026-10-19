using Contracts.Common;

namespace Contracts.Sales;

/// <summary>
/// Query string for GET /api/sales. Dates are store dates (Asia/Manila), inclusive.
/// SiNo accepts "418", "00000418", "SI 00000418" or the receipt barcode text "SI-00000418".
/// </summary>
public sealed record SaleQuery(
    DateOnly? From = null,
    DateOnly? To = null,
    string? SiNo = null,
    Guid? TerminalId = null,
    Guid? CashierId = null,
    int Page = 1,
    int PageSize = 25);

public sealed record SaleListItemDto(
    Guid Id,
    string SiNo,
    DateTime CreatedAt,
    Guid TerminalId,
    string TerminalCode,
    string CashierName,
    CustomerType CustomerType,
    string? CustomerName,
    DiscountKind DiscountKind,
    int LineCount,
    decimal Total,
    decimal RefundedTotal,
    IReadOnlyList<PaymentMethod> Methods);

/// <summary>A sold line with what can still be refunded. Prices are what the customer paid, per base unit.</summary>
public sealed record RefundableLineDto(
    Guid SaleLineId,
    Guid ProductId,
    string Name,
    string Unit,
    decimal QtySold,
    decimal QtyRefunded,
    decimal RetailPrice,
    decimal UnitPrice,
    string? TierName,
    decimal LineTotal,
    bool ScPwdEligible,
    bool BasicNecessity,
    bool VatExempt);

/// <summary>How much a payment method paid on the sale and how much has gone back by that method.</summary>
public sealed record MethodBalanceDto(PaymentMethod Method, decimal Paid, decimal Refunded);

/// <summary>
/// Everything the refund screen needs, including the sale's discount terms and totals so the counter can
/// price a refund with <c>Pricing.RefundCalculator</c> exactly as the server will.
/// </summary>
public sealed record SaleDetailDto(
    ReceiptDto Receipt,
    Guid TerminalId,
    DiscountKind DiscountKind,
    decimal DiscountRate,
    decimal VatRate,
    RefundTotalsDto SaleTotals,
    RefundTotalsDto RefundedSoFar,
    IReadOnlyList<RefundableLineDto> Lines,
    IReadOnlyList<MethodBalanceDto> Methods,
    IReadOnlyList<RefundDto> Refunds);
