using System.Globalization;
using System.Text;
using Pricing;

namespace UI.Printing;

public enum BarcodeSymbology
{
    Ean13,
    Code39,
}

/// <summary>One dark bar: starts at <see cref="X"/> and is <see cref="Width"/> modules wide.</summary>
public readonly record struct BarcodeBar(int X, int Width);

/// <summary>Bars of a barcode in module units, ready to draw as SVG (screen preview and printed labels).</summary>
public sealed record BarcodePattern(BarcodeSymbology Symbology, string Text, int Modules, IReadOnlyList<BarcodeBar> Bars)
{
    /// <summary>Blank space a scanner needs before the first bar (EAN-13: 11 modules; Code 39: 10).</summary>
    public int QuietLeft => Symbology == BarcodeSymbology.Ean13 ? 11 : 10;

    /// <summary>Blank space after the last bar (EAN-13: 7 modules; Code 39: 10).</summary>
    public int QuietRight => Symbology == BarcodeSymbology.Ean13 ? 7 : 10;

    /// <summary>Modules including both quiet zones (the SVG view box width).</summary>
    public int TotalWidth => QuietLeft + Modules + QuietRight;
}

/// <summary>
/// Barcode bars for labels: EAN-13 from <see cref="Ean13.Encode"/> (95 modules) for valid codes,
/// otherwise the receipt's <see cref="Code39"/> builder.
/// </summary>
public static class BarcodeBuilder
{
    /// <summary>Null when there is nothing to encode.</summary>
    public static BarcodePattern? Build(string? code)
    {
        var text = code?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (Ean13.IsValid(text))
        {
            return FromModules(BarcodeSymbology.Ean13, text, Ean13.Encode(text));
        }

        var elements = Code39.Encode(text);
        if (elements.Count <= 19)
        {
            // Only the * start and stop characters: nothing in the text can be encoded.
            return null;
        }

        var bars = new List<BarcodeBar>();
        var x = 0;
        foreach (var element in elements)
        {
            if (element.IsBar)
            {
                bars.Add(new BarcodeBar(x, element.Width));
            }

            x += element.Width;
        }

        return new BarcodePattern(BarcodeSymbology.Code39, text, x, bars);
    }

    /// <summary>Runs of '1' in a module string ("101…") become bars.</summary>
    public static BarcodePattern FromModules(BarcodeSymbology symbology, string text, string modules)
    {
        var bars = new List<BarcodeBar>();
        var i = 0;
        while (i < modules.Length)
        {
            if (modules[i] != '1')
            {
                i++;
                continue;
            }

            var start = i;
            while (i < modules.Length && modules[i] == '1')
            {
                i++;
            }

            bars.Add(new BarcodeBar(start, i - start));
        }

        return new BarcodePattern(symbology, text, modules.Length, bars);
    }

    /// <summary>Inline SVG of the bars (quiet zones included) stretched to the given size in mm.</summary>
    public static string ToSvg(BarcodePattern pattern, double widthMm, double heightMm)
    {
        var sb = new StringBuilder(256 + pattern.Bars.Count * 40);
        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" aria-hidden=\"true\" focusable=\"false\" shape-rendering=\"crispEdges\" preserveAspectRatio=\"none\"")
            .Append(" width=\"").Append(Mm(widthMm)).Append("mm\" height=\"").Append(Mm(heightMm)).Append("mm\"")
            .Append(" viewBox=\"0 0 ").Append(pattern.TotalWidth.ToString(CultureInfo.InvariantCulture)).Append(" 100\">");
        foreach (var bar in pattern.Bars)
        {
            sb.Append("<rect x=\"").Append((pattern.QuietLeft + bar.X).ToString(CultureInfo.InvariantCulture))
                .Append("\" y=\"0\" width=\"").Append(bar.Width.ToString(CultureInfo.InvariantCulture))
                .Append("\" height=\"100\" fill=\"#000\"/>");
        }

        sb.Append("</svg>");
        return sb.ToString();
    }

    private static string Mm(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
