using Microsoft.JSInterop;
using UI.Platform;

namespace Desktop.Services;

/// <summary>
/// Prints labels and purchase orders inside the BlazorWebView with the same hidden-iframe approach as the web host
/// (_content/UI/js/print.js): window.print() opens the WebView2 print dialog on Windows. The document's @page rule
/// sets the paper size; pick the label printer or A4 printer in the dialog.
/// </summary>
public sealed class WebViewDocumentPrinter(IJSRuntime js) : IDocumentPrinter, IAsyncDisposable
{
    private Task<IJSObjectReference>? _module;

    private Task<IJSObjectReference> Module => _module ??= js.InvokeAsync<IJSObjectReference>("import", "./_content/UI/js/print.js").AsTask();

    public async Task<PrintResult> PrintHtmlAsync(string html, PrintPageSize size, CancellationToken cancellationToken = default)
    {
        try
        {
            var module = await Module;
            var ok = await module.InvokeAsync<bool>("printHtml", cancellationToken, html, PrintPageSizes.Css(size));
            return ok ? PrintResult.Ok : new PrintResult(PrinterStatus.Offline);
        }
        catch (JSException ex)
        {
            return new PrintResult(PrinterStatus.Offline, ex.Message);
        }
        catch (JSDisconnectedException)
        {
            // web view closing
            return new PrintResult(PrinterStatus.Offline);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is { IsCompletedSuccessfully: true })
        {
            try
            {
                await (await _module).DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // web view closing
            }
        }
    }
}
