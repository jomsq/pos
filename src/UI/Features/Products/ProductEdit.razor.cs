using System.Text.RegularExpressions;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Pricing;
using UI.Components;
using UI.Platform;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Products;

/// <summary>Add or edit a product: basics, units, pricing tiers with margin warnings, stock and flags.</summary>
public partial class ProductEdit : IAsyncDisposable
{
    private static readonly string[] DefaultUnits = ["pc", "pack", "box", "kg"];
    private readonly CancellationTokenSource _cts = new();
    private ProductForm _form = new();
    private EditContext? _ctx;
    private ContractValidator? _validator;
    private InputText? _barcodeInput;
    private ProductDto? _product;
    private IReadOnlyList<CategoryDto> _categories = [];
    private IReadOnlyList<SupplierDto>? _suppliers;
    private bool _addingCategory;
    private bool _savingCategory;
    private string _newCategory = "";
    private string? _categoryError;
    private decimal _floor = 0.06m;
    private ApiStatus? _loadStatus;
    private string? _error;
    private string? _savedMessage;
    private bool _busy;
    private bool _generating;
    private IAsyncDisposable? _hotkeys;

    [Parameter] public Guid? Id { get; set; }

    [SupplyParameterFromQuery] public string? Barcode { get; set; }

    [SupplyParameterFromQuery(Name = "name")] public string? NameQuery { get; set; }

    [SupplyParameterFromQuery] public string? ReturnUrl { get; set; }

    [Inject] private ICatalogClient Catalog { get; set; } = default!;

    [Inject] private ISettingsClient Settings { get; set; } = default!;

    [Inject] private ISupplierClient Suppliers { get; set; } = default!;

    [Inject] private IHotkeyService Hotkeys { get; set; } = default!;

    [Inject] private NavigationManager Nav { get; set; } = default!;

    private bool IsNew => Id is null;

    private decimal Floor => _floor;

    private string BackUrl => IsSafeLocal(ReturnUrl) ? ReturnUrl! : Routes.Products;

    private IEnumerable<string> BaseUnits => DefaultUnits.Contains(_form.BaseUnit) ? DefaultUnits : DefaultUnits.Append(_form.BaseUnit);

    private decimal? RetailMargin => ProductForm.Margin(_form.RetailPrice, _form.CostPrice);

    /// <summary>Active suppliers, plus the current one if it has since been deactivated.</summary>
    private IEnumerable<SupplierDto> SupplierOptions => (_suppliers ?? []).Where(s => s.IsActive || s.Id == _form.PreferredSupplierId);

    /// <summary>Soft warnings: tiers (or retail) whose margin is below the floor in Settings. Saving is still allowed.</summary>
    public IReadOnlyList<string> MarginWarnings
    {
        get
        {
            var warnings = new List<string>();
            if (_form.CostPrice <= 0)
            {
                return warnings;
            }

            if (RetailMargin is { } retail && retail < Floor)
            {
                warnings.Add(L["ProductEdit.MarginWarn", L["ProductEdit.RetailWord"], Fmt.Percent(retail), Fmt.Rate(Floor)]);
            }

            foreach (var tier in _form.Tiers.Where(t => t.Price > 0))
            {
                if (ProductForm.Margin(tier.Price, _form.CostPrice) is { } m && m < Floor)
                {
                    var name = string.IsNullOrWhiteSpace(tier.Name) ? L["ProductEdit.TierWord"].Value : tier.Name;
                    warnings.Add(L["ProductEdit.MarginWarn", name, Fmt.Percent(m), Fmt.Rate(Floor)]);
                }
            }

            return warnings;
        }
    }

    private string StockBreakdown
    {
        get
        {
            var biggest = _form.Units.Where(u => u.QtyInBase > 1).OrderByDescending(u => u.QtyInBase).FirstOrDefault();
            if (_product is null || biggest is null || _product.StockOnHand < biggest.QtyInBase)
            {
                return L["ProductEdit.ChangeStock"];
            }

            var packs = decimal.Floor(_product.StockOnHand / biggest.QtyInBase);
            var rest = _product.StockOnHand - packs * biggest.QtyInBase;
            return L["ProductEdit.Breakdown", Fmt.Qty(packs), Units.Plural(biggest.Name, packs), Fmt.Qty(rest), Units.Plural(_form.BaseUnit, rest)];
        }
    }

    protected override async Task OnParametersSetAsync()
    {
        if (_ctx is null || (_product?.Id != Id && !(IsNew && _product is null)))
        {
            await LoadAsync();
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _hotkeys = await Hotkeys.RegisterAsync(["Ctrl+S"], async _ =>
            {
                await InvokeAsync(() => SubmitAsync(addAnother: false));
            });
        }
    }

    private async Task LoadAsync()
    {
        _loadStatus = null;
        _ctx = null;
        var categoriesTask = Catalog.GetCategoriesAsync(_cts.Token);
        var storeTask = Settings.GetStoreAsync(_cts.Token);
        var suppliersTask = Suppliers.GetSuppliersAsync(includeInactive: true, _cts.Token);

        if (IsNew)
        {
            _product = null;
            _form = new ProductForm { Barcode = Barcode, Name = NameQuery ?? "" };
        }
        else
        {
            var result = await Catalog.GetProductAsync(Id!.Value, _cts.Token);
            if (!result.IsOk)
            {
                if (result.Status != ApiStatus.Cancelled)
                {
                    _loadStatus = result.Status;
                }

                return;
            }

            _product = result.Value!;
            _form = ProductForm.From(_product);
        }

        var categories = await categoriesTask;
        _categories = categories.IsOk ? categories.Value!.OrderBy(c => c.Name).ToList() : [];
        var store = await storeTask;
        if (store.IsOk)
        {
            _floor = store.Value!.MarginWarnFloor;
        }

        // Suppliers need ManageStock; without it the select stays read-only and the saved value is kept.
        var suppliers = await suppliersTask;
        _suppliers = suppliers.IsOk ? suppliers.Value!.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList() : null;

        _ctx = new EditContext(_form);
    }

    private void StartNewCategory()
    {
        _addingCategory = true;
        _newCategory = "";
        _categoryError = null;
    }

    private async Task OnNewCategoryKey(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
        {
            await AddCategoryAsync();
        }
        else if (e.Key == "Escape")
        {
            _addingCategory = false;
        }
    }

    /// <summary>Creates the category (POST /api/categories) and selects it.</summary>
    private async Task AddCategoryAsync()
    {
        var name = _newCategory.Trim();
        _categoryError = null;
        if (name.Length == 0)
        {
            _categoryError = L["ProductEdit.CategoryNameRequired"];
            return;
        }

        var existing = _categories.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            _form.CategoryId = existing.Id;
            _addingCategory = false;
            return;
        }

        _savingCategory = true;
        var result = await Catalog.CreateCategoryAsync(new SaveCategoryRequest(name), _cts.Token);
        _savingCategory = false;
        if (result.IsOk)
        {
            _categories = _categories.Append(result.Value!).OrderBy(c => c.Name).ToList();
            _form.CategoryId = result.Value!.Id;
            _ctx?.NotifyFieldChanged(new FieldIdentifier(_form, nameof(ProductForm.CategoryId)));
            _addingCategory = false;
            return;
        }

        _categoryError = result.Status switch
        {
            ApiStatus.Cancelled => null,
            ApiStatus.Offline => L["State.OfflineBody"],
            ApiStatus.Forbidden => L["ProductEdit.Forbidden"],
            ApiStatus.Conflict => result.Problem.Message ?? L["ProductEdit.CategoryExists"].Value,
            ApiStatus.Invalid => result.Problem.For("name").FirstOrDefault() ?? result.Problem.Message ?? L["ProductEdit.CategoryNameRequired"].Value,
            _ => result.Problem.Message ?? L["State.ErrorBody"].Value,
        };
    }

    private IEnumerable<(FieldIdentifier Field, string Message)> ExtraProblems() =>
        _form.Problems().Select(p => (new FieldIdentifier(p.Model, p.Field), (string)L[p.Key]));

    /// <summary>"tiers[0].price" → that tier row's Price field.</summary>
    private FieldIdentifier? ResolveServerField(string key)
    {
        var match = Regex.Match(key, @"^(tiers|units)\[(\d+)\]\.(\w+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        if (!match.Success)
        {
            return null;
        }

        var index = int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        var prop = char.ToUpperInvariant(match.Groups[3].Value[0]) + match.Groups[3].Value[1..];
        object? row = match.Groups[1].Value.Equals("tiers", StringComparison.OrdinalIgnoreCase)
            ? _form.Tiers.ElementAtOrDefault(index)
            : _form.Units.ElementAtOrDefault(index);
        return row is null ? null : new FieldIdentifier(row, prop);
    }

    private void AddTier()
    {
        if (_form.Tiers.Count < ProductForm.MaxTiers)
        {
            var previous = _form.Tiers.LastOrDefault(t => t.Mode == TierMode.MinQty);
            _form.Tiers.Add(new TierRow { MinQty = previous?.MinQty is { } q ? q * 2 : 12 });
        }
    }

    /// <summary>A scanned UPC-A arrives as 12 digits: show it with its leading 0 (EAN-13).</summary>
    private void OnBarcodeChanged()
    {
        _savedMessage = null;
        _form.Barcode = Ean13.Normalize(_form.Barcode);
    }

    private static void NormalizeUnitBarcode(UnitRow unit) => unit.Barcode = Ean13.Normalize(unit.Barcode);

    private async Task FocusBarcodeAsync()
    {
        if (_barcodeInput?.Element is { } element)
        {
            await element.FocusAsync();
        }
    }

    private async Task GenerateAsync()
    {
        _generating = true;
        _error = null;
        var result = await Catalog.GenerateBarcodeAsync(_cts.Token);
        _generating = false;
        if (result.IsOk)
        {
            _form.Barcode = result.Value!.Barcode;
            _ctx?.NotifyFieldChanged(new FieldIdentifier(_form, nameof(ProductForm.Barcode)));
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            _error = result.IsOffline ? L["State.OfflineBody"] : L["ProductEdit.GenerateFailed"];
        }
    }

    private async Task SubmitAsync(bool addAnother)
    {
        if (_ctx is null || _busy)
        {
            return;
        }

        if (_ctx.Validate())
        {
            await SaveAsync(addAnother);
        }

        StateHasChanged();
    }

    private async Task SaveAsync(bool addAnother)
    {
        _busy = true;
        _error = null;
        _savedMessage = null;
        var request = _form.ToRequest(IsNew);
        var result = IsNew
            ? await Catalog.CreateProductAsync(request, _cts.Token)
            : await Catalog.UpdateProductAsync(Id!.Value, request, _cts.Token);
        _busy = false;

        if (result.IsOk)
        {
            if (addAnother)
            {
                _savedMessage = L["ProductEdit.SavedNamed", result.Value!.Name];
                _form = new ProductForm { BaseUnit = _form.BaseUnit, CategoryId = _form.CategoryId };
                _ctx = new EditContext(_form);
                return;
            }

            Nav.NavigateTo(BackUrl);
            return;
        }

        switch (result.Status)
        {
            case ApiStatus.Cancelled:
                return;
            case ApiStatus.Offline:
                _error = L["State.OfflineBody"];
                return;
            case ApiStatus.Invalid:
            case ApiStatus.Conflict:
                var unmatched = _validator?.ShowProblem(result.Problem) ?? [];
                if (result.Status == ApiStatus.Conflict && result.Problem.Errors.Count == 0)
                {
                    // 409 without field errors: duplicate barcode or SKU.
                    var message = result.Problem.Message ?? L["ProductEdit.Duplicate"];
                    var field = message.Contains("sku", StringComparison.OrdinalIgnoreCase) ? nameof(ProductForm.Sku) : nameof(ProductForm.Barcode);
                    _validator?.ShowProblem(new Problem(null, null, new Dictionary<string, string[]> { [field] = [message] }));
                    _error = message;
                }
                else
                {
                    _error = unmatched.Count > 0 ? string.Join(" ", unmatched) : result.Problem.Title ?? L["ProductEdit.FixErrors"];
                }

                return;
            case ApiStatus.Forbidden:
                _error = L["ProductEdit.Forbidden"];
                return;
            default:
                _error = result.Problem.Message ?? L["State.ErrorBody"];
                return;
        }
    }

    private static string SignedPercent(decimal ratio) => (ratio < 0 ? Fmt.Minus : "+") + Fmt.Percent(Math.Abs(ratio));

    private static bool IsSafeLocal(string? url) => !string.IsNullOrEmpty(url) && url.StartsWith('/') && !url.StartsWith("//", StringComparison.Ordinal);

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _cts.Dispose();
        if (_hotkeys is not null)
        {
            await _hotkeys.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}
