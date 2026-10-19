using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using UI.Components;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Inventory;

/// <summary>
/// Inventory › Expiry: lots that are expired or expire within 30 days. Expired lots are written off
/// (manager PIN when the role needs it, approval action LotWriteOff); the others are flagged Mark down or Sell first.
/// </summary>
public partial class ExpiryTab : IDisposable
{
    private static readonly ExpiryStatus[] Order = [ExpiryStatus.Expired, ExpiryStatus.Within7Days, ExpiryStatus.Within30Days];
    private readonly CancellationTokenSource _cts = new();
    private readonly HashSet<Guid> _flagging = [];
    private ExpirySummaryDto? _summary;
    private ApiStatus? _status;
    private LotDto? _writeOff;
    private bool _busy;
    private string? _banner;
    private string? _error;
    private string? _dialogError;

    [Parameter] public bool NeedsPin { get; set; }

    /// <summary>Mark down / Sell first change the lot: they need ManageStock = Allowed.</summary>
    [Parameter] public bool CanFlag { get; set; } = true;

    [Inject] private IInventoryClient Inventory { get; set; } = default!;

    [Inject] private InventoryState Stock { get; set; } = default!;

    /// <summary>Always the three buckets, in order, even if the API left one out.</summary>
    private IEnumerable<ExpiryBucketDto> Buckets => Order.Select(s =>
        _summary?.Buckets.FirstOrDefault(b => b.Status == s) ?? new ExpiryBucketDto(s, 0, 0));

    protected override Task OnInitializedAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        _status = null;
        var result = await Inventory.GetExpiryAsync(_cts.Token);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _summary = result.Value!;
        }
        else
        {
            _status = result.Status;
        }
    }

    private string BucketLabel(ExpiryStatus status) => status switch
    {
        ExpiryStatus.Expired => L["Expiry.Expired"],
        ExpiryStatus.Within7Days => L["Expiry.Within7"],
        _ => L["Expiry.Within30"],
    };

    private string BucketSub(ExpiryBucketDto bucket) => bucket.Status switch
    {
        ExpiryStatus.Expired => L["Expiry.ExpiredSub", Fmt.Peso(bucket.ValueAtCost)],
        ExpiryStatus.Within7Days => L["Expiry.Within7Sub"],
        _ => L["Expiry.Within30Sub"],
    };

    private static string StatusTag(ExpiryStatus status) => status switch
    {
        ExpiryStatus.Expired => "tag-solid-bad",
        ExpiryStatus.Within7Days => "tag-bad",
        ExpiryStatus.Within30Days => "tag-warn",
        _ => "tag-key",
    };

    private string StatusText(LotDto lot) => lot.Status == ExpiryStatus.Expired
        ? L["Expiry.Expired"]
        : lot.DaysToExpiry switch
        {
            null => "—",
            0 => L["Expiry.Today"],
            1 => L["Expiry.OneDay"],
            var days => L["Expiry.Days", days],
        };

    private void AskWriteOff(LotDto lot)
    {
        _banner = null;
        _error = null;
        _dialogError = null;
        _writeOff = lot;
    }

    private void CloseWriteOff()
    {
        _writeOff = null;
        _dialogError = null;
    }

    private async Task WriteOffAsync(string? token)
    {
        if (_writeOff is not { } lot)
        {
            return;
        }

        _busy = true;
        _dialogError = null;
        var result = await Inventory.WriteOffLotAsync(lot.Id, new LotWriteOffRequest(null, token), _cts.Token);
        _busy = false;
        switch (result.Status)
        {
            case ApiStatus.Ok:
                var adj = result.Value!;
                _writeOff = null;
                _banner = L["Expiry.WrittenOff", adj.Number, StockText.BaseQty(Math.Abs(adj.Qty), adj.BaseUnit), adj.ProductName, Fmt.Peso(adj.ValueAtCost)];
                _ = Stock.RefreshAsync(_cts.Token);
                await LoadAsync();
                return;
            case ApiStatus.Cancelled:
                return;
            case ApiStatus.Forbidden when token is null:
                // Needs a manager PIN after all (the matrix changed): close and explain.
                _writeOff = null;
                _error = L["Expiry.NeedsPinNow"];
                return;
            default:
                var message = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"].Value;
                if (token is not null)
                {
                    // The approval dialog closes itself on success; show the failure on the page.
                    _writeOff = null;
                    _error = message;
                }
                else
                {
                    _dialogError = message;
                }

                return;
        }
    }

    private async Task ToggleFlagAsync(LotDto lot, LotFlag flag)
    {
        if (_summary is null)
        {
            return;
        }

        _error = null;
        var next = lot.Flag == flag ? LotFlag.None : flag;
        _flagging.Add(lot.Id);
        var result = await Inventory.FlagLotAsync(lot.Id, new LotFlagRequest(next), _cts.Token);
        _flagging.Remove(lot.Id);
        if (result.IsOk)
        {
            var lots = _summary.Lots.Select(l => l.Id == lot.Id ? l with { Flag = result.Value!.Flag } : l).ToList();
            _summary = _summary with { Lots = lots };
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            _error = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"].Value;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
