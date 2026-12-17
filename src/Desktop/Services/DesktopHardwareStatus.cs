using UI.Platform;
using IAppInfo = UI.Platform.IAppInfo;

namespace Desktop.Services;

/// <summary>Scanner in keyboard mode, the ESC/POS printer status, drawer through the printer, network.</summary>
public sealed class DesktopHardwareStatus(IReceiptPrinter printer, INetworkStatus network) : IHardwareStatus
{
    public async Task<IReadOnlyList<HardwareItem>> GetAsync(PrinterSettings settings, CancellationToken cancellationToken = default)
    {
        var width = settings.PaperWidth == Contracts.Common.PaperWidth.Mm80 ? "80mm" : "58mm";
        HardwareItem printerItem;
        if (!printer.Capabilities.SupportsRawPrinting)
        {
            printerItem = new HardwareItem(HardwareKind.Printer, HardwareState.NotAvailable);
        }
        else
        {
            // With no printer picked, the printer finds the installed receipt printer itself (Unsupported if none).
            var status = await printer.GetStatusAsync(settings, cancellationToken);
            printerItem = status switch
            {
                PrinterStatus.Ok => new HardwareItem(HardwareKind.Printer, HardwareState.Ready, width),
                PrinterStatus.OutOfPaper => new HardwareItem(HardwareKind.Printer, HardwareState.OutOfPaper),
                PrinterStatus.Offline => new HardwareItem(HardwareKind.Printer, HardwareState.Offline),
                _ when string.IsNullOrWhiteSpace(settings.PrinterName) => new HardwareItem(HardwareKind.Printer, HardwareState.NotConfigured),
                _ => new HardwareItem(HardwareKind.Printer, HardwareState.NotAvailable),
            };
        }

        var drawer = !printer.Capabilities.SupportsDrawer
            ? HardwareState.NotAvailable
            : settings.DrawerViaPrinter && printerItem.State != HardwareState.NotConfigured ? HardwareState.ViaPrinter : HardwareState.NotConfigured;

        return
        [
            new HardwareItem(HardwareKind.Scanner, HardwareState.KeyboardInput),
            printerItem,
            new HardwareItem(HardwareKind.Drawer, drawer),
            new HardwareItem(HardwareKind.Network, network.IsOnline ? HardwareState.Online : HardwareState.Offline),
        ];
    }
}

public sealed class DesktopAppInfo : IAppInfo
{
    public string Version => AppInfo.Current.VersionString;

    public string PlatformName => DeviceInfo.Current.Platform == DevicePlatform.WinUI ? "Windows" : "macOS";

    public bool IsDesktop => true;
}
