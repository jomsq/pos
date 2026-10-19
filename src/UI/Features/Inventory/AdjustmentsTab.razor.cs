using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Pricing;
using UI.Components;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Inventory;

/// <summary>
/// Inventory › Adjustments: write off damaged, expired or lost stock, or correct a found difference.
/// Shows the value at cost and the stock after before saving. Cashiers and Pin roles need a manager PIN
/// (approval action StockAdjustment); managers and owners with Allowed post directly.
/// </summary>
public partial class AdjustmentsTab : IDisposable
{
    private static readonly AdjustmentReason[] Reasons =
        [AdjustmentReason.Damaged, AdjustmentReason.Expired, AdjustmentReason.LostStolen, AdjustmentReason.FoundCorrection];

    private const int PageSize = 20;
    private readonly CancellationTokenSource _cts = new();
    private AdjustmentForm _form = new();
    private EditContext _ctx = default!;
    private ContractValidator? _validator;
    private ProductDto? _product;
    private PagedResult<StockAdjustmentDto>? _history;
    private ApiStatus? _historyStatus;
    private int _historyPage = 1;
    private bool _loadingProduct;
    private bool _busy;
    private bool _approving;
    private string? _banner;
    private string? _error;

    /// <summary>True when this role must get a manager PIN for each adjustment.</summary>
    [Parameter] public bool NeedsPin { get; set; }

    [Inject] private IInventoryClient Inventory { get; set; } = default!;

    [Inject] private ICatalogClient Catalog { get; set; } = default!;

    [Inject] private InventoryState Stock { get; set; } = default!;

    private decimal ValueAtCost => _product is not null && _form.Qty is { } qty ? CostMath.StockValue(Math.Abs(qty), _product.CostPrice) : 0;

    /// <summary>"Value written off at cost: ₱126.00. Stock after: 7 bottles (below reorder level 24)."</summary>
    public string? LiveLine
    {
        get
        {
            if (_product is null || _form.Qty is not { } qty || qty == 0 || (_form.RemovesStock && _form.Typed < 0))
            {
                return null;
            }

            var after = _product.StockOnHand + qty;
            var stock = StockText.BaseQty(after, _product.BaseUnit);
            var value = Fmt.Peso(ValueAtCost);
            var low = after < _product.ReorderLevel;
            var reorder = Fmt.Qty(_product.ReorderLevel);
            return qty < 0
                ? low ? L["Adj.LiveOffLow", value, stock, reorder] : L["Adj.LiveOff", value, stock]
                : low ? L["Adj.LiveOnLow", value, stock, reorder] : L["Adj.LiveOn", value, stock];
        }
    }

    protected override async Task OnInitializedAsync()
    {
        _ctx = new EditContext(_form);
        await LoadHistoryAsync(1);
    }

    private async Task LoadHistoryAsync(int page)
    {
        _historyStatus = null;
        _historyPage = Math.Max(1, page);
        var result = await Inventory.GetAdjustmentsAsync(null, _historyPage, PageSize, _cts.Token);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _history = result.Value;
        }
        else
        {
            _history = null;
            _historyStatus = result.Status;
        }
    }

    private void PickReason(AdjustmentReason reason)
    {
        _form.Reason = reason;
        _banner = null;
        _ctx.NotifyFieldChanged(new FieldIdentifier(_form, nameof(AdjustmentForm.Qty)));
    }

    private void OnQtyInput(ChangeEventArgs e)
    {
        _form.QtyText = e.Value?.ToString() ?? "";
        _banner = null;
        _ctx.NotifyFieldChanged(new FieldIdentifier(_form, nameof(AdjustmentForm.Qty)));
    }

    private async Task PickProductAsync(PickedProduct picked)
    {
        _banner = null;
        _error = null;
        _loadingProduct = true;
        var result = await Catalog.GetProductAsync(picked.Product.Id, _cts.Token);
        _loadingProduct = false;
        if (result.IsOk)
        {
            _product = result.Value!;
            _form.ProductId = _product.Id;
            _ctx.NotifyFieldChanged(new FieldIdentifier(_form, nameof(AdjustmentForm.ProductId)));
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            _error = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"].Value;
        }
    }

    private void ClearProduct()
    {
        _product = null;
        _form.ProductId = null;
        _banner = null;
    }

    private IEnumerable<(FieldIdentifier Field, string Message)> ExtraProblems() =>
        _form.Problems().Select(p => (new FieldIdentifier(_form, p.Field), (string)L[p.Key]));

    private async Task SaveAsync()
    {
        if (_busy)
        {
            return;
        }

        _banner = null;
        _error = null;
        if (!_ctx.Validate())
        {
            return;
        }

        if (NeedsPin)
        {
            _approving = true;
            return;
        }

        await PostAsync(null);
    }

    private async Task OnApprovedAsync(ApprovalOutcome outcome)
    {
        _approving = false;
        await PostAsync(outcome.Token);
    }

    private async Task PostAsync(string? token)
    {
        if (_product is null || _form.Qty is not { } qty)
        {
            return;
        }

        _busy = true;
        var result = await Inventory.CreateAdjustmentAsync(_form.ToRequest(token), _cts.Token);
        _busy = false;
        switch (result.Status)
        {
            case ApiStatus.Ok:
                var saved = result.Value!;
                _banner = L["Adj.Saved", saved.Number, StockText.Reason(L, saved.Reason), saved.ProductName,
                    StockText.Signed(saved.Qty) + " " + Units.Plural(saved.BaseUnit, Math.Abs(saved.Qty)), Fmt.Peso(saved.ValueAtCost)];
                _form = new AdjustmentForm { Reason = _form.Reason, ProductId = _product.Id };
                _ctx = new EditContext(_form);
                var refreshed = await Catalog.GetProductAsync(_product.Id, _cts.Token);
                if (refreshed.IsOk)
                {
                    _product = refreshed.Value!;
                }

                _ = Stock.RefreshAsync(_cts.Token);
                await LoadHistoryAsync(1);
                break;
            case ApiStatus.Cancelled:
                break;
            case ApiStatus.Forbidden when token is null:
                // The matrix changed since the page loaded: ask for a manager PIN instead.
                _error = L["Adj.NeedsPinNow"];
                _approving = true;
                break;
            case ApiStatus.Forbidden:
                _error = result.Problem.Message ?? L["Adj.ApprovalRejected"].Value;
                break;
            case ApiStatus.Invalid:
                var unmatched = _validator?.ShowProblem(result.Problem) ?? [];
                _error = ProblemText.Banner(result.Problem, unmatched, @"^(productId|qty|note)$") ?? result.Problem.Message;
                break;
            case ApiStatus.Offline:
                _error = L["State.OfflineBody"];
                break;
            default:
                _error = result.Problem.Message ?? L["State.ErrorBody"].Value;
                break;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
