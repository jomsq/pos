using Contracts.Common;
using Contracts.Shifts;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Pricing;
using UI.Components;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Shifts;

/// <summary>
/// Blind cash count, X-reading, variance and shift close. The Z tab (end of day) previews the Z-reading and closes the
/// shift and runs the Z-reading in one go: close → print X → run Z (manager PIN when needed) → print Z → sign out.
/// </summary>
public partial class ShiftClose
{
    private static readonly string[] Chords = ["F11", "Escape"];
    private readonly int[] _counts = new int[CashMath.Denominations.Count];
    private string _looseText = "0";
    private string? _note;
    private string _floatText = "";
    private XReadingDto? _reading;
    private bool _revealed;
    private bool _busy;
    private bool _asking;
    private bool _askingZ;
    private bool _closedAwaitingZ;
    private string? _error;
    private string _tab = "x";
    private ZReadingDto? _zPreview;
    private ApiStatus? _zStatus;
    private string? _zProblem;
    private IReadOnlyList<PaidOutDto> _paidOuts = [];

    /// <summary>"z" opens the end-of-day tab (Counter menu › End of day).</summary>
    [SupplyParameterFromQuery(Name = "tab")] public string? Tab { get; set; }

    [Inject] private IShiftClient Shifts { get; set; } = default!;

    [Inject] private ReceiptPrinting Printing { get; set; } = default!;

    [Inject] private IOfflineCapability OfflineCapability { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private bool OfflineCapable => OfflineCapability.IsOfflineCapable;

    private IOfflineSales? OfflineSales => OfflineCapable ? Services.GetService<IOfflineSales>() : null;

    protected override IReadOnlyCollection<string> HotkeyChords => Chords;

    private IReadOnlyList<DenominationCountDto> Counts =>
        CashMath.Denominations.Select((d, i) => new DenominationCountDto(d.Value, d.IsCoin, _counts[i])).ToList();

    private decimal Loose => Fmt.ParseDecimal(_looseText) is { } v && v >= 0 ? v : 0m;

    public decimal Counted => CashMath.Total(Counts, Loose);

    private decimal Variance => _reading is null ? 0 : CashMath.Variance(Counted, _reading.ExpectedCash);

    private bool NeedsApproval => CashMath.ShortageNeedsApproval(Variance, Counter.Store.ShortageApprovalThreshold);

    private decimal? FloatLeft => Fmt.ParseDecimal(_floatText) is { } v && v >= 0 && v <= Counted ? v : null;

    private bool CanEndOfDay => Counter.ModeFor(PermissionKey.EndOfDay) != PermissionMode.Denied;

    private string CloseText => _tab == "z"
        ? L["ShiftClose.CloseAndZ"]
        : NeedsApproval ? L["ShiftClose.CloseWithPin"] : L["ShiftClose.Close"];

    /// <summary>"Paid out · ice delivery" for a single paid-out, "Paid outs (3)" for several.</summary>
    private string PaidOutLabel => _paidOuts.Count switch
    {
        0 => L["Shift.PaidOuts"],
        1 => L["ShiftClose.PaidOutOne", _paidOuts[0].Description],
        _ => L["ShiftClose.PaidOutMany", _paidOuts.Count],
    };

    private string VarianceClass => Variance < 0 ? "short" : Variance > 0 ? "over" : "even";

    private string VarianceTitle => Variance < 0 ? L["ShiftClose.Short"] : Variance > 0 ? L["ShiftClose.Over"] : L["ShiftClose.Even"];

    private string VarianceBody => Variance < 0
        ? L["ShiftClose.ShortBody", Fmt.Peso(Counter.Store.ShortageApprovalThreshold)]
        : Variance > 0 ? L["ShiftClose.OverBody"] : L["ShiftClose.EvenBody"];

    private string HeaderLine
    {
        get
        {
            var shift = Counter.Shift;
            if (shift is null)
            {
                return "";
            }

            return L["ShiftClose.Sub", shift.Number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), shift.CashierName, Fmt.Time(shift.OpenedAt), Counter.CounterName];
        }
    }

    private static string SiRange(XReadingDto r) => r.FirstSiNo is null ? "-" : r.FirstSiNo + " - " + (r.LastSiNo ?? r.FirstSiNo);

    protected override Task<bool> OnCounterReadyAsync()
    {
        if (!Cart.IsEmpty)
        {
            Nav.NavigateTo(Routes.Checkout, replace: true);
            return Task.FromResult(false);
        }

        _tab = Tab == "z" && CanEndOfDay ? "z" : "x";
        return Task.FromResult(true);
    }

    private async Task SelectTabAsync(string tab)
    {
        _tab = tab == "z" && CanEndOfDay ? "z" : "x";
        if (_tab == "z" && _revealed && _zPreview is null)
        {
            await LoadZPreviewAsync();
        }
    }

    /// <summary>GET /api/z-readings/preview: what the Z-reading would show now (works while the shift is open).</summary>
    private async Task LoadZPreviewAsync()
    {
        _zStatus = null;
        _zProblem = null;
        var result = await Shifts.PreviewZReadingAsync(null, Ct);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _zPreview = result.Value;
        }
        else
        {
            _zStatus = result.Status;
            _zProblem = result.Problem.Message;
        }
    }

    protected override async Task OnHotkeyAsync(string chord)
    {
        if (_asking || _askingZ)
        {
            return;
        }

        if (chord == "F11" && _revealed)
        {
            await PrintAsync();
        }
        else if (chord == "Escape")
        {
            Back();
        }
    }

    private void SetCount(int index, object? value) =>
        _counts[index] = int.TryParse(value?.ToString(), out var count) ? Math.Clamp(count, 0, 100_000) : 0;

    private async Task RevealAsync()
    {
        if (Counter.Shift is null)
        {
            return;
        }

        _busy = true;
        _error = null;

        // Local-first: compute the X-reading from the local store (provisional until the shift's ops sync).
        if (OfflineSales is { } offline)
        {
            _reading = await offline.GetLocalXReadingAsync(Counter.Shift.Id, Ct);
            _busy = false;
            _revealed = true;
            _paidOuts = [];
            if (string.IsNullOrEmpty(_floatText))
            {
                _floatText = Math.Min(_reading.OpeningFloat, Counted).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            }

            return;
        }

        var result = await Shifts.GetXReadingAsync(Counter.Shift.Id, Ct);
        _busy = false;
        if (!result.IsOk)
        {
            if (result.Status != ApiStatus.Cancelled)
            {
                _error = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"];
            }

            return;
        }

        _reading = result.Value;
        _revealed = true;
        var paidOuts = await Shifts.GetPaidOutsAsync(Counter.Shift?.Id, Ct);
        _paidOuts = paidOuts.IsOk ? paidOuts.Value! : [];
        if (_tab == "z")
        {
            await LoadZPreviewAsync();
        }

        if (string.IsNullOrEmpty(_floatText))
        {
            _floatText = Math.Min(_reading!.OpeningFloat, Counted).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    private void Recount()
    {
        _revealed = false;
        _error = null;
    }

    private async Task PrintAsync()
    {
        if (_reading is null)
        {
            return;
        }

        _error = null;
        var printed = await Printing.PrintXReadingAsync(_reading, Counted, Variance, Ct);
        if (!printed.Succeeded && printed.Status != Platform.PrinterStatus.Unsupported)
        {
            _error = L["ShiftClose.PrintFailed"];
        }
    }

    private async Task CloseAsync()
    {
        if (_reading is null || FloatLeft is null)
        {
            return;
        }

        if (NeedsApproval)
        {
            _asking = true;
            return;
        }

        await SubmitAsync(null);
    }

    private async Task OnApprovedAsync(ApprovalOutcome outcome)
    {
        _asking = false;
        await SubmitAsync(outcome.Token, outcome.OfflineApproverId);
    }

    private async Task SubmitAsync(string? approvalToken, Guid? offlineApproverId = null)
    {
        if (Counter.Shift is null || FloatLeft is not { } floatLeft)
        {
            return;
        }

        _busy = true;
        _error = null;
        var request = new CloseShiftRequest
        {
            Counts = Counts,
            LooseCoins = Loose,
            FloatLeft = floatLeft,
            Note = string.IsNullOrWhiteSpace(_note) ? null : _note.Trim(),
            ApprovalToken = approvalToken,
            OfflineApproverId = offlineApproverId,
        };

        // Local-first: queue the close; the server finalises the reading on sync. The Z-reading stays online-only.
        if (OfflineSales is { } offline)
        {
            var localClose = await offline.CloseShiftAsync(Counter.Shift.Id, request, Ct);
            _busy = false;
            await Printing.PrintXReadingAsync(localClose.Reading, localClose.CountedCash, localClose.Variance, CancellationToken.None);
            Counter.SetShift(null);
            await SignOutAsync();
            return;
        }

        var result = await Shifts.CloseAsync(Counter.Shift.Id, request, Ct);
        _busy = false;
        if (!result.IsOk)
        {
            if (result.Status != ApiStatus.Cancelled)
            {
                _error = result.Status switch
                {
                    ApiStatus.Offline => L["State.OfflineBody"],
                    ApiStatus.Forbidden => result.Problem.Message ?? L["ShiftClose.NeedsPin"],
                    _ => result.Problem.Message ?? L["State.ErrorBody"],
                };
            }

            return;
        }

        var response = result.Value!;
        await Printing.PrintXReadingAsync(response.Reading, response.CountedCash, response.Variance, CancellationToken.None);
        Counter.SetShift(null);
        if (_tab == "z")
        {
            _closedAwaitingZ = true;
            await RunZAfterCloseAsync();
            return;
        }

        await SignOutAsync();
    }

    /// <summary>The shift is closed: run the Z-reading (asking a manager first when the role needs a PIN).</summary>
    private async Task RunZAfterCloseAsync()
    {
        _error = null;
        if (Counter.ModeFor(PermissionKey.EndOfDay) == PermissionMode.Pin)
        {
            _askingZ = true;
            return;
        }

        await RunZAsync(null);
    }

    private async Task OnZApprovedAsync(ApprovalOutcome outcome)
    {
        _askingZ = false;
        await RunZAsync(outcome.Token);
    }

    private void OnZPinCancelled()
    {
        _askingZ = false;
        _error = L["ShiftClose.ZNotRun"];
    }

    private async Task RunZAsync(string? approvalToken)
    {
        _busy = true;
        var result = await Shifts.RunZReadingAsync(new RunZReadingRequest(null, approvalToken), CancellationToken.None);
        _busy = false;
        if (!result.IsOk)
        {
            _error = result.Status switch
            {
                ApiStatus.Offline => L["State.OfflineBody"],
                ApiStatus.Forbidden => result.Problem.Message ?? L["ZRun.Forbidden"],
                _ => result.Problem.Message ?? L["State.ErrorBody"],
            };
            return;
        }

        await Printing.PrintZReadingAsync(result.Value!, CancellationToken.None);
        await SignOutAsync();
    }

    private async Task SignOutAsync()
    {
        await Session.SignOutAsync(CancellationToken.None);
        Nav.NavigateTo(Routes.CounterLogin, replace: true);
    }

    private void Back()
    {
        // Once the shift is closed there is no sale to go back to.
        if (!_closedAwaitingZ)
        {
            Nav.NavigateTo(Routes.Checkout);
        }
    }
}
