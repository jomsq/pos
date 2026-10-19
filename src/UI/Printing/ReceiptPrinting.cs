using Contracts.EServices;
using Contracts.Sales;
using Contracts.Shifts;
using UI.Platform;
using UI.Services.Counter;

namespace UI.Printing;

/// <summary>Lays out and prints receipts and readings with this counter's printer settings, and records the outcome.</summary>
public sealed class ReceiptPrinting(IReceiptPrinter printer, ReceiptLayout layout, CounterSession session)
{
    public PrinterCapabilities Capabilities => printer.Capabilities;

    public string MethodName(Contracts.Common.PaymentMethod method) => layout.MethodName(method);

    public string EServiceName(EServiceType type) => layout.EServiceName(type);

    public string NetworkName(MobileNetwork network) => layout.NetworkName(network);

    public ReceiptDocument Layout(ReceiptDto receipt, Contracts.Common.PaperWidth width) =>
        layout.BuildReceipt(receipt, width, receipt.ReprintCount > 0, session.Store.VatRate);

    public async Task<PrintResult> PrintReceiptAsync(ReceiptDto receipt, bool openDrawer, CancellationToken ct = default)
    {
        var settings = session.Printer;
        var document = layout.BuildReceipt(receipt, settings.PaperWidth, receipt.ReprintCount > 0, session.Store.VatRate);
        var kick = openDrawer && settings.DrawerViaPrinter && printer.Capabilities.SupportsDrawer;
        var result = await RunAsync(() => printer.PrintReceiptAsync(new ReceiptPrintJob(document, settings, kick), ct));
        session.ReportPrint(result);
        return result;
    }

    public async Task<PrintResult> PrintXReadingAsync(XReadingDto reading, decimal? counted, decimal? variance, CancellationToken ct = default)
    {
        var settings = session.Printer;
        var document = layout.BuildXReading(reading, session.Header, counted, variance, settings.PaperWidth);
        var result = await RunAsync(() => printer.PrintTextAsync(document, settings, ct));
        session.ReportPrint(result);
        return result;
    }

    public ReceiptDocument LayoutRefund(RefundDto refund, Contracts.Common.PaperWidth width, bool reprint = false) =>
        layout.BuildRefundSlip(refund, width, reprint, session.Store.VatRate);

    public ReceiptDocument LayoutZReading(ZReadingDto reading, Contracts.Common.PaperWidth width) => layout.BuildZReading(reading, width);

    /// <summary>Prints the refund slip; a cash refund also opens the drawer (when the printer drives it).</summary>
    public async Task<PrintResult> PrintRefundSlipAsync(RefundDto refund, bool openDrawer, bool reprint = false, CancellationToken ct = default)
    {
        var settings = session.Printer;
        var document = layout.BuildRefundSlip(refund, settings.PaperWidth, reprint, session.Store.VatRate);
        var kick = openDrawer && settings.DrawerViaPrinter && printer.Capabilities.SupportsDrawer;
        var result = await RunAsync(() => printer.PrintReceiptAsync(new ReceiptPrintJob(document, settings, kick), ct));
        session.ReportPrint(result);
        return result;
    }

    /// <summary>Prints the paid-out slip and opens the drawer (when the printer drives it).</summary>
    public async Task<PrintResult> PrintPaidOutAsync(PaidOutDto paidOut, bool openDrawer, CancellationToken ct = default)
    {
        var settings = session.Printer;
        var document = layout.BuildPaidOutSlip(paidOut, session.Header, settings.PaperWidth);
        var kick = openDrawer && settings.DrawerViaPrinter && printer.Capabilities.SupportsDrawer;
        var result = await RunAsync(() => printer.PrintReceiptAsync(new ReceiptPrintJob(document, settings, kick), ct));
        session.ReportPrint(result);
        return result;
    }

    public ReceiptDocument LayoutEServiceSlip(EServiceDto eservice, Contracts.Common.PaperWidth width, bool reprint = false) =>
        layout.BuildEServiceSlip(eservice, session.Header, width, reprint);

    /// <summary>Prints the e-service slip ("NOT A SALES INVOICE"). The drawer is opened separately with <see cref="KickDrawerAsync"/>.</summary>
    public async Task<PrintResult> PrintEServiceSlipAsync(EServiceDto eservice, bool reprint = false, CancellationToken ct = default)
    {
        var settings = session.Printer;
        var document = layout.BuildEServiceSlip(eservice, session.Header, settings.PaperWidth, reprint);
        var result = await RunAsync(() => printer.PrintReceiptAsync(new ReceiptPrintJob(document, settings, OpenDrawer: false), ct));
        session.ReportPrint(result);
        return result;
    }

    public async Task<PrintResult> PrintZReadingAsync(ZReadingDto reading, CancellationToken ct = default)
    {
        var settings = session.Printer;
        var document = layout.BuildZReading(reading, settings.PaperWidth);
        var result = await RunAsync(() => printer.PrintTextAsync(document, settings, ct));
        session.ReportPrint(result);
        return result;
    }

    public Task<PrintResult> PrintTestAsync(PrinterSettings settings, string storeName, string terminalCode, CancellationToken ct = default)
    {
        var document = layout.BuildTestPage(storeName, terminalCode, settings.PaperWidth, DateTime.Now);
        return RunAsync(() => printer.PrintTextAsync(document, settings, ct));
    }

    public Task<PrintResult> KickDrawerAsync(CancellationToken ct = default) =>
        RunAsync(() => printer.KickDrawerAsync(session.Printer, ct));

    public async Task<PrinterStatus> RefreshStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var status = await printer.GetStatusAsync(session.Printer, ct);
            session.ReportPrinterStatus(status);
            return status;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return session.PrinterStatus;
        }
    }

    private static async Task<PrintResult> RunAsync(Func<Task<PrintResult>> print)
    {
        try
        {
            return await print();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // A printer failure must never lose the sale: report it and let the cashier reprint.
            return new PrintResult(PrinterStatus.Offline, ex.Message);
        }
    }
}
