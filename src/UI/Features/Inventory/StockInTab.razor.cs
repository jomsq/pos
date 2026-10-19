using System.Globalization;
using System.Text.RegularExpressions;
using Contracts.Catalog;
using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using UI.Components;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Inventory;

/// <summary>
/// Inventory › Stock in: receive a delivery, optionally against an open PO (lines prefilled with what is still to come),
/// scan extra items in, set expiry dates for tracked products, then save a draft or post it to stock.
/// </summary>
public partial class StockInTab : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<Guid, ProductDto> _products = [];
    private StockInForm _form = new();
    private EditContext _ctx = default!;
    private ContractValidator? _validator;
    private ProductPicker? _picker;
    private IReadOnlyList<SupplierDto> _suppliers = [];
    private List<PurchaseOrderListItemDto> _openPos = [];
    private IReadOnlyList<StockReceiptDto> _drafts = [];
    private ApiStatus? _loadStatus;
    private bool _loading = true;
    private bool _loadingLines;
    private bool _busy;
    private bool _posting;
    private bool _scanOpen;
    private Guid? _draftId;
    private Guid? _appliedPo;
    private string? _banner;
    private string? _error;

    /// <summary>?po={id}: receive against this PO.</summary>
    [Parameter] public Guid? PoId { get; set; }

    /// <summary>The role may look but not receive (ManageStock is Pin: receiving needs Allowed).</summary>
    [Parameter] public bool ReadOnly { get; set; }

    [Inject] private ISupplierClient Suppliers { get; set; } = default!;

    [Inject] private IPurchaseOrderClient Orders { get; set; } = default!;

    [Inject] private IInventoryClient Inventory { get; set; } = default!;

    [Inject] private ICatalogClient Catalog { get; set; } = default!;

    [Inject] private InventoryState Stock { get; set; } = default!;

    protected override void OnInitialized() => _ctx = new EditContext(_form);

    protected override async Task OnParametersSetAsync()
    {
        if (ReadOnly)
        {
            _loading = false;
            return;
        }

        if (_loading && _loadStatus is null)
        {
            await LoadAsync();
        }

        if (PoId is { } po && po != _appliedPo && _loadStatus is null)
        {
            _appliedPo = po;
            await ReceiveAgainstAsync(po);
        }
    }

    private async Task RetryAsync()
    {
        _loadStatus = null;
        _loading = true;
        await LoadAsync();
        if (PoId is { } po && _loadStatus is null)
        {
            _appliedPo = po;
            await ReceiveAgainstAsync(po);
        }
    }

    private async Task LoadAsync()
    {
        var suppliersTask = Suppliers.GetSuppliersAsync(false, _cts.Token);
        var draftsTask = Inventory.GetReceiptsAsync(ReceiptStatus.Draft, 1, 10, _cts.Token);
        var suppliers = await suppliersTask;
        if (suppliers.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (!suppliers.IsOk)
        {
            _loadStatus = suppliers.Status;
            return;
        }

        _suppliers = suppliers.Value!;
        var drafts = await draftsTask;
        _drafts = drafts.IsOk ? drafts.Value!.Items : [];
        _loading = false;
    }

    private async Task ReloadDraftsAsync()
    {
        var drafts = await Inventory.GetReceiptsAsync(ReceiptStatus.Draft, 1, 10, _cts.Token);
        if (drafts.IsOk)
        {
            _drafts = drafts.Value!.Items;
        }
    }

    /// <summary>Selects the PO's supplier and the PO, and fills the lines with what is still to be delivered.</summary>
    private async Task ReceiveAgainstAsync(Guid poId)
    {
        _error = null;
        _loadingLines = true;
        var result = await Orders.GetOrderAsync(poId, _cts.Token);
        _loadingLines = false;
        if (!result.IsOk)
        {
            if (result.Status != ApiStatus.Cancelled)
            {
                _error = Failure(result.Status, result.Problem, L["StockIn.PoNotFound"]);
            }

            return;
        }

        var po = result.Value!;
        _form.SupplierId = po.SupplierId;
        await LoadOpenPosAsync(po.SupplierId);
        if (po.Status is not (PoStatus.Draft or PoStatus.Sent or PoStatus.PartlyReceived))
        {
            _form.PurchaseOrderId = null;
            _error = L["StockIn.PoNotOpen", po.Number, StockText.PoStatus(L, po.Status)];
            return;
        }

        EnsureListed(po);
        _form.PurchaseOrderId = po.Id;
        await ApplyPoAsync(po);
    }

    private void EnsureListed(PurchaseOrderDto po)
    {
        if (_openPos.All(p => p.Id != po.Id))
        {
            _openPos.Insert(0, new PurchaseOrderListItemDto(po.Id, po.Number, po.SupplierId, po.SupplierName, po.Status, po.ExpectedDate, po.Total, po.Lines.Count, po.CreatedAt));
        }
    }

    /// <summary>Draft, sent and partly received POs of the supplier: deliveries can be received against any of them.</summary>
    private async Task LoadOpenPosAsync(Guid supplierId)
    {
        var results = await Task.WhenAll(new[] { PoStatus.Draft, PoStatus.Sent, PoStatus.PartlyReceived }
            .Select(status => Orders.GetOrdersAsync(new PurchaseOrderQuery(status, supplierId, 1, 50), _cts.Token)));
        _openPos = results.Where(r => r.IsOk).SelectMany(r => r.Value!.Items)
            .Where(p => p.SupplierId == supplierId)
            .DistinctBy(p => p.Id)
            .OrderByDescending(p => p.CreatedAt)
            .ToList();
    }

    private async Task ApplyPoAsync(PurchaseOrderDto po)
    {
        _form.Lines.RemoveAll(l => l.IsFromPo);
        var open = po.Lines.Where(l => l.OrderedQty - l.ReceivedQty > 0).ToList();
        _loadingLines = true;
        var loaded = await EnsureProductsAsync(open.Select(l => l.ProductId));
        _loadingLines = false;
        if (!loaded)
        {
            _error = L["StockIn.ProductsFailed"];
        }

        var rows = open.Select(l =>
        {
            var product = _products.GetValueOrDefault(l.ProductId);
            var remaining = l.OrderedQty - l.ReceivedQty;
            return new ReceiptRow
            {
                ProductId = l.ProductId,
                ProductName = l.ProductName,
                BaseUnit = product?.BaseUnit ?? (l.QtyInBase == 1 ? l.UnitName : "pc"),
                PurchaseOrderLineId = l.Id,
                PoUnitName = l.UnitName,
                PoQtyInBase = l.QtyInBase,
                Units = product?.Units ?? [],
                TrackExpiry = product?.TrackExpiry ?? false,
                UnitName = l.UnitName,
                QtyInBase = l.QtyInBase,
                OrderedQty = remaining,
                ReceivedQty = remaining,
                CostPerUnit = l.CostPerUnit,
            };
        });
        _form.Lines.InsertRange(0, rows);
        if (open.Count == 0)
        {
            _error = L["StockIn.PoNothingLeft", po.Number];
        }
    }

    /// <summary>Loads the products (units, expiry tracking, cost) the receipt needs; false when any failed.</summary>
    private async Task<bool> EnsureProductsAsync(IEnumerable<Guid> ids)
    {
        var missing = ids.Distinct().Where(id => !_products.ContainsKey(id)).ToList();
        if (missing.Count == 0)
        {
            return true;
        }

        var results = await Task.WhenAll(missing.Select(id => Catalog.GetProductAsync(id, _cts.Token)));
        foreach (var result in results.Where(r => r.IsOk))
        {
            _products[result.Value!.Id] = result.Value;
        }

        return results.All(r => r.IsOk);
    }

    private async Task OnSupplierChangedAsync()
    {
        _banner = null;
        _form.PurchaseOrderId = null;
        _form.Lines.RemoveAll(l => l.IsFromPo);
        _openPos = [];
        if (_form.SupplierId is { } id)
        {
            await LoadOpenPosAsync(id);
        }
    }

    private async Task OnPoChangedAsync()
    {
        _banner = null;
        _error = null;
        if (_form.PurchaseOrderId is not { } id)
        {
            _form.Lines.RemoveAll(l => l.IsFromPo);
            return;
        }

        _loadingLines = true;
        var result = await Orders.GetOrderAsync(id, _cts.Token);
        _loadingLines = false;
        if (result.IsOk)
        {
            await ApplyPoAsync(result.Value!);
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            _error = Failure(result.Status, result.Problem, L["StockIn.PoNotFound"]);
        }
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

    /// <summary>A scan adds one of that unit (a box barcode adds a box); scanning it again counts up.</summary>
    private async Task AddPickedAsync(PickedProduct picked)
    {
        _banner = null;
        _error = null;
        if (!await EnsureProductsAsync([picked.Product.Id]))
        {
            _error = L["StockIn.ProductsFailed"];
            return;
        }

        var product = _products[picked.Product.Id];
        var unit = picked.FromScan ? picked.UnitName : product.BaseUnit;
        var size = picked.FromScan && picked.QtyInBase > 0 ? picked.QtyInBase : 1;
        var existing = _form.Lines.FirstOrDefault(l => l.ProductId == product.Id && l.UnitName == unit);
        if (existing is not null)
        {
            existing.ReceivedQty += 1;
            return;
        }

        _form.Lines.Add(new ReceiptRow
        {
            ProductId = product.Id,
            ProductName = product.Name,
            BaseUnit = product.BaseUnit,
            Units = product.Units,
            TrackExpiry = product.TrackExpiry,
            UnitName = unit,
            QtyInBase = size,
            ReceivedQty = 1,
            CostPerUnit = Math.Round(product.CostPrice * size, 2, MidpointRounding.AwayFromZero),
        });
    }

    private void Step(ReceiptRow row, int delta)
    {
        row.ReceivedQty = Math.Max(0, row.ReceivedQty + delta);
        Changed(row, nameof(ReceiptRow.ReceivedQty));
    }

    private void SetReceived(ReceiptRow row, ChangeEventArgs e)
    {
        if (Fmt.ParseDecimal(e.Value?.ToString()) is { } qty && qty >= 0)
        {
            row.ReceivedQty = qty;
        }

        Changed(row, nameof(ReceiptRow.ReceivedQty));
    }

    private void SetCost(ReceiptRow row, ChangeEventArgs e)
    {
        if (Fmt.ParseDecimal(e.Value?.ToString()) is { } cost && cost >= 0)
        {
            row.CostPerUnit = cost;
        }

        Changed(row, nameof(ReceiptRow.CostPerUnit));
    }

    private void SetUnit(ReceiptRow row, ChangeEventArgs e)
    {
        row.SetUnit(e.Value?.ToString() ?? row.UnitName);
    }

    private void SetExpiry(ReceiptRow row, ChangeEventArgs e)
    {
        row.ExpiryDate = DateOnly.TryParseExact(e.Value?.ToString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
        Changed(row, nameof(ReceiptRow.ExpiryDate));
    }

    private void Changed(ReceiptRow row, string field)
    {
        _banner = null;
        _ctx.NotifyFieldChanged(new FieldIdentifier(row, field));
    }

    private void RemoveLine(ReceiptRow row) => _form.Lines.Remove(row);

    private string UnitLabel(string unit, decimal qtyInBase, string baseUnit) =>
        unit == baseUnit || qtyInBase == 1 ? unit : L["StockIn.UnitPack", unit, Fmt.Qty(qtyInBase)];

    private IEnumerable<(FieldIdentifier Field, string Message)> ExtraProblems() =>
        _form.Problems(_posting).Select(p => (new FieldIdentifier(p.Model, p.Field), (string)L[p.Key]));

    /// <summary>"lines[2].expiryDate" → that row's ExpiryDate.</summary>
    private FieldIdentifier? ResolveServerField(string key)
    {
        var match = Regex.Match(key, @"^lines\[(\d+)\]\.(\w+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        if (!match.Success)
        {
            return null;
        }

        var row = _form.Lines.ElementAtOrDefault(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
        var prop = char.ToUpperInvariant(match.Groups[2].Value[0]) + match.Groups[2].Value[1..];
        return row is null || typeof(ReceiptRow).GetProperty(prop) is null ? null : new FieldIdentifier(row, prop);
    }

    private async Task SubmitAsync(bool post)
    {
        if (_busy)
        {
            return;
        }

        _posting = post;
        _banner = null;
        _error = null;
        if (post && !_form.HasReceivedQty)
        {
            _error = L["StockIn.NothingReceived"];
            return;
        }

        if (!_ctx.Validate())
        {
            _error = L["StockIn.FixErrors"];
            return;
        }

        _busy = true;
        var request = _form.ToRequest(post);
        var lineCount = _form.Lines.Count(l => l.ReceivedQty > 0);
        ApiResult<StockReceiptDto> result;
        if (_draftId is { } draftId)
        {
            result = await Inventory.UpdateReceiptAsync(draftId, request with { Post = false }, _cts.Token);
            if (result.IsOk && post)
            {
                result = await Inventory.PostReceiptAsync(draftId, _cts.Token);
            }
        }
        else
        {
            result = await Inventory.CreateReceiptAsync(request, _cts.Token);
        }

        _busy = false;
        if (result.IsOk)
        {
            var receipt = result.Value!;
            if (receipt.Status == ReceiptStatus.Posted)
            {
                _banner = lineCount == 1
                    ? L["StockIn.PostedOne", receipt.Number, Fmt.Peso(receipt.Total)]
                    : L["StockIn.Posted", receipt.Number, lineCount, Fmt.Peso(receipt.Total)];
                Reset();
                _ = Stock.RefreshAsync(_cts.Token);
            }
            else
            {
                _draftId = receipt.Id;
                _banner = L["StockIn.DraftSaved", receipt.Number];
            }

            await ReloadDraftsAsync();
            return;
        }

        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.Status == ApiStatus.Invalid)
        {
            var unmatched = _validator?.ShowProblem(result.Problem) ?? [];
            _error = ProblemText.Banner(result.Problem, unmatched,
                    @"^(supplierId|supplierInvoiceNo)$", @"^lines\[\d+\]\.(receivedQty|costPerUnit|expiryDate)$")
                ?? result.Problem.Message ?? L["StockIn.FixErrors"];
            return;
        }

        _error = Failure(result.Status, result.Problem, L["StockIn.Conflict"]);
    }

    private async Task OpenDraftAsync(Guid id)
    {
        _banner = null;
        _error = null;
        _loadingLines = true;
        var result = await Inventory.GetReceiptAsync(id, _cts.Token);
        if (!result.IsOk)
        {
            _loadingLines = false;
            if (result.Status != ApiStatus.Cancelled)
            {
                _error = Failure(result.Status, result.Problem, L["StockIn.DraftGone"]);
            }

            return;
        }

        var receipt = result.Value!;
        var loaded = await EnsureProductsAsync(receipt.Lines.Select(l => l.ProductId));

        // The PO line's own unit, for "Ordered" and "short" when the line was received in another pack size.
        var poUnits = new Dictionary<Guid, (string Unit, decimal Size)>();
        if (receipt.PurchaseOrderId is { } linkedPo && (await Orders.GetOrderAsync(linkedPo, _cts.Token)) is { IsOk: true } po)
        {
            foreach (var poLine in po.Value!.Lines)
            {
                poUnits[poLine.Id] = (poLine.UnitName, poLine.QtyInBase);
            }
        }
        _form = new StockInForm
        {
            SupplierId = receipt.SupplierId,
            PurchaseOrderId = receipt.PurchaseOrderId,
            SupplierInvoiceNo = receipt.SupplierInvoiceNo,
            ReceivedDate = receipt.ReceivedDate,
        };
        _form.Lines.AddRange(receipt.Lines.Select(l =>
        {
            var product = _products.GetValueOrDefault(l.ProductId);
            var poUnit = l.PurchaseOrderLineId is { } lineId && poUnits.TryGetValue(lineId, out var unit) ? unit : (l.UnitName, l.QtyInBase);
            return new ReceiptRow
            {
                ProductId = l.ProductId,
                ProductName = l.ProductName,
                BaseUnit = product?.BaseUnit ?? (l.QtyInBase == 1 ? l.UnitName : "pc"),
                PurchaseOrderLineId = l.PurchaseOrderLineId,
                PoUnitName = l.PurchaseOrderLineId is null ? null : poUnit.Item1,
                PoQtyInBase = poUnit.Item2,
                Units = product?.Units ?? [],
                TrackExpiry = product?.TrackExpiry ?? l.ExpiryDate is not null,
                UnitName = l.UnitName,
                QtyInBase = l.QtyInBase,
                OrderedQty = poUnit.Item2 > 0 && poUnit.Item2 != l.QtyInBase
                    ? Math.Round(l.OrderedQty * l.QtyInBase / poUnit.Item2, 3, MidpointRounding.AwayFromZero)
                    : l.OrderedQty,
                ReceivedQty = l.ReceivedQty,
                CostPerUnit = l.CostPerUnit,
                ExpiryDate = l.ExpiryDate,
            };
        }));
        _ctx = new EditContext(_form);
        _draftId = receipt.Id;
        await LoadOpenPosAsync(receipt.SupplierId);
        if (receipt.PurchaseOrderId is { } poId && _openPos.All(p => p.Id != poId))
        {
            _openPos.Insert(0, new PurchaseOrderListItemDto(poId, receipt.PurchaseOrderNumber ?? "PO", receipt.SupplierId, receipt.SupplierName, PoStatus.Sent, null, 0, 0, receipt.CreatedAt));
        }

        _loadingLines = false;
        if (!loaded)
        {
            _error = L["StockIn.ProductsFailed"];
        }
    }

    private void Reset()
    {
        _form = new StockInForm();
        _ctx = new EditContext(_form);
        _draftId = null;
        _openPos = [];
        _scanOpen = false;
    }

    private string Failure(ApiStatus status, Problem problem, string conflict) => status switch
    {
        ApiStatus.Offline => L["State.OfflineBody"],
        ApiStatus.Forbidden => L["Inventory.Forbidden"],
        ApiStatus.Conflict => problem.Message ?? conflict,
        ApiStatus.NotFound => problem.Message ?? conflict,
        _ => problem.Message ?? L["State.ErrorBody"],
    };

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
