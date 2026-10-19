namespace Contracts.Reports;

/// <summary>Query string for GET /api/reports/sales. Store dates (Asia/Manila), inclusive. No TerminalId = every counter.</summary>
public sealed record ReportQuery(DateOnly From, DateOnly To, Guid? TerminalId = null);

/// <summary>A figure and the comparison period's figure. Change is a fraction (0.19 = +19%), null when there's nothing to compare.</summary>
public sealed record KpiDto(decimal Value, decimal? Previous, decimal? Change);

public sealed record DailySalesDto(DateOnly Date, decimal NetSales, int Transactions);

public sealed record TopSellerDto(Guid ProductId, string Name, string BaseUnit, decimal Qty, decimal Sales);

/// <summary>Margin after tier prices: (sales − cost) / sales, as a fraction. Null category = uncategorised.</summary>
public sealed record CategoryMarginDto(Guid? CategoryId, string Name, decimal Sales, decimal Cost, decimal Margin);

public sealed record CashierShiftDto(
    Guid ShiftId,
    int ShiftNumber,
    string TerminalCode,
    string CashierName,
    DateTime OpenedAt,
    DateTime? ClosedAt,
    int SalesCount,
    decimal Total,
    decimal? Variance,
    bool IsOpen);

/// <summary>
/// Margin is a fraction of net sales. Comparison: a single-day range is compared with the same weekday a week
/// earlier; a longer range with the range of equal length just before it.
/// </summary>
public sealed record SalesReportDto(
    DateOnly From,
    DateOnly To,
    Guid? TerminalId,
    DateOnly ComparedFrom,
    DateOnly ComparedTo,
    KpiDto NetSales,
    KpiDto Transactions,
    KpiDto AverageBasket,
    KpiDto GrossProfit,
    decimal Margin,
    decimal? PreviousMargin,
    decimal RefundTotal,
    IReadOnlyList<DailySalesDto> Daily,
    IReadOnlyList<TopSellerDto> TopSellers,
    IReadOnlyList<CategoryMarginDto> Categories,
    IReadOnlyList<CashierShiftDto> Shifts,
    DateTime GeneratedAt,
    decimal EServicesIncome = 0m);
