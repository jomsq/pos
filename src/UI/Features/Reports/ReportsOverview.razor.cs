using System.Globalization;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Contracts.Reports;
using Microsoft.AspNetCore.Components;
using UI.Platform;
using UI.Services;
using UI.Services.Api;
using UI.Services.Auth;

namespace UI.Features.Reports;

public enum RangeKind
{
    Today,
    Week,
    Month,
    Custom,
}

/// <summary>
/// Reports › Overview: net sales, transactions, basket and gross profit against the comparison period, the 14-day
/// chart, top sellers, margin by category, sales by cashier, plus low stock and expiring lots from inventory.
/// </summary>
public partial class ReportsOverview : IDisposable
{
    private static readonly RangeKind[] Ranges = [RangeKind.Today, RangeKind.Week, RangeKind.Month, RangeKind.Custom];
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private const decimal ThinMargin = 0.10m;
    private readonly CancellationTokenSource _cts = new();
    private RangeKind _range = RangeKind.Today;
    private DateOnly _from;
    private DateOnly _to;
    private DateOnly? _customFrom;
    private DateOnly? _customTo;
    private string? _customError;
    private Guid? _terminalId;
    private SalesReportDto? _report;
    private ApiStatus? _status;
    private string? _problem;
    private bool _exportOpen;
    private bool _exporting;
    private string? _banner;
    private bool _bannerOk;
    private bool _canStock;
    private IReadOnlyList<ProductListItemDto> _low = [];
    private ApiStatus? _lowStatus;
    private IReadOnlyList<LotDto> _expiring = [];
    private ApiStatus? _expStatus;

    [Inject] private IReportClient ReportsApi { get; set; } = default!;

    [Inject] private ICatalogClient Catalog { get; set; } = default!;

    [Inject] private IInventoryClient InventoryApi { get; set; } = default!;

    [Inject] private IFileSaver Files { get; set; } = default!;

    [Inject] private AccessState Access { get; set; } = default!;

    [Parameter] public IReadOnlyList<TerminalDto> Terminals { get; set; } = [];

    /// <summary>The store's today (the device clock; stores run on Asia/Manila time).</summary>
    [Parameter] public DateOnly Today { get; set; } = DateOnly.FromDateTime(DateTime.Now);

    private bool IsToday => _from == Today && _to == Today;

    private bool IsSingleDay => _from == _to;

    private bool IsEmpty => _report is { } r && r.Transactions.Value == 0 && r.NetSales.Value == 0 && r.TopSellers.Count == 0 && r.EServicesIncome == 0;

    private ReportQuery Query => new(_from, _to, _terminalId);

    private string SubLine
    {
        get
        {
            var parts = new List<string> { RangeText };
            if (_report is not null)
            {
                parts.Add(L["Reports.Updated", Fmt.Time(_report.GeneratedAt)]);
            }

            parts.Add(_terminalId is { } id ? Terminals.FirstOrDefault(t => t.Id == id)?.Name ?? "" : L["Reports.AllCountersLower"].Value);
            return string.Join(" · ", parts.Where(p => p.Length > 0));
        }
    }

    private string RangeText => IsToday
        ? L["Reports.TodayOn", Day(_from, "ddd MMM d")]
        : IsSingleDay ? Day(_from, "ddd MMM d") : Day(_from, "MMM d") + " – " + Day(_to, "MMM d");

    private string EmptyBody
    {
        get
        {
            var opened = _report?.Shifts.Where(s => DateOnly.FromDateTime(Fmt.ToLocal(s.OpenedAt)) == Today).OrderBy(s => s.OpenedAt).FirstOrDefault();
            return IsToday && opened is not null
                ? L["Reports.EmptyTodayOpened", Fmt.Time(opened.OpenedAt)]
                : L["Reports.EmptyBody"];
        }
    }

    protected override async Task OnInitializedAsync()
    {
        (_from, _to) = (Today, Today);
        await Access.EnsureLoadedAsync(_cts.Token);
        _canStock = Access.ModeFor(PermissionKey.ManageStock) != PermissionMode.Denied;
        var stock = _canStock ? LoadStockAsync() : Task.CompletedTask;
        await LoadAsync();
        await stock;
    }

    private async Task LoadAsync()
    {
        _status = null;
        _problem = null;
        _report = null;
        var result = await ReportsApi.GetSalesAsync(Query, _cts.Token);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _report = result.Value!;
        }
        else
        {
            _status = result.Status;
            _problem = result.Problem.Message;
        }
    }

    private async Task LoadStockAsync()
    {
        var lowTask = Catalog.GetProductsAsync(new ProductQuery(LowStockOnly: true, Page: 1, PageSize: 5), _cts.Token);
        var expTask = InventoryApi.GetExpiryAsync(_cts.Token);
        var low = await lowTask;
        if (low.IsOk)
        {
            _low = low.Value!.Items;
        }
        else if (low.Status == ApiStatus.Forbidden)
        {
            _canStock = false;
        }
        else if (low.Status is not (ApiStatus.Cancelled or ApiStatus.NoContent))
        {
            _lowStatus = low.Status;
        }

        var exp = await expTask;
        if (exp.IsOk)
        {
            _expiring = exp.Value!.Lots.Take(4).ToList();
        }
        else if (exp.Status is not (ApiStatus.Cancelled or ApiStatus.Forbidden))
        {
            _expStatus = exp.Status;
        }
    }

    private async Task PickRangeAsync(RangeKind range)
    {
        _range = range;
        _customError = null;
        switch (range)
        {
            case RangeKind.Today:
                (_from, _to) = (Today, Today);
                break;
            case RangeKind.Week:
                (_from, _to) = (Today.AddDays(-6), Today);
                break;
            case RangeKind.Month:
                (_from, _to) = (Today.AddDays(-29), Today);
                break;
            default:
                _customFrom ??= _from;
                _customTo ??= _to;
                return;
        }

        await LoadAsync();
    }

    private async Task ApplyCustomAsync()
    {
        _customError = null;
        if (_customFrom is not { } from || _customTo is not { } to)
        {
            _customError = L["Reports.CustomRequired"];
            return;
        }

        if (from > to)
        {
            _customError = L["Reports.CustomOrder"];
            return;
        }

        if (to.DayNumber - from.DayNumber > 365)
        {
            _customError = L["Reports.CustomTooLong"];
            return;
        }

        (_from, _to) = (from, to);
        await LoadAsync();
    }

    private async Task SeeYesterdayAsync()
    {
        var yesterday = Today.AddDays(-1);
        _range = RangeKind.Custom;
        (_customFrom, _customTo) = (yesterday, yesterday);
        (_from, _to) = (yesterday, yesterday);
        await LoadAsync();
    }

    private async Task OnCounterChangedAsync(ChangeEventArgs e)
    {
        _terminalId = Guid.TryParse(e.Value?.ToString(), out var id) ? id : null;
        await LoadAsync();
    }

    private async Task ExportAsync(bool daily)
    {
        _exportOpen = false;
        _exporting = true;
        _banner = null;
        var result = daily
            ? await ReportsApi.DownloadDailyAsync(Query, _cts.Token)
            : await ReportsApi.DownloadSalesLinesAsync(Query, _cts.Token);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (!result.IsOk)
        {
            _exporting = false;
            _bannerOk = false;
            _banner = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["Reports.ExportFailed"];
            return;
        }

        var file = result.Value!;
        var saved = await Files.SaveAsync(file.FileName, file.ContentType, file.Bytes, _cts.Token);
        _exporting = false;
        _bannerOk = saved.Succeeded;
        _banner = saved.Succeeded
            ? saved.Location is null ? L["Files.Saved", file.FileName] : L["Files.SavedTo", file.FileName, saved.Location]
            : L["Files.SaveFailed", file.FileName];
    }

    private string RangeName(RangeKind range) => range switch
    {
        RangeKind.Today => L["Reports.RangeToday"],
        RangeKind.Week => L["Reports.Range7"],
        RangeKind.Month => L["Reports.Range30"],
        _ => L["Reports.RangeCustom"],
    };

    internal sealed record KpiView(string Key, string Label, string Value, string Delta, string Tone);

    private IEnumerable<KpiView> Kpis(SalesReportDto r)
    {
        var vs = CompareLabel(r);
        yield return new KpiView("sales", IsToday ? L["Reports.KpiSalesToday"] : L["Reports.KpiSales"], Fmt.Peso(r.NetSales.Value), Delta(r.NetSales, vs), Tone(r.NetSales.Change));
        yield return new KpiView("tx", L["Reports.KpiTransactions"], r.Transactions.Value.ToString("#,##0", Invariant), Delta(r.Transactions, vs), Tone(r.Transactions.Change));
        yield return new KpiView("basket", L["Reports.KpiBasket"], Fmt.Peso(r.AverageBasket.Value), Delta(r.AverageBasket, vs), Tone(r.AverageBasket.Change));

        var margin = L["Reports.MarginLine", Fmt.Percent(r.Margin)].Value;
        string gpDelta;
        string gpTone;
        if (r.PreviousMargin is { } previous)
        {
            var points = Math.Round((r.Margin - previous) * 100, 1);
            gpDelta = margin + " · " + (points > 0
                ? L["Reports.PointsUp", points.ToString("0.0", Invariant)]
                : points < 0 ? L["Reports.PointsDown", Math.Abs(points).ToString("0.0", Invariant)] : L["Reports.PointsSame"]);
            gpTone = points > 0 ? "up" : points < 0 ? "down" : "flat";
        }
        else
        {
            gpDelta = margin;
            gpTone = "flat";
        }

        yield return new KpiView("gp", L["Reports.KpiProfit"], Fmt.Peso(r.GrossProfit.Value), gpDelta, gpTone);
        yield return new KpiView("eservices", L["Reports.KpiEServices"], Fmt.Peso(r.EServicesIncome), L["Reports.KpiEServicesSub"], "flat");
    }

    /// <summary>"vs last Thursday" for one day (same weekday a week before), "vs previous 7 days" otherwise.</summary>
    private string CompareLabel(SalesReportDto r) => r.From == r.To
        ? L["Reports.VsWeekday", r.ComparedFrom.DayOfWeek.ToString()]
        : L["Reports.VsPrevious", r.To.DayNumber - r.From.DayNumber + 1];

    private string Delta(KpiDto kpi, string vs)
    {
        if (kpi.Change is not { } change)
        {
            return L["Reports.NoComparison"];
        }

        var pct = Math.Round(change * 100, 0, MidpointRounding.AwayFromZero);
        var sign = pct > 0 ? "+" : pct < 0 ? Fmt.Minus : "";
        return sign + Math.Abs(pct).ToString("0", Invariant) + "% " + vs;
    }

    private static string Tone(decimal? change) => change switch
    {
        null => "flat",
        > 0 => "up",
        < 0 => "down",
        _ => "flat",
    };

    private string DailyRange(SalesReportDto r) => r.Daily.Count == 0
        ? ""
        : Day(r.Daily[0].Date, "MMM d") + " – " + Day(r.Daily[^1].Date, "MMM d");

    private string CategoryName(CategoryMarginDto c) => c.CategoryId is null ? L["Reports.Uncategorised"] : c.Name;

    private static decimal MarginScale(SalesReportDto r) => Math.Max(0.25m, r.Categories.Count == 0 ? 0 : r.Categories.Max(c => c.Margin));

    private string? ThinNames(SalesReportDto r)
    {
        var thin = r.Categories.Where(c => c.Margin < ThinMargin).Select(CategoryName).ToList();
        return thin.Count == 0 ? null : string.Join(", ", thin);
    }

    private static string Width(decimal value, decimal max) =>
        (max <= 0 ? 0 : Math.Clamp(value / max * 100, 0, 100)).ToString("0.#", Invariant) + "%";

    private string ShiftMeta(CashierShiftDto s)
    {
        var day = IsSingleDay ? "" : Fmt.DateShort(Fmt.ToLocal(s.OpenedAt)) + ", ";
        var when = s.IsOpen || s.ClosedAt is null
            ? L["Reports.ShiftFrom", day + Fmt.Time(s.OpenedAt)].Value
            : L["Reports.ShiftSpan", day + Fmt.Time(s.OpenedAt), Fmt.Time(s.ClosedAt.Value)].Value;
        var parts = new List<string> { when, s.TerminalCode, L["Reports.ShiftSales", s.SalesCount] };
        if (s.IsOpen)
        {
            parts.Add(L["Reports.ShiftOpen"]);
        }
        else if (s.Variance is { } v)
        {
            parts.Add(v < 0 ? L["Reports.Short", Fmt.Peso(v)] : v > 0 ? L["Reports.Over", "+" + Fmt.Peso(v)] : L["Reports.Balanced"]);
        }

        return string.Join(" · ", parts);
    }

    private string WhenText(LotDto lot) => lot.Status == ExpiryStatus.Expired || lot.DaysToExpiry is <= 0
        ? L["Expiry.Expired"]
        : lot.DaysToExpiry == 1 ? L["Expiry.OneDay"] : L["Expiry.Days", lot.DaysToExpiry ?? 0];

    private static string WhenClass(LotDto lot) => lot.Status == ExpiryStatus.Expired || lot.DaysToExpiry is <= 0
        ? "expired"
        : lot.DaysToExpiry <= 7 ? "soon" : "later";

    private static string Day(DateOnly date, string format) => date.ToString(format, Invariant);

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
