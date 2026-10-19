using Contracts.Inventory;
using Microsoft.Extensions.Localization;
using UI.Resources;
using UI.Services;

namespace UI.Components;

/// <summary>Display text and tag colours for inventory and purchasing values.</summary>
public static class StockText
{
    public static string PoStatus(IStringLocalizer<Strings> l, PoStatus status) => status switch
    {
        Contracts.Inventory.PoStatus.Draft => l["PoStatus.Draft"],
        Contracts.Inventory.PoStatus.Sent => l["PoStatus.Sent"],
        Contracts.Inventory.PoStatus.PartlyReceived => l["PoStatus.PartlyReceived"],
        Contracts.Inventory.PoStatus.Received => l["PoStatus.Received"],
        _ => l["PoStatus.Cancelled"],
    };

    public static string PoTag(PoStatus status) => status switch
    {
        Contracts.Inventory.PoStatus.Sent => "tag-info",
        Contracts.Inventory.PoStatus.PartlyReceived => "tag-warn",
        Contracts.Inventory.PoStatus.Received => "tag-ok",
        Contracts.Inventory.PoStatus.Cancelled => "tag-bad",
        _ => "tag-key",
    };

    public static string Reason(IStringLocalizer<Strings> l, AdjustmentReason reason) => reason switch
    {
        AdjustmentReason.Damaged => l["Reason.Damaged"],
        AdjustmentReason.Expired => l["Reason.Expired"],
        AdjustmentReason.LostStolen => l["Reason.LostStolen"],
        _ => l["Reason.FoundCorrection"],
    };

    /// <summary>Short form for the history table ("Found").</summary>
    public static string ReasonShort(IStringLocalizer<Strings> l, AdjustmentReason reason) =>
        reason == AdjustmentReason.FoundCorrection ? l["Reason.Found"] : Reason(l, reason);

    public static string ReasonTag(AdjustmentReason reason) => reason switch
    {
        AdjustmentReason.Damaged => "tag-warn",
        AdjustmentReason.FoundCorrection => "tag-ok",
        _ => "tag-bad",
    };

    public static string Movement(IStringLocalizer<Strings> l, MovementType type) => type switch
    {
        MovementType.Opening => l["Move.Opening"],
        MovementType.Sale => l["Move.Sale"],
        MovementType.Adjust => l["Move.Adjust"],
        MovementType.StockIn => l["Move.StockIn"],
        MovementType.CountVariance => l["Move.CountVariance"],
        MovementType.Return => l["Move.Return"],
        _ => l["Move.WriteOff"],
    };

    public static string MovementTag(MovementType type) => type switch
    {
        MovementType.StockIn => "tag-ok",
        MovementType.Adjust => "tag-info",
        MovementType.CountVariance => "tag-warn",
        MovementType.WriteOff => "tag-bad",
        MovementType.Return => "tag-info",
        _ => "tag-key",
    };

    /// <summary>"12 cans" in the base unit (pluralised like the rest of the app).</summary>
    public static string BaseQty(decimal qty, string unit) => Fmt.Qty(qty) + " " + Units.Plural(unit, qty);

    /// <summary>"4 box": purchase quantities read like the supplier's delivery receipt.</summary>
    public static string PackQty(decimal qty, string unit) => Fmt.Qty(qty) + " " + unit;

    /// <summary>"+3" / "−6" with a real minus sign.</summary>
    public static string Signed(decimal value) => value > 0 ? "+" + Fmt.Qty(value) : value < 0 ? Fmt.Minus + Fmt.Qty(Math.Abs(value)) : "0";

    /// <summary>"+₱64.00" / "−₱68.40" / "₱0.00".</summary>
    public static string SignedPeso(decimal value) => value > 0 ? "+" + Fmt.Peso(value) : Fmt.Peso(value);

    /// <summary>"Oct 15 · 9:12" in local time.</summary>
    public static string When(DateTime utc) => Fmt.ToLocal(utc).ToString("MMM d · h:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"Oct 14, 2026".</summary>
    public static string Day(DateOnly date) => date.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>"Oct 10".</summary>
    public static string DayShort(DateOnly date) => date.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture);
}
