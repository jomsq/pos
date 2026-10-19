using Contracts.Common;
using UI.Printing;

namespace UI.Platform;

/// <summary>Receipt printer and the cash drawer wired to it.</summary>
public interface IReceiptPrinter
{
    PrinterCapabilities Capabilities { get; }

    /// <summary>Installed printers the user can pick in Settings › Hardware (empty when not supported).</summary>
    Task<IReadOnlyList<string>> GetPrintersAsync(CancellationToken cancellationToken = default);

    Task<PrintResult> PrintReceiptAsync(ReceiptPrintJob job, CancellationToken cancellationToken = default);

    /// <summary>Prints any laid-out document, e.g. an X-reading or a test page.</summary>
    Task<PrintResult> PrintTextAsync(ReceiptDocument document, PrinterSettings settings, CancellationToken cancellationToken = default);

    Task<PrintResult> KickDrawerAsync(PrinterSettings settings, CancellationToken cancellationToken = default);

    Task<PrinterStatus> GetStatusAsync(PrinterSettings settings, CancellationToken cancellationToken = default);
}

public sealed record PrinterCapabilities(bool SupportsRawPrinting, bool SupportsDrawer, bool SupportsPrinterSelection);

/// <summary>Per-counter printer settings, taken from the terminal record.</summary>
public sealed record PrinterSettings(PaperWidth PaperWidth, string? PrinterName, bool AutoCut, bool DrawerViaPrinter)
{
    public static readonly PrinterSettings Default = new(PaperWidth.Mm58, null, true, true);

    public int Columns => PaperWidth == PaperWidth.Mm80 ? 48 : 32;
}

public sealed record ReceiptPrintJob(ReceiptDocument Document, PrinterSettings Settings, bool OpenDrawer);

public enum PrinterStatus
{
    Ok,
    Offline,
    OutOfPaper,
    Unsupported,
}

public sealed record PrintResult(PrinterStatus Status, string? Error = null)
{
    public bool Succeeded => Status == PrinterStatus.Ok;

    public static readonly PrintResult Ok = new(PrinterStatus.Ok);
}
