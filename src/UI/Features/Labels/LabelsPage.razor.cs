using Contracts.Common;
using Contracts.Inventory;
using Microsoft.AspNetCore.Components;
using UI.Components;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Labels;

/// <summary>One product on the label sheet and how many labels to print for it.</summary>
public sealed class LabelPick(LabelProductDto product, int copies)
{
    public LabelProductDto Product { get; } = product;

    public int Copies { get; set; } = copies;
}

/// <summary>
/// Barcode labels: pick products (from the Products bulk bar or by scanning), set copies, choose a label size
/// and print. Bars are EAN-13 (Ean13.Encode) for valid codes and Code 39 otherwise.
/// </summary>
public partial class LabelsPage
{
    public const int PreviewMax = 24;
    private readonly List<LabelPick> _picks = [];
    private LabelSize _size = LabelSize.Roll38x25;
    private bool _showTier = true;
    private bool _adding;
    private bool _loading;
    private bool _printing;
    private ApiStatus? _status;
    private string? _loadedIds;
    private string? _message;
    private bool _messageOk;

    /// <summary>?ids=a,b,c from Products › Print labels.</summary>
    [SupplyParameterFromQuery(Name = "ids")] public string? Ids { get; set; }

    [Inject] private ICatalogClient Catalog { get; set; } = default!;

    [Inject] private IDocumentPrinter Printer { get; set; } = default!;

    [Inject] private DocumentLayout Layout { get; set; } = default!;

    protected override PermissionKey Permission => PermissionKey.EditProducts;

    protected override string FeatureName => L["Nav.Labels"];

    protected override IReadOnlyCollection<string> HotkeyChords => ["Ctrl+P"];

    private LabelSpec Spec => LabelLayout.Spec(_size);

    public int TotalLabels => _picks.Sum(p => p.Copies);

    private int MissingBarcodes => _picks.Count(p => string.IsNullOrWhiteSpace(p.Product.Barcode));

    /// <summary>"3 products · 12 labels".</summary>
    private string CountLine => L["Labels.Count",
        _picks.Count == 1 ? L["Labels.OneProduct"] : L["Labels.NProducts", _picks.Count],
        TotalLabels == 1 ? L["Labels.OneLabel"] : L["Labels.NLabels", TotalLabels]];

    private IEnumerable<LabelItem> PreviewLabels => AllLabels().Take(PreviewMax);

    protected override async Task OnReadyAsync() => await LoadAsync();

    protected override async Task OnParametersSetAsync()
    {
        if (Ready && Ids != _loadedIds)
        {
            await LoadAsync();
        }
    }

    private async Task LoadAsync()
    {
        _loadedIds = Ids;
        _status = null;
        var ids = (Ids ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Guid.TryParse(s, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Take(200)
            .ToList();
        if (ids.Count == 0)
        {
            return;
        }

        _loading = true;
        var result = await Catalog.GetByIdsAsync(ids, Ct);
        _loading = false;
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (!result.IsOk)
        {
            _status = result.Status;
            return;
        }

        // Keep the order the products were picked in.
        var byId = result.Value!.ToDictionary(p => p.Id);
        _picks.Clear();
        _picks.AddRange(ids.Where(byId.ContainsKey).Select(id => new LabelPick(byId[id], 1)));
    }

    private void ToggleAdd() => _adding = !_adding;

    private void AddPicked(PickedProduct picked)
    {
        var existing = _picks.FirstOrDefault(p => p.Product.Id == picked.Product.Id);
        if (existing is not null)
        {
            existing.Copies = Math.Min(LabelLayout.MaxCopies, existing.Copies + 1);
            return;
        }

        var p = picked.Product;
        _picks.Add(new LabelPick(new LabelProductDto(p.Id, p.Name, p.Barcode, p.BaseUnit, p.RetailPrice, p.Tiers), 1));
    }

    private static void Step(LabelPick pick, int delta) => pick.Copies = Math.Clamp(pick.Copies + delta, 0, LabelLayout.MaxCopies);

    private IEnumerable<LabelItem> AllLabels() =>
        LabelLayout.Expand(_picks.Select(p => (ToItem(p.Product), p.Copies)));

    private LabelItem ToItem(LabelProductDto p) =>
        new(p.Name, Fmt.Peso(p.RetailPrice), _showTier ? TierText(p) : null, string.IsNullOrWhiteSpace(p.Barcode) ? null : p.Barcode);

    /// <summary>"12+ ₱15.00" for the first minimum-quantity tier.</summary>
    private string? TierText(LabelProductDto p) =>
        LabelLayout.WholesaleTier(p.Tiers) is { } tier ? L["Labels.Tier", Fmt.Qty(tier.MinQty), Fmt.Peso(tier.Price)].Value : null;

    private string SizeTitle(LabelSize size) => size switch
    {
        LabelSize.Roll50x30 => L["Labels.Size50"],
        LabelSize.A4Sheet => L["Labels.SizeA4"],
        LabelSize.ShelfTag => L["Labels.SizeShelf"],
        _ => L["Labels.Size38"],
    };

    private string SizeSub(LabelSize size) => size switch
    {
        LabelSize.Roll50x30 => L["Labels.Size50Sub"],
        LabelSize.A4Sheet => L["Labels.SizeA4Sub"],
        LabelSize.ShelfTag => L["Labels.SizeShelfSub"],
        _ => L["Labels.Size38Sub"],
    };

    protected override async Task OnHotkeyAsync(string chord)
    {
        if (chord == "Ctrl+P")
        {
            await PrintAsync();
        }
    }

    private async Task PrintAsync()
    {
        if (TotalLabels == 0 || _printing)
        {
            return;
        }

        _printing = true;
        _message = null;
        var labels = AllLabels().ToList();
        var html = Layout.BuildLabels(labels, _size);
        PrintResult result;
        try
        {
            result = await Printer.PrintHtmlAsync(html, Spec.Page, Ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            _printing = false;
        }

        _messageOk = result.Succeeded;
        _message = result.Succeeded
            ? labels.Count == 1 ? L["Labels.PrintedOne", SizeTitle(_size)] : L["Labels.Printed", labels.Count, SizeTitle(_size)]
            : result.Status == PrinterStatus.Unsupported ? L["Print.Unsupported"] : L["Print.Failed"];
    }
}
