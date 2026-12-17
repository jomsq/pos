using System.Text.RegularExpressions;

namespace UI.Printing;

/// <summary>
/// Finds the receipt printer among the installed printers by name, for counters where none has been picked in
/// Settings › Hardware. Returns a printer only when exactly one looks like a receipt printer, so a sale never prints
/// silently to a printer we are unsure of.
/// </summary>
public static partial class ReceiptPrinterMatch
{
    public static string? Pick(IEnumerable<string> installedPrinters)
    {
        var matches = installedPrinters
            .Where(name => !string.IsNullOrWhiteSpace(name) && !Ignored().IsMatch(name) && ReceiptLike().IsMatch(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    /// <summary>Virtual and office queues that are never receipt printers.</summary>
    [GeneratedRegex(@"pdf|xps|onenote|fax|send to", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ignored();

    /// <summary>
    /// Common receipt printer names ("POS" as its own word, so not PostScript or Position): POS-58 / POS58 Printer, XP-58 / XP-80C (Xprinter), TM-T82 / TM-U220 (Epson),
    /// ZJ-58, TSP100 (Star), Rongta, Gprinter, Bixolon, "58mm"/"80mm", and the Windows "Generic / Text Only" driver
    /// that raw ESC/POS printers are often installed with.
    /// </summary>
    [GeneratedRegex(
        @"\bpos(?![a-z])|receipt|thermal|xprinter|\bxp-?\d|\btm-?[tu]\d|\bzj-?\d|\btsp\d|rongta|gprinter|bixolon|\b(58|80) ?mm|generic / text only",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReceiptLike();
}
