using UI.Platform;

namespace Web.Platform;

/// <summary>On the web: keyboard-wedge scanner, browser printing, no drawer.</summary>
public sealed class BrowserHardwareStatus(INetworkStatus network) : IHardwareStatus
{
    public Task<IReadOnlyList<HardwareItem>> GetAsync(PrinterSettings settings, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<HardwareItem>>(
        [
            new HardwareItem(HardwareKind.Scanner, HardwareState.KeyboardInput),
            new HardwareItem(HardwareKind.Printer, HardwareState.BrowserPrint, settings.PaperWidth == Contracts.Common.PaperWidth.Mm80 ? "80mm" : "58mm"),
            new HardwareItem(HardwareKind.Drawer, HardwareState.NotAvailable),
            new HardwareItem(HardwareKind.Network, network.IsOnline ? HardwareState.Online : HardwareState.Offline),
        ]);
}

public sealed class WebAppInfo : IAppInfo
{
    public string Version { get; } = typeof(WebAppInfo).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

    public string PlatformName => "Web";

    public bool IsDesktop => false;
}
