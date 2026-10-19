using System.Globalization;

namespace UI.Services;

/// <summary>Number formats used across the app (Philippine peso, tabular quantities).</summary>
public static class Fmt
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public const string Minus = "−";

    /// <summary>"₱1,000.00"; negative values get a real minus sign: "−₱21.00".</summary>
    public static string Peso(decimal value) =>
        (value < 0 ? Minus : "") + "₱" + Math.Abs(value).ToString("#,##0.00", Invariant);

    /// <summary>"₱13.2417": costs keep up to 4 decimals (weighted average); at least 2 are shown.</summary>
    public static string PesoExact(decimal value) =>
        (value < 0 ? Minus : "") + "₱" + Math.Abs(value).ToString("#,##0.00##", Invariant);

    /// <summary>True when the value has more than 2 decimals, i.e. <see cref="Peso"/> rounds it.</summary>
    public static bool HasSubCents(decimal value) => decimal.Round(value, 2) != value;

    /// <summary>"−₱21.00" for a discount or saving shown as a deduction.</summary>
    public static string Less(decimal value) => Minus + Peso(Math.Abs(value));

    /// <summary>"1,000.00" for receipts (no currency sign).</summary>
    public static string Amount(decimal value) => value.ToString("#,##0.00", Invariant);

    /// <summary>"12", or "1.25" for weighed items.</summary>
    public static string Qty(decimal value) =>
        decimal.Truncate(value) == value ? value.ToString("#,##0", Invariant) : value.ToString("#,##0.###", Invariant);

    /// <summary>"17.5%" from a ratio of 0.175.</summary>
    public static string Percent(decimal ratio, int decimals = 1) =>
        (ratio * 100).ToString("0." + new string('0', decimals), Invariant) + "%";

    /// <summary>"12%" from 0.12, dropping a trailing ".0".</summary>
    public static string Rate(decimal ratio) => (ratio * 100).ToString("0.##", Invariant) + "%";

    public static string Time(DateTime utcOrLocal) => ToLocal(utcOrLocal).ToString("h:mm tt", Invariant);

    public static string DayTime(DateTime utcOrLocal) => ToLocal(utcOrLocal).ToString("ddd h:mm tt", Invariant);

    public static string DateLong(DateTime local) => local.ToString("dddd, MMMM d", Invariant);

    public static string DateShort(DateTime local) => local.ToString("ddd, MMM d", Invariant);

    public static string ReceiptDate(DateTime utcOrLocal) => ToLocal(utcOrLocal).ToString("MM/dd/yyyy h:mm tt", Invariant);

    public static DateTime ToLocal(DateTime value) => value.Kind == DateTimeKind.Local ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc).ToLocalTime();

    /// <summary>Parses a number typed by the user ("1,000.50", "₱16"); null when it is not a number.</summary>
    public static decimal? ParseDecimal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var cleaned = text.Replace("₱", "", StringComparison.Ordinal).Replace(",", "", StringComparison.Ordinal).Trim();
        return decimal.TryParse(cleaned, NumberStyles.Number, Invariant, out var value) ? value : null;
    }
}
