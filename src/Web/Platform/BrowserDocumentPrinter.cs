using Microsoft.JSInterop;
using UI.Platform;

namespace Web.Platform;

/// <summary>
/// Prints labels and purchase orders with the browser print dialog (hidden iframe, pos-web.js printHtml).
/// The document's own @page rule sets the paper; the user picks the printer in the dialog.
/// </summary>
public sealed class BrowserDocumentPrinter(WebJs js) : IDocumentPrinter
{
    public async Task<PrintResult> PrintHtmlAsync(string html, PrintPageSize size, CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await js.Web;
            var ok = await module.InvokeAsync<bool>("printHtml", cancellationToken, html, PrintPageSizes.Css(size));
            return ok ? PrintResult.Ok : new PrintResult(PrinterStatus.Offline);
        }
        catch (JSException ex)
        {
            return new PrintResult(PrinterStatus.Offline, ex.Message);
        }
    }
}
