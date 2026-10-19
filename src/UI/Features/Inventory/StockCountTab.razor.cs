using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using UI.Components;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Inventory;

public enum CountConfirm
{
    None,
    Post,
    Cancel,
}

/// <summary>
/// Inventory › Stock count: start a count, record what is on the shelf line by line (scan to jump to a line),
/// then post the variances. Selling continues; the API adjusts each line for sales between the start and its count.
/// </summary>
public partial class StockCountTab : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<Guid, ElementReference> _inputs = [];
    private readonly HashSet<Guid> _saving = [];
    private IReadOnlyList<StockCountListItemDto>? _counts;
    private ApiStatus? _listStatus;
    private StockCountDto? _count;
    private List<StockCountLineDto> _lines = [];
    private ProductPicker? _picker;
    private Guid? _focusedId;
    private Guid? _focusPending;
    private CountConfirm _confirm;
    private bool _loadingCount;
    private bool _starting;
    private bool _scanOpen;
    private bool _busy;
    private string? _banner;
    private string? _error;
    private string? _lineError;
    private string? _confirmError;

    /// <summary>The role may look but not count (ManageStock is Pin: counting needs Allowed).</summary>
    [Parameter] public bool ReadOnly { get; set; }

    [Inject] private IInventoryClient Inventory { get; set; } = default!;

    [Inject] private InventoryState Stock { get; set; } = default!;

    private int CountedCount => _lines.Count(l => l.CountedQty is not null);

    private string PostSummary
    {
        get
        {
            var counted = CountedCount;
            var skipped = _lines.Count - counted;
            var value = _lines.Sum(l => l.VarianceValue ?? 0);
            return skipped > 0
                ? L["Count.PostBodySkipped", counted, skipped, StockText.SignedPeso(value)]
                : L["Count.PostBody", counted, StockText.SignedPeso(value)];
        }
    }

    protected override async Task OnInitializedAsync()
    {
        await LoadListAsync();
        var active = _counts?.Where(c => c.Status == StockCountStatus.InProgress).OrderByDescending(c => c.StartedAt).FirstOrDefault();
        if (active is not null)
        {
            await OpenCountAsync(active.Id);
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_focusPending is { } id && _inputs.TryGetValue(id, out var input))
        {
            _focusPending = null;
            try
            {
                await input.FocusAsync();
            }
            catch (Exception ex) when (ex is InvalidOperationException or Microsoft.JSInterop.JSException or TaskCanceledException)
            {
                // row not rendered
            }
        }
    }

    private async Task LoadListAsync()
    {
        _listStatus = null;
        var result = await Inventory.GetCountsAsync(null, _cts.Token);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _counts = result.Value!
                .OrderBy(c => c.Status == StockCountStatus.InProgress ? 0 : 1)
                .ThenByDescending(c => c.StartedAt)
                .ToList();
        }
        else
        {
            _listStatus = result.Status;
        }
    }

    private async Task OpenCountAsync(Guid id)
    {
        _error = null;
        _banner = null;
        _loadingCount = true;
        var result = await Inventory.GetCountAsync(id, _cts.Token);
        _loadingCount = false;
        if (result.IsOk)
        {
            Show(result.Value!);
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            _error = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"].Value;
        }
    }

    private void Show(StockCountDto count)
    {
        _count = count;
        _lines = count.Lines.OrderBy(l => l.ProductName, StringComparer.OrdinalIgnoreCase).ToList();
        _inputs.Clear();
        _scanOpen = false;
        _lineError = null;
    }

    private async Task BackToListAsync()
    {
        _count = null;
        _lines = [];
        _banner = null;
        await LoadListAsync();
    }

    private async Task OnStartedAsync(StockCountDto count)
    {
        _starting = false;
        Show(count);
        _banner = count.LineCount == 1 ? L["Count.StartedBannerOne", count.Number] : L["Count.StartedBanner", count.Number, count.LineCount];
        await LoadListAsync();
    }

    private async Task OpenScanAsync()
    {
        _scanOpen = true;
        StateHasChanged();
        if (_picker is not null)
        {
            await _picker.FocusAsync();
        }
    }

    /// <summary>A scan jumps to that product's Counted box; saving the count returns to the scanner.</summary>
    private async Task FocusLine(PickedProduct picked)
    {
        var line = _lines.FirstOrDefault(l => l.ProductId == picked.Product.Id);
        if (line is null)
        {
            _lineError = L["Count.NotInCount", picked.Product.Name];
            if (_picker is not null)
            {
                await _picker.FocusAsync();
            }

            return;
        }

        _lineError = null;
        _focusedId = line.ProductId;
        _focusPending = line.ProductId;
    }

    private async Task RecordAsync(StockCountLineDto line, ChangeEventArgs e)
    {
        if (_count is null)
        {
            return;
        }

        var text = e.Value?.ToString();
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (Fmt.ParseDecimal(text) is not { } qty || qty < 0)
        {
            _lineError = L["Count.QtyInvalid", line.ProductName];
            return;
        }

        _lineError = null;
        _banner = null; // "Count #12 started…" is old news once counting begins
        _saving.Add(line.ProductId);
        var result = await Inventory.RecordCountAsync(_count.Id, line.ProductId, new RecordCountRequest(qty), _cts.Token);
        _saving.Remove(line.ProductId);
        if (result.IsOk)
        {
            var index = _lines.FindIndex(l => l.ProductId == line.ProductId);
            if (index >= 0)
            {
                _lines[index] = result.Value!;
            }

            _focusedId = line.ProductId;
            if (_scanOpen && _picker is not null)
            {
                // Scan → count → Enter → ready for the next scan.
                await _picker.FocusAsync();
            }

            return;
        }

        if (result.Status != ApiStatus.Cancelled)
        {
            _lineError = result.Status switch
            {
                ApiStatus.Offline => L["Count.SaveOffline", line.ProductName],
                ApiStatus.Conflict => result.Problem.Message ?? L["Count.Closed"].Value,
                _ => result.Problem.Message ?? L["State.ErrorBody"].Value,
            };
        }
    }

    private async Task PostAsync()
    {
        if (_count is null)
        {
            return;
        }

        _busy = true;
        _confirmError = null;
        _banner = null;
        var result = await Inventory.PostCountAsync(_count.Id, _cts.Token);
        _busy = false;
        if (result.IsOk)
        {
            var posted = result.Value!;
            var changed = posted.Lines.Count(l => l.Variance is { } v && v != 0);
            _confirm = CountConfirm.None;
            Show(posted);
            _banner = changed == 1 ? L["Count.PostedBannerOne", posted.Number] : L["Count.PostedBanner", posted.Number, changed];
            _ = Stock.RefreshAsync(_cts.Token);
            await LoadListAsync();
            return;
        }

        if (result.Status != ApiStatus.Cancelled)
        {
            _confirmError = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"].Value;
        }
    }

    private async Task CancelCountAsync()
    {
        if (_count is null)
        {
            return;
        }

        _busy = true;
        _confirmError = null;
        _banner = null;
        var result = await Inventory.CancelCountAsync(_count.Id, _cts.Token);
        _busy = false;
        if (result.IsOk)
        {
            _confirm = CountConfirm.None;
            _banner = L["Count.CancelledBanner", result.Value!.Number];
            _count = null;
            _lines = [];
            await LoadListAsync();
            return;
        }

        if (result.Status != ApiStatus.Cancelled)
        {
            _confirmError = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"].Value;
        }
    }

    private void CloseConfirm()
    {
        _confirm = CountConfirm.None;
        _confirmError = null;
    }

    private string StatusName(StockCountStatus status) => status switch
    {
        StockCountStatus.InProgress => L["Count.InProgress"],
        StockCountStatus.Posted => L["Count.Posted"],
        _ => L["Count.Cancelled"],
    };

    private static string? VarianceClass(decimal? value, bool zeroPlain = false) => value switch
    {
        null => null,
        < 0 => "num-bad",
        0 when zeroPlain => null,
        _ => "num-good",
    };

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
