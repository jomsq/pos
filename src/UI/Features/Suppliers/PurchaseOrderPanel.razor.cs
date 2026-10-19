using System.Globalization;
using System.Text.RegularExpressions;
using Contracts.Catalog;
using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using UI.Components;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;
using UI.Services.Auth;

namespace UI.Features.Suppliers;

/// <summary>
/// One purchase order: status stepper, low-stock suggestions from this supplier, the editable line grid while Draft,
/// and Print / Receive / Send / Save / Cancel. A new PO lives only in the page until it is saved.
/// </summary>
public partial class PurchaseOrderPanel : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<Guid, ProductDto> _products = [];
    private PoForm _form = new();
    private EditContext _ctx = default!;
    private ContractValidator? _validator;
    private PurchaseOrderDto? _po;
    private IReadOnlyList<PoSuggestionDto> _suggestions = [];
    private int _addedSuggestions;
    private bool _suggestionsAdded;
    private string? _loadedKey;
    private ApiStatus? _loadStatus;
    private bool _loading = true;
    private bool _busy;
    private bool _dirty;
    private bool _sending;
    private bool _cancelling;
    private string? _banner;
    private string? _error;
    private string? _dialogError;

    /// <summary>Saved PO to show; null with <see cref="IsNew"/> for a new one.</summary>
    [Parameter] public Guid? PoId { get; set; }

    [Parameter] public bool IsNew { get; set; }

    /// <summary>New PO: preselected supplier (?supplierId=).</summary>
    [Parameter] public Guid? NewSupplierId { get; set; }

    /// <summary>New PO: products to start with (?productIds=, from the Products bulk bar).</summary>
    [Parameter] public IReadOnlyList<Guid>? NewProductIds { get; set; }

    [Parameter] public IReadOnlyList<SupplierDto> Suppliers { get; set; } = [];

    /// <summary>View only (ManageStock is Pin): no edits, sending, cancelling or receiving; printing still works.</summary>
    [Parameter] public bool ReadOnly { get; set; }

    /// <summary>After a save, send or cancel.</summary>
    [Parameter] public EventCallback<PurchaseOrderDto> OnSaved { get; set; }

    /// <summary>The supplier this PO is for (so the page can highlight it).</summary>
    [Parameter] public EventCallback<Guid> OnSupplier { get; set; }

    [Inject] private IPurchaseOrderClient Orders { get; set; } = default!;

    [Inject] private ICatalogClient Catalog { get; set; } = default!;

    [Inject] private ISettingsClient Settings { get; set; } = default!;

    [Inject] private IDocumentPrinter Printer { get; set; } = default!;

    [Inject] private DocumentLayout Layout { get; set; } = default!;

    [Inject] private AccessState Access { get; set; } = default!;

    private PoStatus Status => _po?.Status ?? PoStatus.Draft;

    private bool IsDraft => Status == PoStatus.Draft;

    private bool Editable => IsDraft && !ReadOnly;

    private string Number => _po?.Number ?? L["Po.NewNumber"];

    private SupplierDto? Supplier => Suppliers.FirstOrDefault(s => s.Id == _form.SupplierId);

    private string? SupplierEmail => Supplier?.Email ?? _po?.SupplierEmail;

    private bool HasEmail => !string.IsNullOrWhiteSpace(SupplierEmail);

    private int SuggestionCount => _suggestionsAdded ? _addedSuggestions : _suggestions.Count(s => _form.Lines.All(l => l.ProductId != s.ProductId));

    /// <summary>"Luzon Grocery Distributors · 30-day terms".</summary>
    private string SupplierLine
    {
        get
        {
            var name = Supplier?.Name ?? _po?.SupplierName ?? "";
            var terms = Supplier?.PaymentTerms ?? _po?.PaymentTerms;
            return string.IsNullOrWhiteSpace(terms) ? name : name + " · " + terms;
        }
    }

    private string FootHint
    {
        get
        {
            var expected = _form.ExpectedDate is { } date ? StockText.DayShort(date) : null;
            if (IsDraft)
            {
                return expected is null ? L["Po.FootNoDate"] : L["Po.FootExpected", expected];
            }

            var sent = _po?.SentAt is { } at ? Fmt.ToLocal(at).ToString("MMM d", CultureInfo.InvariantCulture) : null;
            return (sent, expected) switch
            {
                ({ } s, { } e) => L["Po.FootSentExpected", s, e],
                ({ } s, null) => L["Po.FootSent", s],
                (null, { } e) => L["Po.FootExpectedOnly", e],
                _ => "",
            };
        }
    }

    protected override void OnInitialized() => _ctx = new EditContext(_form);

    protected override async Task OnParametersSetAsync()
    {
        var key = IsNew
            ? "new:" + NewSupplierId + ":" + string.Join(',', NewProductIds ?? [])
            : "po:" + PoId;
        if (key == _loadedKey || (!IsNew && PoId is not null && PoId == _po?.Id))
        {
            _loadedKey = key;
            return;
        }

        _loadedKey = key;
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        _loadStatus = null;
        _loading = true;
        _banner = null;
        _error = null;
        _suggestions = [];
        _suggestionsAdded = false;
        _dirty = false;
        if (!IsNew && PoId is { } id)
        {
            await LoadAsync(id);
        }
        else
        {
            await StartNewAsync();
        }

        _loading = false;
    }

    private async Task LoadAsync(Guid id)
    {
        var result = await Orders.GetOrderAsync(id, _cts.Token);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (!result.IsOk)
        {
            _loadStatus = result.Status;
            return;
        }

        _po = result.Value!;
        await EnsureProductsAsync(_po.Lines.Select(l => l.ProductId));
        FillFrom(_po);
        await OnSupplier.InvokeAsync(_po.SupplierId);
        if (Editable)
        {
            await LoadSuggestionsAsync();
        }
    }

    private async Task StartNewAsync()
    {
        _po = null;
        _form = new PoForm { SupplierId = Suppliers.Any(s => s.Id == NewSupplierId) ? NewSupplierId : null };
        _ctx = new EditContext(_form);
        var ids = NewProductIds?.Distinct().ToList() ?? [];
        if (ids.Count > 0)
        {
            if (!await EnsureProductsAsync(ids))
            {
                _error = L["Po.ProductsFailed"];
            }

            foreach (var product in ids.Select(i => _products.GetValueOrDefault(i)).OfType<ProductDto>())
            {
                var (unit, size) = PoForm.LargestUnit(product);
                _form.Lines.Add(PoForm.RowFor(product, unit, size, PoForm.SuggestedQty(product, size)));
            }

            // Everything picked usually comes from one supplier: preselect it.
            var preferred = ids.Select(i => _products.GetValueOrDefault(i)?.PreferredSupplierId).Distinct().ToList();
            if (_form.SupplierId is null && preferred is [{ } only] && Suppliers.Any(s => s.Id == only))
            {
                _form.SupplierId = only;
            }

            _dirty = _form.Lines.Count > 0;
        }

        if (_form.SupplierId is { } supplier)
        {
            await OnSupplier.InvokeAsync(supplier);
            await LoadSuggestionsAsync();
        }
    }

    private void FillFrom(PurchaseOrderDto po)
    {
        _form = new PoForm { SupplierId = po.SupplierId, ExpectedDate = po.ExpectedDate, Note = po.Note };
        _form.Lines.AddRange(po.Lines.Select(l =>
        {
            var product = _products.GetValueOrDefault(l.ProductId);
            return new PoRow
            {
                ProductId = l.ProductId,
                ProductName = l.ProductName,
                Sku = l.Sku,
                BaseUnit = product?.BaseUnit ?? (l.QtyInBase == 1 ? l.UnitName : null),
                Units = product?.Units ?? [],
                UnitName = l.UnitName,
                QtyInBase = l.QtyInBase,
                OrderedQty = l.OrderedQty,
                ReceivedQty = l.ReceivedQty,
                CostPerUnit = l.CostPerUnit,
                StockOnHand = l.StockOnHand,
                ReorderLevel = l.ReorderLevel,
                Note = l.Note,
            };
        }));
        _ctx = new EditContext(_form);
    }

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

    private async Task LoadSuggestionsAsync()
    {
        _suggestions = [];
        _suggestionsAdded = false;
        if (_form.SupplierId is not { } supplier)
        {
            return;
        }

        var result = await Orders.GetSuggestionsAsync(supplier, _cts.Token);
        _suggestions = result.IsOk ? result.Value! : [];
    }

    private async Task OnSupplierChangedAsync()
    {
        MarkDirty();
        if (_form.SupplierId is { } supplier)
        {
            await OnSupplier.InvokeAsync(supplier);
        }

        await LoadSuggestionsAsync();
    }

    /// <summary>Adds the low-stock products that usually come from this supplier, sized to reach their reorder qty.</summary>
    private async Task AddSuggestionsAsync()
    {
        var toAdd = _suggestions.Where(s => _form.Lines.All(l => l.ProductId != s.ProductId)).ToList();
        await EnsureProductsAsync(toAdd.Select(s => s.ProductId));
        foreach (var s in toAdd)
        {
            var product = _products.GetValueOrDefault(s.ProductId);
            _form.Lines.Add(new PoRow
            {
                ProductId = s.ProductId,
                ProductName = s.ProductName,
                Sku = product?.Sku ?? "",
                BaseUnit = product?.BaseUnit ?? (s.QtyInBase == 1 ? s.UnitName : null),
                Units = product?.Units ?? [],
                UnitName = s.UnitName,
                QtyInBase = s.QtyInBase,

                // Below the reorder level but nothing needed to reach the reorder qty: start at one pack.
                OrderedQty = s.SuggestedQty > 0 ? s.SuggestedQty : 1,

                // CostPrice keeps 4 decimals; a PO shows whole centavos so its lines add up on paper.
                CostPerUnit = Math.Round(s.CostPerUnit, 2, MidpointRounding.AwayFromZero),
                StockOnHand = s.StockOnHand,
                ReorderLevel = s.ReorderLevel,
            });
        }

        _addedSuggestions = toAdd.Count;
        _suggestionsAdded = true;
        MarkDirty();
    }

    private async Task AddPickedAsync(PickedProduct picked)
    {
        _error = null;
        if (!await EnsureProductsAsync([picked.Product.Id]))
        {
            _error = L["Po.ProductsFailed"];
            return;
        }

        var product = _products[picked.Product.Id];
        var existing = _form.Lines.FirstOrDefault(l => l.ProductId == product.Id);
        if (existing is not null)
        {
            existing.OrderedQty += 1;
            MarkDirty();
            return;
        }

        var (unit, size) = picked.FromScan && picked.QtyInBase > 1 ? (picked.UnitName, picked.QtyInBase) : PoForm.LargestUnit(product);
        var by = Access.User?.Name;
        _form.Lines.Add(PoForm.RowFor(product, unit, size, PoForm.SuggestedQty(product, size), by is null ? null : L["Po.AddedBy", by].Value));
        MarkDirty();
    }

    private void SetQty(PoRow row, ChangeEventArgs e)
    {
        if (Fmt.ParseDecimal(e.Value?.ToString()) is { } qty && qty >= 0)
        {
            row.OrderedQty = qty;
        }

        Changed(row, nameof(PoRow.OrderedQty));
    }

    private void SetCost(PoRow row, ChangeEventArgs e)
    {
        if (Fmt.ParseDecimal(e.Value?.ToString()) is { } cost && cost >= 0)
        {
            row.CostPerUnit = cost;
        }

        Changed(row, nameof(PoRow.CostPerUnit));
    }

    private void SetUnit(PoRow row, ChangeEventArgs e)
    {
        row.SetUnit(e.Value?.ToString() ?? row.UnitName);
        MarkDirty();
    }

    private void RemoveRow(PoRow row)
    {
        _form.Lines.Remove(row);
        MarkDirty();
    }

    private void Changed(PoRow row, string field)
    {
        MarkDirty();
        _ctx.NotifyFieldChanged(new FieldIdentifier(row, field));
    }

    private void MarkDirty()
    {
        _dirty = true;
        _banner = null;
    }

    private string? LineNote(PoRow row) =>
        row.IsOut ? L["Po.NoteOut"] : row.IsLow ? L["Po.NoteLow", Fmt.Qty(row.ReorderLevel)] : row.Note;

    private static string OnHand(PoRow row) =>
        row.BaseUnit is null ? Fmt.Qty(row.StockOnHand) : StockText.BaseQty(row.StockOnHand, row.BaseUnit);

    private IEnumerable<(FieldIdentifier Field, string Message)> ExtraProblems() =>
        _form.Problems().Select(p => (new FieldIdentifier(p.Model, p.Field), (string)L[p.Key]));

    private FieldIdentifier? ResolveServerField(string key)
    {
        var match = Regex.Match(key, @"^lines\[(\d+)\]\.(\w+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        if (!match.Success)
        {
            return null;
        }

        var row = _form.Lines.ElementAtOrDefault(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture));
        var prop = char.ToUpperInvariant(match.Groups[2].Value[0]) + match.Groups[2].Value[1..];
        return row is null || typeof(PoRow).GetProperty(prop) is null ? null : new FieldIdentifier(row, prop);
    }

    private async Task SaveDraftAsync()
    {
        if (await SaveAsync() is { } saved)
        {
            _banner = L["Po.Saved", saved.Number];
        }
    }

    /// <summary>Creates or updates the draft; null (with the error shown) when it could not be saved.</summary>
    private async Task<PurchaseOrderDto?> SaveAsync()
    {
        if (_busy)
        {
            return null;
        }

        _error = null;
        _banner = null;
        if (!_ctx.Validate())
        {
            _error = L["Po.FixErrors"];
            return null;
        }

        _busy = true;
        var request = _form.ToRequest();
        var result = _po is null
            ? await Orders.CreateOrderAsync(request, _cts.Token)
            : await Orders.UpdateOrderAsync(_po.Id, request, _cts.Token);
        _busy = false;
        if (result.IsOk)
        {
            await AcceptAsync(result.Value!);
            return result.Value;
        }

        if (result.Status == ApiStatus.Invalid)
        {
            var unmatched = _validator?.ShowProblem(result.Problem) ?? [];
            _error = ProblemText.Banner(result.Problem, unmatched, @"^supplierId$", @"^lines\[\d+\]\.(orderedQty|costPerUnit)$")
                ?? result.Problem.Message ?? L["Po.FixErrors"].Value;
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            _error = Failure(result.Status, result.Problem, L["Po.NotDraft"]);
        }

        return null;
    }

    private async Task AcceptAsync(PurchaseOrderDto po)
    {
        _po = po;
        _dirty = false;
        await EnsureProductsAsync(po.Lines.Select(l => l.ProductId));
        FillFrom(po);
        await OnSaved.InvokeAsync(po);
    }

    private void OpenSend()
    {
        _dialogError = null;
        _sending = true;
    }

    private async Task SendAsync(bool email)
    {
        _dialogError = null;
        if (IsDraft && (_po is null || _dirty))
        {
            if (await SaveAsync() is null)
            {
                _sending = false;
                return;
            }
        }

        if (_po is null)
        {
            return;
        }

        _busy = true;
        var result = await Orders.SendOrderAsync(_po.Id, new SendPurchaseOrderRequest(email), _cts.Token);
        _busy = false;
        if (result.IsOk)
        {
            _sending = false;
            await AcceptAsync(result.Value!);
            _banner = email ? L["Po.SentEmail", _po.Number, SupplierEmail ?? ""] : L["Po.SentMarked", _po.Number];
            return;
        }

        if (result.Status != ApiStatus.Cancelled)
        {
            _dialogError = Failure(result.Status, result.Problem, L["Po.SendConflict"]);
        }
    }

    private async Task CancelPoAsync()
    {
        if (_po is null)
        {
            return;
        }

        _busy = true;
        _dialogError = null;
        var result = await Orders.CancelOrderAsync(_po.Id, _cts.Token);
        _busy = false;
        if (result.IsOk)
        {
            _cancelling = false;
            await AcceptAsync(result.Value!);
            _banner = L["Po.Cancelled", _po.Number];
            return;
        }

        if (result.Status != ApiStatus.Cancelled)
        {
            _dialogError = Failure(result.Status, result.Problem, L["Po.CancelConflict"]);
        }
    }

    private void CloseDialogs()
    {
        _sending = false;
        _cancelling = false;
        _dialogError = null;
    }

    /// <summary>Prints what is on screen (unsaved edits included) on A4.</summary>
    private async Task PrintAsync()
    {
        _error = null;
        var store = await Settings.GetStoreAsync(_cts.Token);
        var html = Layout.BuildPurchaseOrder(ToDocument(), store.IsOk ? store.Value : null);
        PrintResult printed;
        try
        {
            printed = await Printer.PrintHtmlAsync(html, PrintPageSize.A4, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!printed.Succeeded)
        {
            _error = printed.Status == PrinterStatus.Unsupported ? L["Print.Unsupported"] : L["Print.Failed"];
        }
    }

    private PurchaseOrderDto ToDocument()
    {
        var supplier = Supplier;
        var lines = _form.Lines.Select(l => new PurchaseOrderLineDto(Guid.Empty, l.ProductId, l.ProductName, l.Sku, l.UnitName, l.QtyInBase,
            l.OrderedQty, l.ReceivedQty, l.CostPerUnit, l.LineTotal, l.StockOnHand, l.ReorderLevel, l.Note)).ToList();
        return new PurchaseOrderDto(
            _po?.Id ?? Guid.Empty,
            Number,
            _form.SupplierId ?? Guid.Empty,
            supplier?.Name ?? _po?.SupplierName ?? "",
            supplier?.Email ?? _po?.SupplierEmail,
            supplier?.PaymentTerms ?? _po?.PaymentTerms,
            Status,
            _form.ExpectedDate,
            _form.Note,
            _form.Total,
            _po?.CreatedAt ?? DateTime.UtcNow,
            _po?.CreatedByName ?? Access.User?.Name ?? "",
            _po?.SentAt,
            lines);
    }

    private string Failure(ApiStatus status, Problem problem, string conflict) => status switch
    {
        ApiStatus.Offline => L["State.OfflineBody"],
        ApiStatus.Forbidden => L["Inventory.Forbidden"],
        ApiStatus.Conflict => problem.Message ?? conflict,
        ApiStatus.NotFound => L["Po.NotFound"],
        _ => problem.Message ?? L["State.ErrorBody"],
    };

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
