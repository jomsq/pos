namespace UI.Platform;

/// <summary>
/// Prints a complete HTML document (labels, purchase orders) with the system print dialog.
/// The HTML is built in src/UI (see <see cref="Printing.DocumentLayout"/>) with exact mm sizes and an @page rule;
/// every text value in it is HTML-encoded. Web: hidden iframe + window.print(). Desktop: the same inside the BlazorWebView.
/// </summary>
public interface IDocumentPrinter
{
    Task<PrintResult> PrintHtmlAsync(string html, PrintPageSize size, CancellationToken cancellationToken = default);
}

/// <summary>Paper the document is laid out for.</summary>
public enum PrintPageSize
{
    /// <summary>38 × 25 mm label roll (thermal label printer), one label per page.</summary>
    Label38x25,

    /// <summary>50 × 30 mm label roll, one label per page.</summary>
    Label50x30,

    A4,

    Letter,
}

public static class PrintPageSizes
{
    /// <summary>Value for the CSS <c>@page { size: … }</c> rule.</summary>
    public static string Css(PrintPageSize size) => size switch
    {
        PrintPageSize.Label38x25 => "38mm 25mm",
        PrintPageSize.Label50x30 => "50mm 30mm",
        PrintPageSize.Letter => "letter",
        _ => "A4",
    };
}
