using Contracts.Common;
using Contracts.Sales;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Sales;

/// <summary>
/// Counter › Sales history: today's sales on this counter, search by SI number (typed, or the receipt barcode
/// "SI-00000418" scanned), the receipt as printed, reprint and refund.
/// </summary>
public partial class CounterSales
{
    private static readonly string[] Chords = ["Escape", "F11"];
    private ElementReference _searchInput;
    private PagedResult<SaleListItemDto>? _page;
    private ApiStatus? _listStatus;
    private SaleDetailDto? _detail;
    private ApiStatus? _detailStatus;
    private Guid? _selectedId;
    private string _search = "";
    private string? _searched;
    private string? _message;
    private bool _messageOk;
    private bool _busy;
    private bool _refunding;
    private bool _focused;

    [Inject] private ISalesClient Sales { get; set; } = default!;

    [Inject] private ReceiptPrinting Printing { get; set; } = default!;

    protected override IReadOnlyCollection<string> HotkeyChords => Chords;

    private PermissionMode RefundMode => Counter.ModeFor(PermissionKey.Refund);

    private string? RefundDenied => RefundMode == PermissionMode.Denied ? L["Refund.Denied"].Value : null;

    private string RowMeta(SaleListItemDto sale)
    {
        var methods = string.Join(" + ", sale.Methods.Select(Printing.MethodName));
        var when = Fmt.ToLocal(sale.CreatedAt).Date == DateTime.Today ? Fmt.Time(sale.CreatedAt) : Fmt.DateShort(Fmt.ToLocal(sale.CreatedAt)) + " " + Fmt.Time(sale.CreatedAt);
        return string.Join(" · ", new[] { when, sale.CashierName, L["CounterSales.Lines", sale.LineCount].Value, methods }.Where(s => !string.IsNullOrEmpty(s)));
    }

    protected override async Task<bool> OnCounterReadyAsync()
    {
        await LoadListAsync();
        return true;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);
        if (Ready && !_focused && !_refunding)
        {
            _focused = true;
            try
            {
                await _searchInput.FocusAsync();
            }
            catch (InvalidOperationException)
            {
                // not rendered yet
            }
        }
    }

    protected override async Task OnHotkeyAsync(string chord)
    {
        if (_refunding)
        {
            return;
        }

        if (chord == "Escape")
        {
            Back();
        }
        else if (chord == "F11")
        {
            await ReprintAsync();
        }
    }

    private async Task LoadListAsync()
    {
        _listStatus = null;
        _page = null;
        var today = DateOnly.FromDateTime(DateTime.Now);

        // An SI search looks at every day on this counter (a customer may bring back yesterday's receipt).
        var query = string.IsNullOrWhiteSpace(_searched)
            ? new SaleQuery(From: today, To: today, PageSize: 100)
            : new SaleQuery(SiNo: _searched, PageSize: 20);
        var result = await Sales.GetSalesAsync(query, Ct);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _page = result.Value!;
            if (!string.IsNullOrWhiteSpace(_searched) && _page.Items.Count == 1)
            {
                await SelectAsync(_page.Items[0].Id);
            }
        }
        else if (result.Status == ApiStatus.NoContent)
        {
            _page = new PagedResult<SaleListItemDto>([], 0, 1, query.PageSize);
        }
        else
        {
            _listStatus = result.Status;
        }
    }

    private async Task OnSearchKey(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
        {
            _searched = _search.Trim();
            _search = "";
            await LoadListAsync();
        }
    }

    private async Task ClearSearchAsync()
    {
        _searched = null;
        _search = "";
        await LoadListAsync();
    }

    private async Task SelectAsync(Guid id)
    {
        _selectedId = id;
        _message = null;
        await ReloadDetailAsync();
    }

    private async Task ReloadDetailAsync()
    {
        if (_selectedId is not { } id)
        {
            return;
        }

        _detail = null;
        _detailStatus = null;
        var result = await Sales.GetSaleAsync(id, Ct);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _detail = result.Value!;
        }
        else
        {
            _detailStatus = result.Status;
        }
    }

    private async Task ReprintAsync()
    {
        if (_detail is null || _busy)
        {
            return;
        }

        _busy = true;
        _message = null;
        var result = await Sales.ReprintAsync(_detail.Receipt.Id, Ct);
        if (result.IsOk)
        {
            var printed = await Printing.PrintReceiptAsync(result.Value!, openDrawer: false, Ct);
            _detail = _detail with { Receipt = result.Value! };
            Show(printed.Succeeded || printed.Status == PrinterStatus.Unsupported ? L["CounterSales.Reprinted", result.Value!.SiNo] : L["Print.Failed"], printed.Succeeded);
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            Show(result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"], false);
        }

        _busy = false;
    }

    private async Task ReprintRefundAsync(RefundDto refund)
    {
        _busy = true;
        _message = null;
        var result = await Sales.ReprintRefundAsync(refund.Id, Ct);
        if (result.IsOk)
        {
            var printed = await Printing.PrintRefundSlipAsync(result.Value!, openDrawer: false, reprint: true, Ct);
            Show(printed.Succeeded || printed.Status == PrinterStatus.Unsupported ? L["CounterSales.RefundReprinted", refund.Number] : L["Print.Failed"], printed.Succeeded);
        }
        else if (result.Status != ApiStatus.Cancelled)
        {
            Show(result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"], false);
        }

        _busy = false;
    }

    private void OpenRefund()
    {
        if (_detail is null || RefundMode == PermissionMode.Denied)
        {
            return;
        }

        _message = null;
        _refunding = true;
    }

    /// <summary>Saved: print the slip (a cash refund opens the drawer), then show the updated sale.</summary>
    private async Task OnRefundedAsync(RefundDto refund)
    {
        _refunding = false;
        var cash = refund.Method == PaymentMethod.Cash;
        var printed = await Printing.PrintRefundSlipAsync(refund, openDrawer: cash, reprint: false, CancellationToken.None);
        var text = L["CounterSales.RefundDone", Fmt.Peso(refund.Totals.Total), refund.Number].Value;
        if (!printed.Succeeded && printed.Status != PrinterStatus.Unsupported)
        {
            text += " " + L["CounterSales.SlipFailed"].Value;
        }
        else if (cash && !Printing.Capabilities.SupportsDrawer)
        {
            text += " " + L["CounterSales.OpenDrawerByHand"].Value;
        }

        await ReloadDetailAsync();
        await LoadListAsync();
        Show(text, printed.Succeeded || printed.Status == PrinterStatus.Unsupported);
    }

    private void Show(string message, bool ok)
    {
        _message = message;
        _messageOk = ok;
    }

    private void Back() => Nav.NavigateTo(Routes.Checkout);
}
