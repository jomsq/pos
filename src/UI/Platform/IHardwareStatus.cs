namespace UI.Platform;

/// <summary>Counter hardware shown on the login screen and in the checkout status bar.</summary>
public interface IHardwareStatus
{
    Task<IReadOnlyList<HardwareItem>> GetAsync(PrinterSettings settings, CancellationToken cancellationToken = default);
}

public enum HardwareKind
{
    Scanner,
    Printer,
    Drawer,
    Network,
}

public enum HardwareState
{
    Ready,
    KeyboardInput,
    BrowserPrint,
    NotConfigured,
    NotAvailable,
    ViaPrinter,
    Offline,
    OutOfPaper,
    Online,
}

/// <summary>Detail is a non-translated value such as "58mm" or a printer name.</summary>
public sealed record HardwareItem(HardwareKind Kind, HardwareState State, string? Detail = null)
{
    public bool IsOk => State is HardwareState.Ready or HardwareState.KeyboardInput or HardwareState.BrowserPrint
        or HardwareState.ViaPrinter or HardwareState.Online;
}
