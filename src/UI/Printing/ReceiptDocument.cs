using Contracts.Common;

namespace UI.Printing;

public enum ReceiptLineKind
{
    /// <summary>Free text, word-wrapped to the paper width.</summary>
    Text,

    /// <summary>Label on the left, value on the right.</summary>
    Pair,

    /// <summary>Dashed rule across the paper.</summary>
    Separator,

    /// <summary>Text in a box, used for the REPRINT banner.</summary>
    Boxed,

    /// <summary>Code 39 barcode of <see cref="ReceiptLine.Left"/>.</summary>
    Barcode,

    Blank,
}

public enum ReceiptAlign
{
    Left,
    Center,
    Right,
}

public enum ReceiptTextSize
{
    Normal,

    /// <summary>Double height, same width (store name).</summary>
    Tall,

    /// <summary>Double height and width: only half the columns fit (TOTAL).</summary>
    Double,
}

/// <summary>One line of a receipt. The same model drives the ESC/POS output, the browser print and the HTML preview.</summary>
public sealed record ReceiptLine(
    ReceiptLineKind Kind,
    string Left = "",
    string? Right = null,
    ReceiptAlign Align = ReceiptAlign.Left,
    bool Bold = false,
    ReceiptTextSize Size = ReceiptTextSize.Normal);

public sealed record ReceiptDocument(PaperWidth PaperWidth, IReadOnlyList<ReceiptLine> Lines)
{
    /// <summary>Characters per line: 32 on 58 mm paper, 48 on 80 mm.</summary>
    public int Columns => ColumnsFor(PaperWidth);

    public static int ColumnsFor(PaperWidth width) => width == PaperWidth.Mm80 ? 48 : 32;

    /// <summary>Width in characters of a line printed at the given size.</summary>
    public int WidthFor(ReceiptLine line) => line.Size == ReceiptTextSize.Double ? Columns / 2 : Columns;

    /// <summary>The receipt as fixed-width text lines (each at most <see cref="WidthFor"/> characters).</summary>
    public IReadOnlyList<string> ToPlainText()
    {
        var output = new List<string>();
        foreach (var line in Lines)
        {
            output.AddRange(Render(line));
        }

        return output;
    }

    /// <summary>Text lines for one receipt line, already padded and aligned.</summary>
    public IReadOnlyList<string> Render(ReceiptLine line)
    {
        var width = WidthFor(line);
        switch (line.Kind)
        {
            case ReceiptLineKind.Separator:
                return [new string('-', width)];
            case ReceiptLineKind.Blank:
                return [""];
            case ReceiptLineKind.Boxed:
                return [AlignText("*** " + line.Left + " ***", width, ReceiptAlign.Center)];
            case ReceiptLineKind.Barcode:
                return [AlignText(line.Left, width, ReceiptAlign.Center)];
            case ReceiptLineKind.Pair:
                return RenderPair(line.Left, line.Right ?? "", width);
            default:
                var indent = line.Align == ReceiptAlign.Left ? line.Left.Length - line.Left.TrimStart(' ').Length : 0;
                var pad = new string(' ', Math.Min(indent, width / 4));
                return Wrap(line.Left, width - pad.Length).Select(t => AlignText(pad + t, width, line.Align)).ToList();
        }
    }

    private static List<string> RenderPair(string left, string right, int width)
    {
        if (left.Length + right.Length + 1 <= width)
        {
            return [left + new string(' ', width - left.Length - right.Length) + right];
        }

        var lines = Wrap(left, width);
        var last = lines[^1];
        if (last.Length + right.Length + 1 <= width)
        {
            lines[^1] = last + new string(' ', width - last.Length - right.Length) + right;
        }
        else
        {
            lines.Add(AlignText(Truncate(right, width), width, ReceiptAlign.Right));
        }

        return lines;
    }

    private static string AlignText(string text, int width, ReceiptAlign align)
    {
        text = Truncate(text, width);
        return align switch
        {
            ReceiptAlign.Center => new string(' ', (width - text.Length) / 2) + text,
            ReceiptAlign.Right => text.PadLeft(width),
            _ => text,
        };
    }

    private static string Truncate(string text, int width) => text.Length <= width ? text : text[..width];

    /// <summary>Word wrap; words longer than the width are split.</summary>
    public static List<string> Wrap(string text, int width)
    {
        var result = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            result.Add("");
            return result;
        }

        var current = "";
        foreach (var rawWord in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var word = rawWord;
            while (word.Length > width)
            {
                if (current.Length > 0)
                {
                    result.Add(current);
                    current = "";
                }

                result.Add(word[..width]);
                word = word[width..];
            }

            if (current.Length == 0)
            {
                current = word;
            }
            else if (current.Length + 1 + word.Length <= width)
            {
                current += " " + word;
            }
            else
            {
                result.Add(current);
                current = word;
            }
        }

        if (current.Length > 0 || result.Count == 0)
        {
            result.Add(current);
        }

        return result;
    }
}
