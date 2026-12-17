using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Pricing;
using Microsoft.AspNetCore.Components.Web;
using UI.Components;
using UI.Features.Shifts;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;
using UI.Services.Counter;

namespace UI.Features.Checkout;

public enum CheckoutModal
{
    None,
    Find,
    Quantity,
    Discount,
    ManualDiscountPin,
    Held,
    Void,
    Menu,
    PaidOut,
}

/// <summary>The counter checkout: scan, price tiers, discounts, holds, voids and the sale summary.</summary>
public partial class Checkout
{
    private static readonly string[] Chords =
        ["F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "Delete", "Escape", "Ctrl+E"];

    private static readonly CustomerType[] CustomerTypes = [CustomerType.Retail, CustomerType.Wholesale, CustomerType.Dealer];

    private ElementReference _scanInput;
    private DrawerOpener? _drawer;
    private string _scan = "";
    private bool _scanBusy;
    private string? _flash;
    private string? _notFoundCode;
    private string? _notFoundText;
    private string? _message;
    private string? _heldError;
    private string _findQuery = "";
    private Guid? _selectedLineId;
    private CartLine? _voidLine;
    private CartDiscount? _pendingDiscount;
    private CheckoutModal _modal = CheckoutModal.None;
    private bool _refocus = true;
    private bool _toastDismissed;
    private ReceiptDto? _lastReceipt;
    private IReadOnlyList<CustomerDto> _customers = [];

    [Inject] private ICatalogClient Catalog { get; set; } = default!;

    [Inject] private ISalesClient Sales { get; set; } = default!;

    [Inject] private ReceiptPrinting Printing { get; set; } = default!;

    [Inject] private IOfflineCapability OfflineCapability { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    /// <summary>True on the desktop once its terminal owns its sequence: the counter sells local-first and can take
    /// payment while offline. False on the web host, where the online flow is unchanged.</summary>
    private bool OfflineCapable => OfflineCapability.IsOfflineCapable;

    private IOfflineSales? OfflineSales => OfflineCapable ? Services.GetService<IOfflineSales>() : null;

    private IOfflineCatalog? OfflineCatalog => OfflineCapable ? Services.GetService<IOfflineCatalog>() : null;

    protected override IReadOnlyCollection<string> HotkeyChords => Chords;

    private IReadOnlyList<string> VoidReasons =>
        [L["Void.WrongItem"], L["Void.ChangedMind"], L["Void.PriceDispute"], L["Void.Damaged"]];

    private Guid? SelectedLineId => _selectedLineId is { } id && Cart.Find(id) is not null ? id : Cart.LastAddedLineId ?? Cart.Lines.LastOrDefault()?.Id;

    private CartLine? SelectedLine => SelectedLineId is { } id ? Cart.Find(id) : null;

    private bool CanPay => !Cart.IsEmpty && (Connection.IsOnline || OfflineCapable) && Counter.ModeFor(PermissionKey.Sell) != PermissionMode.Denied;

    private bool CanAddProducts => Counter.ModeFor(PermissionKey.EditProducts) != PermissionMode.Denied
        && Counter.User?.Role is UserRole.Owner or UserRole.Manager;

    private bool CanUseEServices => Counter.ModeFor(PermissionKey.EServices) != PermissionMode.Denied;

    private bool CanUseBackOffice => Counter.User?.Role is UserRole.Owner or UserRole.Manager;

    private bool ShowPrinterToast => !_toastDismissed && Counter.PrinterStatus is PrinterStatus.Offline or PrinterStatus.OutOfPaper;

    /// <summary>Store name from Settings (already loaded with the counter, also offline); "Mini Grocery" if blank.</summary>
    private string StoreName => string.IsNullOrWhiteSpace(Counter.Store.StoreName) ? L["App.StoreShort"] : Counter.Store.StoreName;

    private string ShiftLine
    {
        get
        {
            var shift = Counter.Shift is null ? "" : L["Checkout.ShiftNo", Counter.Shift.Number.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)].Value;
            return _lastReceipt is null ? shift : L["Checkout.LastSi", _lastReceipt.SiNo].Value + " · " + shift;
        }
    }

    private string LastSaleLine => _lastReceipt is null
        ? ""
        : L["Checkout.LastSale", _lastReceipt.SiNo, Fmt.Peso(_lastReceipt.Totals.Total), string.Join(" + ", _lastReceipt.Payments.Select(p => MethodName(p.Method)))];

    private string CustomerNote => Cart.CustomerType switch
    {
        CustomerType.Wholesale => L["Checkout.WholesaleNote", Cart.Customer?.Name ?? L["Checkout.NoCustomer"]],
        CustomerType.Dealer => L["Checkout.DealerNote", Cart.Customer?.Name ?? L["Checkout.NoCustomer"]],
        _ => L["Checkout.RetailNote"],
    };

    private string DiscountLabel => Cart.Discount.Kind switch
    {
        DiscountKind.ScPwd => L["Checkout.DiscountScPwd", Fmt.Rate(Counter.Store.ScPwdRate)],
        DiscountKind.Bnpc => L["Checkout.DiscountBnpc", Fmt.Rate(Counter.Store.BnpcRate)],
        _ => L["Checkout.DiscountManual", Fmt.Rate(Cart.Discount.ManualRate)],
    };

    private IReadOnlyList<string> IneligibleNames => Cart.Lines.Where(l => !l.Product.ScPwdEligible).Select(l => l.Product.Name).ToList();

    private decimal PendingDiscountAmount
    {
        get
        {
            if (_pendingDiscount is null)
            {
                return 0;
            }

            var inputs = Cart.PricedLines.Select(p => new CartLineInput(p.Line.Qty, p.Line.Product.RetailPrice, p.Tier.UnitPrice, p.Line.Product.ScPwdEligible, p.Line.Product.BasicNecessity, p.Line.Product.VatExempt)).ToList();
            return CartCalculator.Calculate(inputs, _pendingDiscount.ToInput(), Counter.Rates).DiscountAmount;
        }
    }

    private string PrinterToastBody => Counter.PrinterStatus == PrinterStatus.OutOfPaper
        ? L["Printer.OutOfPaperBody", Counter.LastReceipt?.SiNo ?? _lastReceipt?.SiNo ?? "-", Counter.Printer.PaperWidth == PaperWidth.Mm80 ? "80mm" : "58mm"]
        : L["Printer.OfflineBody"];

    private sealed record ActionButton(string Key, string Label, bool Danger, bool Disabled, Func<Task> Run);

    private IEnumerable<ActionButton> Actions =>
    [
        new("F4", L["Checkout.ActQuantity"], false, Cart.IsEmpty, () => { OpenQuantity(SelectedLineId); return Task.CompletedTask; }),
        new("Del", L["Checkout.ActVoid"], true, Cart.IsEmpty, () => { RequestVoid(SelectedLineId); return Task.CompletedTask; }),
        new("F5", L["Checkout.ActDiscount"], false, Cart.IsEmpty, () => { OpenModal(CheckoutModal.Discount); return Task.CompletedTask; }),
        new("F6", L["Checkout.ActHold"], false, Cart.IsEmpty, () => { OpenModal(CheckoutModal.Held); return Task.CompletedTask; }),
        new("F7", L["Checkout.ActResume"], false, false, () => { OpenModal(CheckoutModal.Held); return Task.CompletedTask; }),
        new("F9", L["Checkout.ActDrawer"], false, false, OpenDrawerAsync),
        new("F11", L["Checkout.ActReprint"], false, _lastReceipt is null, ReprintLastAsync),
        new("F10", L["Checkout.ActNewProduct"], false, !CanAddProducts, () => { AddNewProduct(); return Task.CompletedTask; }),
    ];

    protected override async Task<bool> OnCounterReadyAsync()
    {
        Cart.Changed += OnCartChanged;
        if (OfflineSales is { } offline)
        {
            _lastReceipt = await offline.GetLastReceiptAsync(Ct) ?? Counter.LastReceipt;
        }
        else
        {
            var last = await Sales.GetLastAsync(Ct);
            _lastReceipt = last.IsOk ? last.Value : Counter.LastReceipt;
        }
        if (Cart.CustomerType != CustomerType.Retail)
        {
            await LoadCustomersAsync(Cart.CustomerType);
        }

        _ = Printing.RefreshStatusAsync(Ct);
        return true;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender);
        if (Ready && _refocus && _modal == CheckoutModal.None && (_drawer?.IsAsking != true))
        {
            _refocus = false;
            try
            {
                await _scanInput.FocusAsync();
            }
            catch (InvalidOperationException)
            {
                // input not rendered yet
            }
        }
    }

    protected override async Task OnHotkeyAsync(string chord)
    {
        if (_modal != CheckoutModal.None || _drawer?.IsAsking == true)
        {
            if (chord == "Escape")
            {
                CloseModal();
            }

            return;
        }

        switch (chord)
        {
            case "Escape":
                if (_notFoundCode is not null)
                {
                    DismissNotFound();
                }
                else
                {
                    _scan = "";
                    _message = null;
                }

                break;
            case "F1":
                OpenModal(CheckoutModal.Menu);
                break;
            case "F2":
                _refocus = true;
                break;
            case "F3":
                OpenFind(_scan);
                break;
            case "F4":
                OpenQuantity(SelectedLineId);
                break;
            case "F5":
                if (!Cart.IsEmpty)
                {
                    OpenModal(CheckoutModal.Discount);
                }

                break;
            case "F6":
            case "F7":
                OpenModal(CheckoutModal.Held);
                break;
            case "F8":
                var next = CustomerTypes[(Array.IndexOf(CustomerTypes, Cart.CustomerType) + 1) % CustomerTypes.Length];
                await SetCustomerTypeAsync(next);
                break;
            case "F9":
                await OpenDrawerAsync();
                break;
            case "F10":
                AddNewProduct();
                break;
            case "F11":
                await ReprintLastAsync();
                break;
            case "F12":
                GoToPay();
                break;
            case "Delete":
                RequestVoid(SelectedLineId);
                break;
            case "Ctrl+E":
                OpenEServices();
                break;
        }
    }

    private async Task OnScanKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter")
        {
            await SubmitScanAsync();
        }
        else if (e.Key == "Delete" && string.IsNullOrEmpty(_scan))
        {
            RequestVoid(SelectedLineId);
        }
    }

    /// <summary>A barcode adds the product; text opens the search.</summary>
    public async Task SubmitScanAsync()
    {
        var text = _scan.Trim();
        if (text.Length == 0)
        {
            return;
        }

        _scan = "";
        _message = null;
        if (!IsBarcodeLike(text))
        {
            OpenFind(text);
            return;
        }

        // Scanners send UPC-A as 12 digits; products store the EAN-13 form (leading 0), online and offline.
        text = Ean13.Normalize(text)!;
        _scanBusy = true;
        var result = await Catalog.ByBarcodeAsync(text, Ct);
        _scanBusy = false;
        _refocus = true;

        switch (result.Status)
        {
            case ApiStatus.Ok:
                var lookup = result.Value!;
                AddToCart(lookup.Product, lookup.QtyInBase);
                break;
            case ApiStatus.NotFound:
                _notFoundCode = text;
                _notFoundText = null;
                _flash = null;
                break;
            case ApiStatus.Cancelled:
                break;
            case ApiStatus.Offline:
                _message = L["Checkout.ScanOffline"];
                break;
            default:
                _message = result.Problem.Message ?? L["State.ErrorBody"];
                break;
        }
    }

    /// <summary>Digits (and dashes) are treated as a barcode; anything with letters is a name search.</summary>
    public static bool IsBarcodeLike(string text) => text.Any(char.IsAsciiDigit) && text.All(c => char.IsAsciiDigit(c) || c == '-');

    private void AddToCart(CounterProductDto product, decimal qty)
    {
        var line = Cart.Add(product, qty);
        _selectedLineId = line.Id;
        _notFoundCode = null;
        _flash = L["Checkout.Added", product.Name];
    }

    private void SelectLine(Guid id)
    {
        _selectedLineId = id;
        _refocus = true;
    }

    private void StepQty(Guid id, int delta)
    {
        Cart.Step(id, delta);
        _selectedLineId = id;
        _refocus = true;
    }

    private void CycleTier(Guid id)
    {
        if (Counter.ModeFor(PermissionKey.OverrideTier) == PermissionMode.Denied)
        {
            _message = L["Checkout.TierDenied"];
            return;
        }

        Cart.CycleTier(id);
        _selectedLineId = id;
        _refocus = true;
    }

    private string TierClass(PricedLine priced) =>
        priced.Tier.Source == TierSource.Override ? "override" : priced.HasTier ? "applied" : "retail";

    private string TierSourceName(TierSource source) => source switch
    {
        TierSource.Customer => L["Checkout.SourceCustomer"],
        TierSource.Override => L["Checkout.SourceOverride"],
        _ => L["Checkout.SourceAuto"],
    };

    private string MethodName(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => L["Pay.Cash"],
        PaymentMethod.GCash => L["Pay.GCash"],
        PaymentMethod.Maya => L["Pay.Maya"],
        _ => L["Pay.Card"],
    };

    private void OpenModal(CheckoutModal modal)
    {
        _heldError = null;
        _modal = modal;
    }

    private void CloseModal()
    {
        _modal = CheckoutModal.None;
        _voidLine = null;
        _pendingDiscount = null;
        _drawer?.Cancel();
        _refocus = true;
    }

    private void OpenFind(string query)
    {
        _findQuery = query.Trim();
        _scan = "";
        OpenModal(CheckoutModal.Find);
    }

    private void PickFoundAsync(CounterProductDto product)
    {
        AddToCart(product, 1);
        CloseModal();
    }

    private void OpenQuantity(Guid? lineId)
    {
        if (lineId is null)
        {
            return;
        }

        _selectedLineId = lineId;
        OpenModal(CheckoutModal.Quantity);
    }

    private void DismissNotFound()
    {
        _notFoundCode = null;
        _refocus = true;
    }

    private void AddNewProduct()
    {
        if (!CanAddProducts)
        {
            _message = L["Checkout.AddProductDenied"];
            return;
        }

        var query = _notFoundCode is null ? "" : "&barcode=" + Uri.EscapeDataString(_notFoundCode);
        Nav.NavigateTo(Routes.ProductNew + "?returnUrl=" + Uri.EscapeDataString(Routes.Checkout) + query);
    }

    private void AddNewFromFind(string name)
    {
        CloseModal();
        if (!CanAddProducts)
        {
            _message = L["Checkout.AddProductDenied"];
            return;
        }

        Nav.NavigateTo(Routes.ProductNew + "?returnUrl=" + Uri.EscapeDataString(Routes.Checkout) + "&name=" + Uri.EscapeDataString(name));
    }

    private void RequestVoid(Guid? lineId)
    {
        if (lineId is null || Cart.Find(lineId.Value) is not { } line)
        {
            return;
        }

        switch (Counter.ModeFor(PermissionKey.VoidLine))
        {
            case PermissionMode.Denied:
                _message = L["Void.Denied"];
                break;
            case PermissionMode.Allowed:
                Cart.Void(line.Id, L["Void.ByAllowedRole"], approvalToken: null);
                _refocus = true;
                break;
            default:
                _voidLine = line;
                OpenModal(CheckoutModal.Void);
                break;
        }
    }

    private void OnVoidApproved(ApprovalOutcome outcome)
    {
        if (_voidLine is not null)
        {
            Cart.Void(_voidLine.Id, outcome.Reason ?? L["Void.WrongItem"], outcome.Token, outcome.OfflineApproverId);
        }

        CloseModal();
    }

    private void ApplyDiscountAsync(CartDiscount discount)
    {
        if (discount.Kind == DiscountKind.Manual && Counter.ModeFor(PermissionKey.ManualDiscount) == PermissionMode.Pin)
        {
            _pendingDiscount = discount;
            _modal = CheckoutModal.ManualDiscountPin;
            return;
        }

        Cart.SetDiscount(discount);
        CloseModal();
    }

    private void OnManualDiscountApproved(ApprovalOutcome outcome)
    {
        if (_pendingDiscount is not null)
        {
            Cart.SetDiscount(_pendingDiscount with { ApprovalToken = outcome.Token, OfflineApproverId = outcome.OfflineApproverId });
        }

        CloseModal();
    }

    private async Task SetCustomerTypeAsync(CustomerType type)
    {
        Cart.SetCustomer(type, null);
        if (type != CustomerType.Retail)
        {
            await LoadCustomersAsync(type);
        }

        _refocus = true;
    }

    private async Task LoadCustomersAsync(CustomerType type)
    {
        var result = await Catalog.GetCustomersAsync(type, Ct);
        _customers = result.IsOk ? result.Value! : [];
        if (Cart.Customer is null && _customers.Count > 0 && Cart.CustomerType == type)
        {
            Cart.SetCustomer(type, _customers[0]);
        }
    }

    private void OnCustomerChanged(ChangeEventArgs e)
    {
        var id = Guid.TryParse(e.Value?.ToString(), out var parsed) ? parsed : (Guid?)null;
        Cart.SetCustomer(Cart.CustomerType, _customers.FirstOrDefault(c => c.Id == id));
        _refocus = true;
    }

    private async Task HoldAsync(string? note)
    {
        if (Cart.IsEmpty)
        {
            return;
        }

        if (OfflineSales is { } offline)
        {
            var held = await offline.HoldSaleAsync(Cart.BuildHold(note), Ct);
            Cart.Clear();
            _flash = L["Held.Held", held.Code];
            CloseModal();
            return;
        }

        var result = await Sales.HoldAsync(Cart.BuildHold(note), Ct);
        if (result.IsOk)
        {
            Cart.Clear();
            _flash = L["Held.Held", result.Value!.Code];
            CloseModal();
            return;
        }

        _heldError = result.IsOffline ? L["State.OfflineBody"] : result.Problem.Message ?? L["State.ErrorBody"];
    }

    private async Task ResumeAsync(HeldSaleDto held)
    {
        _heldError = null;
        var ids = held.Lines.Select(l => l.ProductId).Distinct().ToList();

        // Local-first: offline the held list and its products come from the cached store, and the held sale is
        // removed through the offline queue. The web host never registers these and takes the online path below.
        if (OfflineSales is { } offlineSales && OfflineCatalog is { } offlineCatalog)
        {
            var found = await Task.WhenAll(ids.Select(id => offlineCatalog.GetProductAsync(id, Ct)));
            var offlineProducts = found.Where(p => p is not null).ToDictionary(p => p!.Id, p => p!);
            var offlineCustomer = held.CustomerId is { } offlineCustomerId
                ? new CustomerDto(offlineCustomerId, held.CustomerName ?? "", held.CustomerType)
                : null;
            Cart.LoadHeld(held, offlineProducts, offlineCustomer);
            if (held.CustomerType != CustomerType.Retail)
            {
                _customers = offlineCustomer is null ? [] : [offlineCustomer];
            }

            _flash = L["Held.Resumed", held.Code];
            if (offlineProducts.Count < ids.Count)
            {
                _message = L["Held.MissingProducts"];
            }

            CloseModal();
            StateHasChanged();
            await offlineSales.DeleteHeldSaleAsync(held.Id, Ct);
            return;
        }

        var lookups = await Task.WhenAll(ids.Select(id => Catalog.GetProductAsync(id, Ct)));
        if (lookups.Any(r => r.Status == ApiStatus.Cancelled))
        {
            return;
        }

        if (lookups.Any(r => r.IsOffline))
        {
            _heldError = L["State.OfflineBody"];
            return;
        }

        var products = lookups.Where(r => r.IsOk).Select(r => CartState.ToCounterProduct(r.Value!)).ToDictionary(p => p.Id);
        var customer = held.CustomerId is { } customerId
            ? new CustomerDto(customerId, held.CustomerName ?? "", held.CustomerType)
            : null;
        Cart.LoadHeld(held, products, customer);
        if (held.CustomerType != CustomerType.Retail)
        {
            var list = await Catalog.GetCustomersAsync(held.CustomerType, Ct);
            _customers = list.IsOk ? list.Value! : customer is null ? [] : [customer];
        }

        _flash = L["Held.Resumed", held.Code];
        if (products.Count < ids.Count)
        {
            _message = L["Held.MissingProducts"];
        }

        // The cart is ready: close the dialog now and remove the held sale in the background of the cashier's work.
        CloseModal();
        StateHasChanged();
        var deleted = await Sales.DeleteHeldAsync(held.Id, Ct);
        if (!deleted.IsOk && deleted.Status != ApiStatus.Cancelled)
        {
            _message = L["Held.DeleteFailed", held.Code];
        }
    }

    private async Task OpenDrawerAsync()
    {
        _message = null;
        if (_drawer is not null)
        {
            await _drawer.OpenAsync();
        }
    }

    private void OnDrawerDone(string? message)
    {
        _message = message;
        _refocus = true;
    }

    private async Task ReprintLastAsync()
    {
        _message = null;
        var last = _lastReceipt;

        // Local-first: reprint straight from the local receipt, no server round-trip.
        if (OfflineSales is { } offline)
        {
            last ??= await offline.GetLastReceiptAsync(Ct);
            if (last is null)
            {
                _message = L["Checkout.NoLastSale"];
                return;
            }

            _lastReceipt = last;
            var printedLocal = await Printing.PrintReceiptAsync(last, openDrawer: false, Ct);
            _toastDismissed = false;
            if (printedLocal.Succeeded)
            {
                _flash = L["Checkout.Reprinted", last.SiNo];
            }

            _refocus = true;
            return;
        }

        if (last is null)
        {
            var fetched = await Sales.GetLastAsync(Ct);
            if (!fetched.IsOk)
            {
                _message = fetched.Status == ApiStatus.NoContent ? L["Checkout.NoLastSale"] : fetched.IsOffline ? L["State.OfflineBody"] : L["State.ErrorBody"];
                return;
            }

            last = fetched.Value!;
        }

        var reprint = await Sales.ReprintAsync(last.Id, Ct);
        if (!reprint.IsOk)
        {
            _message = reprint.IsOffline ? L["State.OfflineBody"] : reprint.Problem.Message ?? L["State.ErrorBody"];
            return;
        }

        _lastReceipt = reprint.Value!;
        var printed = await Printing.PrintReceiptAsync(reprint.Value!, openDrawer: false, Ct);
        _toastDismissed = false;
        if (printed.Succeeded)
        {
            _flash = L["Checkout.Reprinted", reprint.Value!.SiNo];
        }

        _refocus = true;
    }

    private async Task RetryConnectionAsync()
    {
        var result = await Sales.GetLastAsync(Ct);
        if (result.IsOk)
        {
            _lastReceipt = result.Value;
        }
    }

    /// <summary>E-services keep the cart as it is; the cashier comes back to it with Esc.</summary>
    private void OpenEServices()
    {
        if (!CanUseEServices)
        {
            _message = L["Checkout.EServicesDenied"];
            return;
        }

        if (!Connection.IsOnline)
        {
            _message = L["Sync.NeedsInternet"];
            return;
        }

        Nav.NavigateTo(Routes.EServices);
    }

    private void GoToPay()
    {
        if (Cart.IsEmpty)
        {
            return;
        }

        if (!Connection.IsOnline && !OfflineCapable)
        {
            _message = L["Checkout.Reconnect"];
            return;
        }

        if (Counter.ModeFor(PermissionKey.Sell) == PermissionMode.Denied)
        {
            _message = L["Checkout.SellDenied"];
            return;
        }

        Nav.NavigateTo(Routes.Pay);
    }

    private async Task OnMenuAsync(CounterMenuItem item)
    {
        CloseModal();
        switch (item)
        {
            case CounterMenuItem.CloseShift:
                Nav.NavigateTo(Routes.ShiftClose);
                break;
            case CounterMenuItem.BackOffice:
                Nav.NavigateTo(Routes.Products);
                break;
            case CounterMenuItem.SalesHistory:
                Nav.NavigateTo(Routes.CounterSales);
                break;
            case CounterMenuItem.PaidOut:
                OpenModal(CheckoutModal.PaidOut);
                break;
            case CounterMenuItem.EndOfDay:
                Nav.NavigateTo(Routes.ShiftCloseEndOfDay);
                break;
            case CounterMenuItem.SignOut:
                await Session.SignOutAsync(Ct);
                Nav.NavigateTo(Routes.CounterLogin, replace: true);
                break;
        }
    }

    private void OnPaidOutDone(string message)
    {
        CloseModal();
        _flash = message;
    }

    private void OnCartChanged() => _ = InvokeAsync(StateHasChanged);

    protected override ValueTask DisposeCoreAsync()
    {
        Cart.Changed -= OnCartChanged;
        return ValueTask.CompletedTask;
    }
}
