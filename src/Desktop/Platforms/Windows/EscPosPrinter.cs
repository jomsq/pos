using System.ComponentModel;
using System.Runtime.InteropServices;
using Desktop.Services;
using UI.Platform;
using UI.Printing;

namespace Desktop.Printing;

/// <summary>
/// Windows receipt printer: sends raw ESC/POS bytes to an installed printer through the spooler (winspool.drv),
/// so any USB/LAN thermal printer with a Windows driver (or the "Generic / Text Only" driver) works.
/// The cash drawer is kicked through the printer's RJ11 port.
/// </summary>
public sealed class EscPosPrinter : IReceiptPrinter
{
    public PrinterCapabilities Capabilities { get; } = new(SupportsRawPrinting: true, SupportsDrawer: true, SupportsPrinterSelection: true);

    public Task<IReadOnlyList<string>> GetPrintersAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<string>>(() => RawPrinter.Enumerate().Select(p => p.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList(), cancellationToken);

    public Task<PrintResult> PrintReceiptAsync(ReceiptPrintJob job, CancellationToken cancellationToken = default) =>
        SendAsync(job.Settings, EscPosEncoder.Encode(job.Document, job.Settings, job.OpenDrawer), "Receipt", cancellationToken);

    public Task<PrintResult> PrintTextAsync(ReceiptDocument document, PrinterSettings settings, CancellationToken cancellationToken = default) =>
        SendAsync(settings, EscPosEncoder.Encode(document, settings, openDrawer: false), "Report", cancellationToken);

    public Task<PrintResult> KickDrawerAsync(PrinterSettings settings, CancellationToken cancellationToken = default) =>
        settings.DrawerViaPrinter
            ? SendAsync(settings, [0x1B, (byte)'@', .. EscPosEncoder.DrawerKick], "Drawer", cancellationToken)
            : Task.FromResult(new PrintResult(PrinterStatus.Unsupported));

    public Task<PrinterStatus> GetStatusAsync(PrinterSettings settings, CancellationToken cancellationToken = default) =>
        Task.Run(() => Check(settings).Status, cancellationToken);

    /// <summary>
    /// The printer to use and its status. The printer picked in Settings › Hardware wins (Offline when it is gone);
    /// with none picked, the one installed receipt printer is used automatically (<see cref="ReceiptPrinterMatch"/>).
    /// Unsupported when there is nothing to print to.
    /// </summary>
    private static (string? Name, PrinterStatus Status) Check(PrinterSettings settings)
    {
        var installed = RawPrinter.Enumerate().ToList();
        var name = string.IsNullOrWhiteSpace(settings.PrinterName)
            ? ReceiptPrinterMatch.Pick(installed.Select(p => p.Name))
            : settings.PrinterName;
        if (name is null)
        {
            return (null, PrinterStatus.Unsupported);
        }

        var printer = installed.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        return (name, printer is null ? PrinterStatus.Offline : printer.Status);
    }

    private async Task<PrintResult> SendAsync(PrinterSettings settings, byte[] bytes, string docName, CancellationToken ct)
    {
        var (resolved, status) = await Task.Run(() => Check(settings), ct);
        if (resolved is not { } name)
        {
            return new PrintResult(PrinterStatus.Unsupported, "No receipt printer found automatically (none or several installed). Pick one in Settings › Hardware.");
        }

        if (status is PrinterStatus.Offline or PrinterStatus.OutOfPaper)
        {
            return new PrintResult(status);
        }

        try
        {
            await Task.Run(() => RawPrinter.Send(name, "Mini Grocery POS " + docName, bytes), ct);
            return PrintResult.Ok;
        }
        catch (Win32Exception ex)
        {
            return new PrintResult(PrinterStatus.Offline, ex.Message);
        }
    }
}

internal sealed record InstalledPrinter(string Name, PrinterStatus Status);

/// <summary>winspool.drv P/Invoke: EnumPrinters for names and status, and a RAW print job for the bytes.</summary>
internal static class RawPrinter
{
    private const uint PrinterEnumLocal = 0x2;
    private const uint PrinterEnumConnections = 0x4;
    private const uint StatusError = 0x2;
    private const uint StatusPaperJam = 0x8;
    private const uint StatusPaperOut = 0x10;
    private const uint StatusPaperProblem = 0x40;
    private const uint StatusOffline = 0x80;
    private const uint StatusNotAvailable = 0x1000;
    private const uint AttributeWorkOffline = 0x400;

    public static IReadOnlyList<InstalledPrinter> Enumerate()
    {
        const uint flags = PrinterEnumLocal | PrinterEnumConnections;
        EnumPrinters(flags, null, 2, IntPtr.Zero, 0, out var needed, out _);
        if (needed == 0)
        {
            return [];
        }

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!EnumPrinters(flags, null, 2, buffer, needed, out _, out var returned))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var size = Marshal.SizeOf<PrinterInfo2>();
            var result = new List<InstalledPrinter>((int)returned);
            for (var i = 0; i < returned; i++)
            {
                var info = Marshal.PtrToStructure<PrinterInfo2>(buffer + (i * size));
                if (string.IsNullOrEmpty(info.pPrinterName))
                {
                    continue;
                }

                result.Add(new InstalledPrinter(info.pPrinterName, ToStatus(info.Status, info.Attributes)));
            }

            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public static void Send(string printerName, string documentName, byte[] bytes)
    {
        if (!OpenPrinter(printerName, out var handle, IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        var unmanaged = Marshal.AllocCoTaskMem(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, unmanaged, bytes.Length);
            var doc = new DocInfo1 { pDocName = documentName, pOutputFile = null, pDataType = "RAW" };
            if (StartDocPrinter(handle, 1, ref doc) == 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                if (!StartPagePrinter(handle))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }

                var ok = WritePrinter(handle, unmanaged, bytes.Length, out var written);
                EndPagePrinter(handle);
                if (!ok || written != bytes.Length)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                }
            }
            finally
            {
                EndDocPrinter(handle);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(unmanaged);
            ClosePrinter(handle);
        }
    }

    private static PrinterStatus ToStatus(uint status, uint attributes)
    {
        if ((status & (StatusPaperOut | StatusPaperProblem | StatusPaperJam)) != 0)
        {
            return PrinterStatus.OutOfPaper;
        }

        if ((status & (StatusOffline | StatusNotAvailable | StatusError)) != 0 || (attributes & AttributeWorkOffline) != 0)
        {
            return PrinterStatus.Offline;
        }

        return PrinterStatus.Ok;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DocInfo1
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pOutputFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string pDataType;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PrinterInfo2
    {
        public string? pServerName;
        public string? pPrinterName;
        public string? pShareName;
        public string? pPortName;
        public string? pDriverName;
        public string? pComment;
        public string? pLocation;
        public IntPtr pDevMode;
        public string? pSepFile;
        public string? pPrintProcessor;
        public string? pDatatype;
        public string? pParameters;
        public IntPtr pSecurityDescriptor;
        public uint Attributes;
        public uint Priority;
        public uint DefaultPriority;
        public uint StartTime;
        public uint UntilTime;
        public uint Status;
        public uint cJobs;
        public uint AveragePPM;
    }

    [DllImport("winspool.drv", EntryPoint = "EnumPrintersW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumPrinters(uint flags, string? name, uint level, IntPtr pPrinterEnum, uint cbBuf, out uint pcbNeeded, out uint pcReturned);

    [DllImport("winspool.drv", EntryPoint = "OpenPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool ClosePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", EntryPoint = "StartDocPrinterW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int StartDocPrinter(IntPtr hPrinter, int level, ref DocInfo1 pDocInfo);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndDocPrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool StartPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool EndPagePrinter(IntPtr hPrinter);

    [DllImport("winspool.drv", SetLastError = true)]
    private static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);
}
