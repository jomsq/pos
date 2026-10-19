using System.Globalization;
using Contracts.Common;
using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using UI.Components;
using UI.Services.Api;

namespace UI.Features.Suppliers;

/// <summary>
/// Suppliers + purchase orders: the supplier list on the left, the selected PO (or a new one) on the right,
/// and the supplier's recent POs. Routes: /suppliers, /suppliers/po/{id}, /suppliers/po/new?supplierId=&amp;productIds=.
/// </summary>
public partial class SuppliersPage
{
    private IReadOnlyList<SupplierDto>? _suppliers;
    private ApiStatus? _suppliersStatus;
    private PurchasingSummaryDto? _summary;
    private IReadOnlyList<PurchaseOrderListItemDto>? _recent;
    private ApiStatus? _recentStatus;
    private Guid? _selectedId;
    private Guid? _recentFor;
    private Guid? _autoPoId;
    private bool _editing;
    private SupplierDto? _editSupplier;

    [Parameter] public Guid? Id { get; set; }

    [SupplyParameterFromQuery(Name = "supplierId")] public Guid? SupplierId { get; set; }

    [SupplyParameterFromQuery(Name = "productIds")] public string? ProductIds { get; set; }

    [Inject] private ISupplierClient SupplierApi { get; set; } = default!;

    [Inject] private IPurchaseOrderClient Orders { get; set; } = default!;

    protected override PermissionKey Permission => PermissionKey.ManageStock;

    protected override string FeatureName => L["Nav.Suppliers"];

    /// <summary>Suppliers and POs can be changed only with ManageStock = Allowed; Pin roles see them read-only.</summary>
    private bool CanWrite => Mode == PermissionMode.Allowed;

    private bool IsNew => Id is null && Nav.ToBaseRelativePath(Nav.Uri).Split('?')[0].TrimEnd('/').EndsWith("po/new", StringComparison.OrdinalIgnoreCase);

    /// <summary>The PO in the right column: the routed one, or the supplier's open PO.</summary>
    private Guid? PanelPoId => Id ?? (IsNew ? null : _autoPoId);

    private IReadOnlyList<Guid> ProductIdList => (ProductIds ?? "")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(s => Guid.TryParse(s, out var id) ? id : Guid.Empty)
        .Where(id => id != Guid.Empty)
        .ToList();

    private SupplierDto? Selected => _suppliers?.FirstOrDefault(s => s.Id == _selectedId);

    protected override async Task OnReadyAsync()
    {
        // /suppliers?supplierId=X → /suppliers/po/new?supplierId=X keeps every parameter the same, so Blazor
        // does not set parameters again: follow the address itself.
        Nav.LocationChanged += OnLocationChanged;
        var summary = LoadSummaryAsync();
        await LoadSuppliersAsync();
        await summary;
        await SyncSelectionAsync();
    }

    protected override ValueTask DisposeCoreAsync()
    {
        Nav.LocationChanged -= OnLocationChanged;
        return ValueTask.CompletedTask;
    }

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e) => _ = InvokeAsync(async () =>
    {
        if (_suppliers is not null)
        {
            await SyncSelectionAsync();
        }

        StateHasChanged();
    });

    protected override async Task OnParametersSetAsync()
    {
        if (Ready && _suppliers is not null)
        {
            await SyncSelectionAsync();
        }
    }

    private async Task LoadSuppliersAsync()
    {
        _suppliersStatus = null;
        var result = await SupplierApi.GetSuppliersAsync(includeInactive: true, Ct);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _suppliers = result.Value!.OrderBy(s => s.IsActive ? 0 : 1).ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        else
        {
            _suppliersStatus = result.Status;
        }
    }

    private async Task LoadSummaryAsync()
    {
        var result = await Orders.GetSummaryAsync(Ct);
        if (result.IsOk)
        {
            _summary = result.Value;
        }
    }

    /// <summary>Works out the selected supplier from the route and loads its recent POs.</summary>
    private async Task SyncSelectionAsync()
    {
        if (Id is not null || IsNew)
        {
            if (IsNew && SupplierId is { } preselect)
            {
                _selectedId = preselect;
            }

            if (_selectedId is { } shown && _recentFor != shown)
            {
                await LoadRecentAsync(shown);
            }

            return;
        }

        // Default to a supplier with POs in progress (the design opens on the open draft).
        var target = SupplierId ?? _selectedId
            ?? _suppliers?.FirstOrDefault(s => s.IsActive && s.OpenPoCount > 0)?.Id
            ?? _suppliers?.FirstOrDefault(s => s.IsActive)?.Id;
        if (target is null)
        {
            return;
        }

        if (target != _selectedId || _recentFor != target || _recent is null)
        {
            _selectedId = target;
            await LoadRecentAsync(target.Value);
        }

        // The supplier's PO in progress: a draft first, then the newest sent or partly received one.
        _autoPoId = _recent?
            .Where(p => p.Status is PoStatus.Draft or PoStatus.Sent or PoStatus.PartlyReceived)
            .OrderBy(p => p.Status == PoStatus.Draft ? 0 : 1)
            .ThenByDescending(p => p.CreatedAt)
            .Select(p => (Guid?)p.Id)
            .FirstOrDefault();
    }

    private async Task LoadRecentAsync(Guid supplierId)
    {
        if (_recentFor != supplierId)
        {
            _recent = null;
        }

        _recentFor = supplierId;
        _recentStatus = null;
        var result = await Orders.GetOrdersAsync(new PurchaseOrderQuery(SupplierId: supplierId, Page: 1, PageSize: 8), Ct);
        if (result.Status == ApiStatus.Cancelled || _recentFor != supplierId)
        {
            return;
        }

        if (result.IsOk)
        {
            _recent = result.Value!.Items;
        }
        else
        {
            _recentStatus = result.Status;
        }
    }

    private void SelectSupplier(Guid id) => Nav.NavigateTo(Routes.Supplier(id));

    private async Task OnPanelSupplierAsync(Guid supplierId)
    {
        if (_selectedId == supplierId && _recentFor == supplierId)
        {
            return;
        }

        _selectedId = supplierId;
        await LoadRecentAsync(supplierId);
    }

    private async Task OnPoSavedAsync(PurchaseOrderDto po)
    {
        _selectedId = po.SupplierId;
        var summary = LoadSummaryAsync();
        var suppliers = LoadSuppliersAsync();
        await LoadRecentAsync(po.SupplierId);
        await summary;
        await suppliers;
        if (Id != po.Id)
        {
            Nav.NavigateTo(Routes.PurchaseOrder(po.Id), replace: IsNew);
        }
    }

    private void OpenSupplierDialog(SupplierDto? supplier)
    {
        _editSupplier = supplier;
        _editing = true;
    }

    private async Task OnSupplierSavedAsync(SupplierDto saved)
    {
        _editing = false;
        await LoadSuppliersAsync();
        await LoadSummaryAsync();
        if (_editSupplier is null)
        {
            SelectSupplier(saved.Id);
        }
    }

    /// <summary>"Noodles, canned, household · 0917 000 0000", or the delivery days / terms / notes when there is no phone.</summary>
    private string Meta(SupplierDto s)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(s.CategoriesNote))
        {
            parts.Add(s.CategoriesNote);
        }

        if (!string.IsNullOrWhiteSpace(s.Phone))
        {
            parts.Add(s.Phone);
        }
        else if (!string.IsNullOrWhiteSpace(s.DeliveryDays))
        {
            parts.Add(L["Suppliers.Delivers", s.DeliveryDays]);
        }
        else if (!string.IsNullOrWhiteSpace(s.Notes))
        {
            parts.Add(s.Notes);
        }

        if (!s.IsActive)
        {
            parts.Add(L["Suppliers.Inactive"]);
        }

        return string.Join(" · ", parts);
    }

    private string SupplierFacts(SupplierDto s)
    {
        var parts = new[] { s.PaymentTerms, s.DeliveryDays is null ? null : L["Suppliers.Delivers", s.DeliveryDays].Value, s.Email, s.Phone }
            .Where(p => !string.IsNullOrWhiteSpace(p));
        var facts = string.Join(" · ", parts);
        return string.IsNullOrEmpty(facts) ? L["Suppliers.NoOpenBody"] : facts;
    }

    /// <summary>"Oct 12 · expected Oct 15".</summary>
    private string RecentDate(PurchaseOrderListItemDto po)
    {
        var created = UI.Services.Fmt.ToLocal(po.CreatedAt).ToString("MMM d", CultureInfo.InvariantCulture);
        return po.ExpectedDate is { } expected && po.Status is not (PoStatus.Received or PoStatus.Cancelled)
            ? L["Suppliers.RecentExpected", created, StockText.DayShort(expected)]
            : created;
    }
}
