using Microsoft.Extensions.Localization;
using UI.Platform;
using UI.Resources;

namespace UI.Components;

/// <summary>Display text for hardware status items.</summary>
public static class HardwareText
{
    public static string Label(IStringLocalizer<Strings> l, HardwareKind kind, bool shortForm = false) => kind switch
    {
        HardwareKind.Scanner => shortForm ? l["Hw.ScannerShort"] : l["Hw.Scanner"],
        HardwareKind.Printer => shortForm ? l["Hw.PrinterShort"] : l["Hw.Printer"],
        HardwareKind.Drawer => shortForm ? l["Hw.DrawerShort"] : l["Hw.Drawer"],
        _ => l["Hw.Network"],
    };

    public static string State(IStringLocalizer<Strings> l, HardwareItem item)
    {
        string text = item.State switch
        {
            HardwareState.Ready => l["Hw.Ready"],
            HardwareState.KeyboardInput => l["Hw.KeyboardInput"],
            HardwareState.BrowserPrint => l["Hw.BrowserPrint"],
            HardwareState.NotConfigured => l["Hw.NotConfigured"],
            HardwareState.NotAvailable => l["Hw.NotAvailable"],
            HardwareState.ViaPrinter => l["Hw.ViaPrinter"],
            HardwareState.Offline => l["Hw.Offline"],
            HardwareState.OutOfPaper => l["Hw.OutOfPaper"],
            _ => l["Hw.Online"],
        };
        return string.IsNullOrWhiteSpace(item.Detail) ? text : text + " · " + item.Detail;
    }
}
