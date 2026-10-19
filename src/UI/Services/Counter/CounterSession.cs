using Contracts.Auth;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Settings;
using Contracts.Shifts;
using Microsoft.Extensions.DependencyInjection;
using Pricing;
using UI.Platform;
using UI.Services.Api;
using UI.Services.Auth;

namespace UI.Services.Counter;

/// <summary>Everything the counter screens share: terminal, open shift, store settings, permissions, last receipt, printer state.</summary>
public sealed class CounterSession(
    ITerminalClient terminals,
    ISettingsClient settings,
    IShiftClient shifts,
    IOfflineCapability offlineCapability,
    IServiceProvider services)
{
    public SessionUser? User { get; private set; }

    public TerminalDto? Terminal { get; private set; }

    public ShiftDto? Shift { get; private set; }

    public StoreSettingsDto Store { get; private set; } = new();

    public IReadOnlyList<PermissionDto> Permissions { get; private set; } = [];

    public bool IsLoaded { get; private set; }

    public ReceiptDto? LastReceipt { get; private set; }

    /// <summary>Result of the last print, shown on the receipt screen and as the checkout toast.</summary>
    public PrintResult? LastPrint { get; private set; }

    public PrinterStatus PrinterStatus { get; private set; } = PrinterStatus.Ok;

    public event Action? Changed;

    public PricingRates Rates => new(Store.VatRate, Store.ScPwdRate, Store.BnpcRate);

    public PrinterSettings Printer => Terminal is null
        ? PrinterSettings.Default
        : new PrinterSettings(Terminal.PaperWidth, Terminal.PrinterName, Terminal.AutoCut, Terminal.DrawerViaPrinter);

    public string CounterName => Terminal?.Name ?? "";

    public string TerminalCode => Terminal?.Code ?? "";

    /// <summary>Loads terminal, settings, permissions and the open shift. Returns Ok, Offline or Error.</summary>
    public async Task<ApiStatus> LoadAsync(SessionUser user, CancellationToken ct = default)
    {
        User = user;

        // Local-first: an offline-capable counter opens from its cached catalog (kept fresh by the sync engine),
        // so it needs no network to sign in and sell. Falls back to the online path if the cache is not ready yet.
        if (offlineCapability.IsOfflineCapable
            && services.GetService<IOfflineCatalog>() is { } offline
            && await LoadFromCacheAsync(offline, ct))
        {
            return ApiStatus.Ok;
        }

        var terminalTask = terminals.GetCurrentAsync(ct);
        var storeTask = settings.GetStoreAsync(ct);
        var permissionsTask = settings.GetPermissionsAsync(ct);
        var shiftTask = shifts.GetCurrentAsync(ct);
        await Task.WhenAll(terminalTask, storeTask, permissionsTask, shiftTask);

        var terminal = terminalTask.Result;
        var store = storeTask.Result;
        var permissions = permissionsTask.Result;
        var shift = shiftTask.Result;

        if (terminal.IsOk)
        {
            Terminal = terminal.Value;
        }

        if (store.IsOk)
        {
            Store = store.Value!;
        }

        if (permissions.IsOk)
        {
            Permissions = permissions.Value!;
        }

        if (shift.IsOk)
        {
            Shift = shift.Value;
        }
        else if (shift.Status == ApiStatus.NoContent)
        {
            Shift = null;
        }

        var all = new[] { terminal.Status, store.Status, permissions.Status, shift.Status };
        if (all.Contains(ApiStatus.Cancelled))
        {
            return ApiStatus.Cancelled;
        }

        if (all.Contains(ApiStatus.Offline))
        {
            return ApiStatus.Offline;
        }

        if (!store.IsOk || !(shift.IsOk || shift.Status == ApiStatus.NoContent))
        {
            return store.IsOk ? shift.Status : store.Status;
        }

        IsLoaded = true;
        Changed?.Invoke();
        return ApiStatus.Ok;
    }

    /// <summary>Opens the counter from the local cache. Returns false when the cache is not ready (first run).</summary>
    private async Task<bool> LoadFromCacheAsync(IOfflineCatalog offline, CancellationToken ct)
    {
        var terminal = await offline.GetTerminalAsync(ct);
        var store = await offline.GetSettingsAsync(ct);
        if (terminal is null || store is null)
        {
            return false;
        }

        Terminal = terminal;
        Store = store;
        Permissions = await offline.GetPermissionsAsync(ct);
        Shift = await offline.GetOpenShiftAsync(ct);
        IsLoaded = true;
        Changed?.Invoke();
        return true;
    }

    public void SetShift(ShiftDto? shift)
    {
        Shift = shift;
        Changed?.Invoke();
    }

    public void SetTerminal(TerminalDto terminal)
    {
        Terminal = terminal;
        Changed?.Invoke();
    }

    public void SetLastReceipt(ReceiptDto receipt)
    {
        LastReceipt = receipt;
        Changed?.Invoke();
    }

    public void ReportPrint(PrintResult result)
    {
        LastPrint = result;
        PrinterStatus = result.Status;
        Changed?.Invoke();
    }

    public void ReportPrinterStatus(PrinterStatus status)
    {
        if (PrinterStatus == status)
        {
            return;
        }

        PrinterStatus = status;
        Changed?.Invoke();
    }

    /// <summary>What the signed-in role may do: Allowed, needs a manager PIN, or Denied. Owners can do everything.</summary>
    public PermissionMode ModeFor(PermissionKey key) =>
        User is null ? PermissionMode.Denied : PermissionRules.Resolve(User.Role, Permissions, key);

    /// <summary>Highest manual discount the signed-in user (or their approving manager) can give.</summary>
    public decimal ManualDiscountCap => User?.Role == UserRole.Owner ? 1m : Store.ManagerManualDiscountMax;

    /// <summary>Receipt header from the store settings, for the X-reading printout.</summary>
    public ReceiptHeaderDto Header => new(
        Store.StoreName,
        Store.OperatorName,
        Store.Address,
        Store.VatRegTin,
        Terminal?.MachineId,
        Terminal?.SerialNo,
        Terminal?.PtuNo,
        Store.PosProviderName,
        Store.AccreditationNo,
        Store.ReceiptFooter);

    public void Reset()
    {
        User = null;
        Terminal = null;
        Shift = null;
        Store = new StoreSettingsDto();
        Permissions = [];
        IsLoaded = false;
        LastReceipt = null;
        LastPrint = null;
        Changed?.Invoke();
    }
}
