using Contracts.Shifts;

namespace Pricing;

public static class CashMath
{
    /// <summary>Philippine denominations shown on the cash count screens, largest first.</summary>
    public static readonly IReadOnlyList<(decimal Value, bool IsCoin)> Denominations =
    [
        (1000m, false), (500m, false), (200m, false), (100m, false), (50m, false), (20m, false),
        (20m, true), (10m, true), (5m, true), (1m, true),
    ];

    public static decimal Total(IEnumerable<DenominationCountDto> counts, decimal looseCoins = 0m) =>
        counts.Sum(c => c.Denomination * c.Count) + looseCoins;

    /// <summary>Change owed for a cash tender; negative means still due.</summary>
    public static decimal Change(decimal tendered, decimal due) => tendered - due;

    /// <summary>Expected drawer cash = float + cash sales − cash refunds − paid-outs + e-services drawer net (collect − give).</summary>
    public static decimal ExpectedCash(decimal openingFloat, decimal cashSales, decimal cashRefunds, decimal paidOuts, decimal eServicesNet = 0m) =>
        openingFloat + cashSales - cashRefunds - paidOuts + eServicesNet;

    /// <summary>Counted − expected; negative is a shortage.</summary>
    public static decimal Variance(decimal counted, decimal expected) => counted - expected;

    public static bool ShortageNeedsApproval(decimal variance, decimal threshold) => variance < -threshold;

    /// <summary>"00000418" — 8-digit sales invoice number.</summary>
    public static string FormatSiNo(long number) => number.ToString("D8");
}
