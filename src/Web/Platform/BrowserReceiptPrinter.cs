using Microsoft.JSInterop;
using UI.Platform;
using UI.Printing;

namespace Web.Platform;

/// <summary>
/// Prints receipts with the browser print dialog (hidden iframe, 58/80 mm @page size).
/// The browser cannot open a cash drawer or read printer status.
/// </summary>
public sealed class BrowserReceiptPrinter(WebJs js) : IReceiptPrinter
{
    public PrinterCapabilities Capabilities { get; } = new(SupportsRawPrinting: false, SupportsDrawer: false, SupportsPrinterSelection: false);

    public Task<IReadOnlyList<string>> GetPrintersAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task<PrintResult> PrintReceiptAsync(ReceiptPrintJob job, CancellationToken cancellationToken = default) =>
        PrintAsync(job.Document, cancellationToken);

    public Task<PrintResult> PrintTextAsync(ReceiptDocument document, PrinterSettings settings, CancellationToken cancellationToken = default) =>
        PrintAsync(document, cancellationToken);

    public Task<PrintResult> KickDrawerAsync(PrinterSettings settings, CancellationToken cancellationToken = default) =>
        Task.FromResult(new PrintResult(PrinterStatus.Unsupported));

    public Task<PrinterStatus> GetStatusAsync(PrinterSettings settings, CancellationToken cancellationToken = default) =>
        Task.FromResult(PrinterStatus.Ok);

    private async Task<PrintResult> PrintAsync(ReceiptDocument document, CancellationToken ct)
    {
        var payload = new
        {
            widthMm = document.PaperWidth == Contracts.Common.PaperWidth.Mm80 ? 80 : 58,
            lines = document.Lines.Select(l => new
            {
                kind = l.Kind.ToString(),
                left = l.Left,
                right = l.Right,
                align = l.Align.ToString(),
                bold = l.Bold,
                size = l.Size.ToString(),
                bars = l.Kind == ReceiptLineKind.Barcode
                    ? Code39.Encode(l.Left).Select(e => new object[] { e.Width, e.IsBar }).ToArray()
                    : null,
            }).ToArray(),
        };

        try
        {
            var module = await js.Web;
            var ok = await module.InvokeAsync<bool>("printDocument", ct, payload);
            return ok ? PrintResult.Ok : new PrintResult(PrinterStatus.Offline);
        }
        catch (JSException ex)
        {
            return new PrintResult(PrinterStatus.Offline, ex.Message);
        }
    }
}
