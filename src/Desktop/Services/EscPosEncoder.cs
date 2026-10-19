using System.Text;
using Contracts.Common;
using UI.Platform;
using UI.Printing;

namespace Desktop.Services;

/// <summary>
/// Turns the shared ReceiptLayout document into ESC/POS bytes (text at 32 or 48 columns, code page 437).
/// Pure .NET so it compiles on every target; only the Windows printer sends the bytes.
/// </summary>
public static class EscPosEncoder
{
    private const byte Esc = 0x1B;
    private const byte Gs = 0x1D;

    private static readonly Lazy<Encoding> Cp437 = new(() =>
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(437, new EncoderReplacementFallback("?"), DecoderFallback.ReplacementFallback);
    });

    /// <summary>ESC p 0 25 250: pulse on pin 2 for the drawer wired to the printer.</summary>
    public static readonly byte[] DrawerKick = [Esc, (byte)'p', 0, 25, 250];

    public static byte[] Encode(ReceiptDocument document, PrinterSettings settings, bool openDrawer)
    {
        var bytes = new List<byte>(4096);
        bytes.AddRange([Esc, (byte)'@']);          // initialize
        bytes.AddRange([Esc, (byte)'t', 0]);       // code page PC437
        if (openDrawer)
        {
            bytes.AddRange(DrawerKick);
        }

        foreach (var line in document.Lines)
        {
            if (line.Kind == ReceiptLineKind.Barcode)
            {
                AddBarcode(bytes, line.Left, document.PaperWidth);
                continue;
            }

            bytes.AddRange([Esc, (byte)'a', 0]);                   // left: text is already aligned by the layout
            bytes.AddRange([Esc, (byte)'E', (byte)(line.Bold || line.Kind == ReceiptLineKind.Boxed ? 1 : 0)]);
            bytes.AddRange([Gs, (byte)'!', Size(line.Size)]);
            foreach (var text in document.Render(line))
            {
                bytes.AddRange(Text(text));
                bytes.Add((byte)'\n');
            }
        }

        bytes.AddRange([Gs, (byte)'!', 0]);
        bytes.AddRange([Esc, (byte)'E', 0]);
        bytes.AddRange([Esc, (byte)'d', 4]);       // feed past the cutter
        if (settings.AutoCut)
        {
            bytes.AddRange([Gs, (byte)'V', 66, 0]); // partial cut after feed
        }

        return bytes.ToArray();
    }

    /// <summary>Printer-safe text: ₱ becomes P, typographic dashes and signs become ASCII.</summary>
    public static byte[] Text(string text)
    {
        var plain = text
            .Replace('₱', 'P')
            .Replace('−', '-')
            .Replace('–', '-')
            .Replace('—', '-')
            .Replace('×', 'x')
            .Replace("…", "...", StringComparison.Ordinal)
            .Replace('’', '\'');
        return Cp437.Value.GetBytes(plain);
    }

    private static byte Size(ReceiptTextSize size) => size switch
    {
        ReceiptTextSize.Double => 0x11,
        ReceiptTextSize.Tall => 0x01,
        _ => 0x00,
    };

    private static void AddBarcode(List<byte> bytes, string data, PaperWidth width)
    {
        var ascii = Encoding.ASCII.GetBytes(data.ToUpperInvariant());
        bytes.AddRange([Esc, (byte)'a', 1]);                    // center
        bytes.AddRange([Gs, (byte)'h', 60]);                    // height in dots
        bytes.AddRange([Gs, (byte)'w', (byte)(width == PaperWidth.Mm80 ? 2 : 1)]); // module width
        bytes.AddRange([Gs, (byte)'H', 2]);                     // human-readable text below
        bytes.AddRange([Gs, (byte)'k', 4]);                     // CODE39, NUL-terminated
        bytes.AddRange(ascii);
        bytes.Add(0);
        bytes.Add((byte)'\n');
        bytes.AddRange([Esc, (byte)'a', 0]);
    }
}
