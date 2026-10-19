using System.Globalization;

namespace UI.Features.Reports;

/// <summary>Axis and label helpers for the plain-SVG report charts.</summary>
public static class ChartMath
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>A round axis maximum at or above <paramref name="max"/>: 1, 2, 2.5 or 5 times a power of ten.</summary>
    public static decimal NiceCeiling(decimal max)
    {
        if (max <= 0)
        {
            return 1m;
        }

        var exponent = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)max)));
        var fraction = max / exponent;
        var nice = fraction <= 1m ? 1m : fraction <= 2m ? 2m : fraction <= 2.5m ? 2.5m : fraction <= 5m ? 5m : 10m;
        return nice * exponent;
    }

    /// <summary>"₱24.8k", "₱1.2M" or "₱850" for axis ticks and direct labels.</summary>
    public static string ShortPeso(decimal value)
    {
        var abs = Math.Abs(value);
        var sign = value < 0 ? Services.Fmt.Minus : "";
        return abs switch
        {
            >= 1_000_000m => sign + "₱" + (abs / 1_000_000m).ToString("0.#", Invariant) + "M",
            >= 1_000m => sign + "₱" + (abs / 1_000m).ToString("0.#", Invariant) + "k",
            _ => sign + "₱" + abs.ToString("0", Invariant),
        };
    }

    /// <summary>SVG path of a bar with 4px rounded top corners, standing on the baseline.</summary>
    public static string BarPath(double x, double width, double top, double baseline, double radius = 4)
    {
        var height = baseline - top;
        var r = Math.Max(0, Math.Min(radius, Math.Min(width / 2, height)));
        return string.Create(Invariant,
            $"M{x:0.##},{baseline:0.##}V{top + r:0.##}Q{x:0.##},{top:0.##} {x + r:0.##},{top:0.##}H{x + width - r:0.##}Q{x + width:0.##},{top:0.##} {x + width:0.##},{top + r:0.##}V{baseline:0.##}Z");
    }

    public static string Num(double value) => value.ToString("0.##", Invariant);
}
