using Contracts.Common;
using Contracts.Shifts;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Pricing;
using UI.Platform;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Shifts;

/// <summary>Count the starting float and open the shift.</summary>
public partial class ShiftOpen
{
    private static readonly string[] Chords = ["Enter", "F9"];
    private readonly int[] _counts = new int[CashMath.Denominations.Count];
    private LastCloseDto? _lastClose;
    private DrawerOpener? _drawer;
    private string? _message;
    private bool _busy;
    private bool _zOpen;

    [Inject] private IOfflineCapability OfflineCapability { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private IOfflineSales? OfflineSales => OfflineCapability.IsOfflineCapable ? Services.GetService<IOfflineSales>() : null;

    protected override bool RequiresShift => false;

    protected override IReadOnlyCollection<string> HotkeyChords => Chords;

    private IReadOnlyList<DenominationCountDto> Counts =>
        CashMath.Denominations.Select((d, i) => new DenominationCountDto(d.Value, d.IsCoin, _counts[i])).ToList();

    private decimal Total => CashMath.Total(Counts);

    /// <summary>End of day runs here when no shift is open (e.g. the last cashier closed without it).</summary>
    private bool CanEndOfDay => Counter.ModeFor(PermissionKey.EndOfDay) != PermissionMode.Denied;

    private string HeaderLine => string.Join(" · ", new[]
    {
        Counter.CounterName,
        Counter.User?.Name ?? "",
        Fmt.DateShort(DateTime.Now),
        Fmt.Time(DateTime.Now),
    }.Where(s => !string.IsNullOrEmpty(s)));

    protected override async Task<bool> OnCounterReadyAsync()
    {
        if (Counter.Shift is not null)
        {
            Nav.NavigateTo(Routes.Checkout, replace: true);
            return false;
        }

        var last = await Shifts.GetLastCloseAsync(Ct);
        _lastClose = last.IsOk ? last.Value : null;
        return true;
    }

    protected override async Task OnHotkeyAsync(string chord)
    {
        if (_drawer?.IsAsking == true || _zOpen)
        {
            return;
        }

        if (chord == "Enter")
        {
            await StartAsync();
        }
        else if (chord == "F9")
        {
            await OpenDrawerAsync();
        }
    }

    private void Step(int index, int delta) => _counts[index] = Math.Max(0, _counts[index] + delta);

    private void SetCount(int index, object? value) =>
        _counts[index] = int.TryParse(value?.ToString(), out var count) ? Math.Clamp(count, 0, 100_000) : 0;

    private async Task OpenDrawerAsync()
    {
        _message = null;
        if (_drawer is not null)
        {
            await _drawer.OpenAsync();
        }
    }

    private void OnDrawerDone(string? message) => _message = message;

    private async Task OnZRanAsync(ZReadingDto reading)
    {
        _zOpen = false;
        var printed = await Printing.PrintZReadingAsync(reading, CancellationToken.None);
        var number = reading.ZCounter.ToString("D4", System.Globalization.CultureInfo.InvariantCulture);
        _message = printed.Succeeded || printed.Status == Platform.PrinterStatus.Unsupported
            ? L["ShiftOpen.ZDone", number]
            : L["ShiftOpen.ZPrintFailed", number];
    }

    private async Task StartAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _message = null;

        // Local-first: open the shift in the local store instantly; the engine syncs it later.
        if (OfflineSales is { } offline)
        {
            var shift = await offline.OpenShiftAsync(new OpenShiftRequest { Counts = Counts, LooseCoins = 0 }, Ct);
            _busy = false;
            Counter.SetShift(shift);
            Cart.Clear();
            Nav.NavigateTo(Routes.Checkout);
            return;
        }

        var result = await Shifts.OpenAsync(new OpenShiftRequest { Counts = Counts, LooseCoins = 0 }, Ct);
        _busy = false;

        if (result.IsOk)
        {
            Counter.SetShift(result.Value);
            Cart.Clear();
            Nav.NavigateTo(Routes.Checkout);
            return;
        }

        switch (result.Status)
        {
            case ApiStatus.Cancelled:
                return;
            case ApiStatus.Conflict:
                // Someone already opened a shift on this counter: reload and carry on.
                var current = await Shifts.GetCurrentAsync(Ct);
                if (current.IsOk)
                {
                    Counter.SetShift(current.Value);
                    Nav.NavigateTo(Routes.Checkout);
                    return;
                }

                _message = result.Problem.Message ?? L["ShiftOpen.AlreadyOpen"];
                return;
            case ApiStatus.Offline:
                _message = L["State.OfflineBody"];
                return;
            default:
                _message = result.Problem.Message ?? L["State.ErrorBody"];
                return;
        }
    }

    private async Task SignOutAsync()
    {
        await Session.SignOutAsync(Ct);
        Nav.NavigateTo(Routes.CounterLogin, replace: true);
    }
}
