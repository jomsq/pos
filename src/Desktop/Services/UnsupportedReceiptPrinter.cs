using UI.Platform;
using UI.Printing;

namespace Desktop.Services;

/// <summary>macOS: no ESC/POS printing in phase 1. Sales still work; receipts can be reprinted from Windows.</summary>
public sealed class UnsupportedReceiptPrinter : IReceiptPrinter
{
    private static readonly PrintResult Unsupported = new(PrinterStatus.Unsupported);

    public PrinterCapabilities Capabilities { get; } = new(SupportsRawPrinting: false, SupportsDrawer: false, SupportsPrinterSelection: false);

    public Task<IReadOnlyList<string>> GetPrintersAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<PrintResult> PrintReceiptAsync(ReceiptPrintJob job, CancellationToken cancellationToken = default) => Task.FromResult(Unsupported);

    public Task<PrintResult> PrintTextAsync(ReceiptDocument document, PrinterSettings settings, CancellationToken cancellationToken = default) => Task.FromResult(Unsupported);

    public Task<PrintResult> KickDrawerAsync(PrinterSettings settings, CancellationToken cancellationToken = default) => Task.FromResult(Unsupported);

    public Task<PrinterStatus> GetStatusAsync(PrinterSettings settings, CancellationToken cancellationToken = default) => Task.FromResult(PrinterStatus.Unsupported);
}
