using System.Globalization;
using Contracts.Common;
using Contracts.EServices;
using Microsoft.AspNetCore.Components;
using Pricing;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.EServices;

/// <summary>
/// Counter e-services: GCash cash in / cash out, prepaid load and bills payment. Record only: the cashier does the
/// transfer on the store phone or provider app, then records it here. Not part of the sales invoice; the drawer and
/// wallet balances move. Figures come from <see cref="EServiceMath"/>; the server recomputes and has the final say.
/// </summary>
public partial class EServicesPage
{
    private static readonly string[] Chords = ["Escape", "F12", "Alt+1", "Alt+2", "Alt+3", "Alt+4"];

    private static readonly EServiceType[] TabOrder = [EServiceType.CashIn, EServiceType.CashOut, EServiceType.Load, EServiceType.Bills];

    private static readonly MobileNetwork[] Networks = [MobileNetwork.GlobeTm, MobileNetwork.SmartTnt, MobileNetwork.Dito, MobileNetwork.Gomo];

    private static readonly decimal[] CashInChips = [100m, 200m, 500m, 1000m, 2000m, 3000m, 5000m, 10000m];

    private static readonly decimal[] CashOutChips = [500m, 1000m, 2000m, 3000m, 5000m, 10000m, 15000m, 20000m];

    private readonly Dictionary<EServiceType, Draft> _drafts = TabOrder.ToDictionary(t => t, _ => new Draft());
    private readonly Dictionary<string, string> _fieldErrors = new(StringComparer.OrdinalIgnoreCase);
    private EServiceType _tab = EServiceType.CashIn;
    private EServiceTodayDto? _today;
    private EServiceSettingsDto _settings = new();
    private IReadOnlyList<BillerDto> _billers = [];
    private IReadOnlyList<LoadPromoDto> _promos = [];
    private ApiStatus? _status;
    private ApiStatus? _billersStatus;
    private ApiStatus? _promosStatus;
    private bool _loading = true;
    private bool _denied;
    private bool _busy;
    private bool _showErrors;
    private string? _error;
    private string? _flash;
    private string? _billerCategory;
    private Guid _attemptId = Guid.NewGuid();

    [Inject] private IEServiceClient EServices { get; set; } = default!;

    [Inject] private ReceiptPrinting Printing { get; set; } = default!;

    protected override IReadOnlyCollection<string> HotkeyChords => Chords;

    /// <summary>One tab's form; each tab keeps its own until it is recorded.</summary>
    private sealed class Draft
    {
        public string AmountText { get; set; } = "";

        public string Number { get; set; } = "";

        public string Name { get; set; } = "";

        public string Reference { get; set; } = "";

        public CashOutFeeMode FeeMode { get; set; } = CashOutFeeMode.Deduct;

        public MobileNetwork? Network { get; set; }

        /// <summary>The cashier picked the network (ported number); stop following the prefix.</summary>
        public bool NetworkPicked { get; set; }

        public bool PromoMode { get; set; }

        public Guid? PromoId { get; set; }

        public Guid? BillerId { get; set; }

        public string AccountNo { get; set; } = "";

        public string AccountName { get; set; } = "";

        public DateOnly? DueDate { get; set; }
    }

    private sealed record Row(string Key, string Label, string Value, string Kind);

    private sealed record Alert(string Key, string Text, string Tone);

    private sealed record Chip(string Key, string Label, string? Sub, bool Pressed, Action Pick);

    private Draft D => _drafts[_tab];

    private bool IsWalletTab => _tab is EServiceType.CashIn or EServiceType.CashOut;

    private BillerDto? Biller => D.BillerId is { } id ? _billers.FirstOrDefault(b => b.Id == id) : null;

    private LoadPromoDto? Promo => D.PromoId is { } id ? _promos.FirstOrDefault(p => p.Id == id) : null;

    private IEnumerable<LoadPromoDto> VisiblePromos =>
        _promos.Where(p => p.IsActive && (p.Network is null || D.Network is null || p.Network == D.Network));

    private IReadOnlyList<string> BillerCategories => _billers.Where(b => b.IsActive).Select(b => b.Category).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private IEnumerable<BillerDto> VisibleBillers =>
        _billers.Where(b => b.IsActive && (_billerCategory is null || string.Equals(b.Category, _billerCategory, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The amount the form shows: a promo's price, or the typed / picked amount.</summary>
    private decimal Amount
    {
        get
        {
            if (_tab == EServiceType.Load && D.PromoMode)
            {
                return Promo?.Price ?? 0m;
            }

            return Fmt.ParseDecimal(D.AmountText) is { } v && v > 0 ? decimal.Round(v, 2) : 0m;
        }
    }

    private EServiceFigures Figures => EServiceMath.Calculate(
        _tab, Amount, _settings.CashInOutFeePer500, _settings.LoadMargin, D.FeeMode, Biller?.Fee ?? 0m);

    private WalletDto? WalletOf(WalletKind kind) => _today?.Wallets.FirstOrDefault(w => w.Kind == kind);

    private decimal WalletBalance(WalletKind kind) => WalletOf(kind)?.Balance ?? 0m;

    private decimal LowThreshold(WalletKind kind) => WalletOf(kind)?.LowThreshold ?? kind switch
    {
        WalletKind.StoreGCash => _settings.GCashLowThreshold,
        WalletKind.Load => _settings.LoadLowThreshold,
        _ => _settings.BillsLowThreshold,
    };

    private decimal DrawerCash => _today?.DrawerCash ?? 0m;

    private decimal WalletAfter => WalletBalance(Figures.Wallet) + Figures.WalletDelta;

    private decimal DrawerAfter => DrawerCash + Figures.DrawerDelta;

    /// <summary>The cash float the shift opened with: cash out warns before the drawer drops below it.</summary>
    private decimal Float => Counter.Shift?.OpeningFloat ?? 0m;

    /// <summary>Why confirm is disabled (wallet or drawer would go below zero, offline); null when it may be pressed.</summary>
    private string? BlockedLabel
    {
        get
        {
            if (!Connection.IsOnline)
            {
                return L["ES.BlockedOffline"];
            }

            if (Amount <= 0)
            {
                return null;
            }

            if (_tab == EServiceType.CashOut && DrawerAfter < 0)
            {
                return L["ES.BlockedDrawer"];
            }

            return WalletAfter < 0 ? L["ES.Blocked." + Figures.Wallet].Value : null;
        }
    }

    private string Title(EServiceType type) => L["ES.Tab." + type];

    private string TabSub(EServiceType type) => L["ES.TabSub." + type];

    private string StoreGCashLine => MaskNumber(_settings.StoreGCashNumber) is { } masked ? L["ES.StoreGCash", masked].Value : "";

    private string FeeHint => L["ES.FeeHint", PesoWhole(_settings.CashInOutFeePer500)];

    private string AmountLabel => _tab switch
    {
        EServiceType.CashIn => L["ES.AmountCashIn"],
        EServiceType.CashOut => L["ES.AmountCashOut"],
        EServiceType.Load => D.PromoMode ? L["ES.AmountPromo"] : L["ES.AmountLoad"],
        _ => L["ES.AmountBills"],
    };

    private string AmountHint => _tab switch
    {
        EServiceType.Load => D.Network is { } n ? Printing.NetworkName(n) : L["ES.NetworkUnknown"],
        EServiceType.Bills => Biller is { } b ? L["ES.AmountHintBills", b.Name] : L["ES.AmountHintBillsNone"],
        _ => FeeHint,
    };

    private string NumberLabel => _tab == EServiceType.CashOut ? L["ES.SenderNumber"] : L["ES.CustomerNumber"];

    private string NameLabel => _tab == EServiceType.CashOut ? L["ES.SenderName"] : L["ES.NameShown"];

    private string RefLabel => _tab switch
    {
        EServiceType.CashIn => L["ES.RefCashIn"],
        EServiceType.CashOut => L["ES.RefCashOut"],
        EServiceType.Load => L["ES.RefLoad"],
        _ => L["ES.RefBills"],
    };

    private string ConfirmLabel => _busy ? L["ES.Recording"] : L["ES.Confirm." + _tab];

    private bool GivesCash => _tab == EServiceType.CashOut;

    private string BigLabel => GivesCash ? L["ES.GiveCustomer"] : L["ES.CollectFromCustomer"];

    private decimal BigValue => GivesCash ? Figures.Give : Figures.Collect;

    private IReadOnlyList<string> Steps => _tab == EServiceType.CashOut
        ? [L["ES.StepOut1"], L["ES.StepOut2"], L["ES.StepOut3"]]
        : [L["ES.StepIn1"], L["ES.StepIn2"], L["ES.StepIn3"]];

    private IEnumerable<Chip> Chips
    {
        get
        {
            switch (_tab)
            {
                case EServiceType.CashIn:
                    return MoneyChips(CashInChips);
                case EServiceType.CashOut:
                    return MoneyChips(CashOutChips);
                case EServiceType.Load when !D.PromoMode:
                    return MoneyChips(EServiceMath.RegularLoadAmounts);
                case EServiceType.Load:
                    return VisiblePromos.Select(p => new Chip(
                        p.Id.ToString(), p.Label,
                        string.IsNullOrWhiteSpace(p.Validity) ? PesoWhole(p.Price) : p.Validity + " · " + PesoWhole(p.Price),
                        D.PromoId == p.Id, () => PickPromo(p.Id)));
                default:
                    return [];
            }
        }
    }

    private IEnumerable<Chip> MoneyChips(IEnumerable<decimal> values) =>
        values.Select(v => new Chip("a" + v.ToString(CultureInfo.InvariantCulture), PesoWhole(v), null, Amount == v, () => PickAmount(v)));

    private IReadOnlyList<Row> Summary
    {
        get
        {
            var f = Figures;
            var amount = Amount;
            var rows = new List<Row>();
            switch (_tab)
            {
                case EServiceType.CashIn:
                    rows.Add(new Row("send", L["ES.SendToCustomer"], Fmt.Peso(amount), "big"));
                    rows.Add(new Row("fee", L["ES.CashInFee"], Fmt.Peso(f.Fee), "good"));
                    rows.Add(new Row("drawer", L["ES.DrawerAfter"], Fmt.Peso(DrawerAfter), "muted"));
                    rows.Add(new Row("wallet", L["ES.GCashAfter"], Fmt.Peso(WalletAfter), WalletAfter < LowThreshold(f.Wallet) ? "bad" : "muted"));
                    break;
                case EServiceType.CashOut:
                    rows.Add(new Row("received", L["ES.ReceivedInGCash"], Fmt.Peso(amount), "big"));
                    rows.Add(new Row("fee", L["ES.CashOutFee"], Fmt.Peso(f.Fee), "good"));
                    if (D.FeeMode == CashOutFeeMode.OnTop)
                    {
                        rows.Add(new Row("feecash", L["ES.FeeInCash"], Fmt.Peso(f.Collect), "muted"));
                    }

                    rows.Add(new Row("drawer", L["ES.DrawerAfter"], Fmt.Peso(DrawerAfter), DrawerAfter < Float ? "bad" : "muted"));
                    rows.Add(new Row("wallet", L["ES.GCashAfter"], Fmt.Peso(WalletAfter), "muted"));
                    break;
                case EServiceType.Load:
                    rows.Add(new Row("load", L["ES.LoadAmount"], Fmt.Peso(amount), "big"));
                    rows.Add(new Row("cost", L["ES.LoadDeducted"], Fmt.Peso(-f.WalletDelta), "muted"));
                    rows.Add(new Row("margin", L["ES.LoadMargin", Fmt.Rate(_settings.LoadMargin)], Fmt.Peso(f.Margin), "good"));
                    rows.Add(new Row("wallet", L["ES.LoadAfter"], Fmt.Peso(WalletAfter), WalletAfter < LowThreshold(f.Wallet) ? "bad" : "muted"));
                    break;
                default:
                    rows.Add(new Row("bill", L["ES.BillAmount"], Fmt.Peso(amount), "big"));
                    rows.Add(new Row("fee", L["ES.ConvenienceFee"], Fmt.Peso(f.Fee), "good"));
                    rows.Add(new Row("wallet", L["ES.BillsAfter"], Fmt.Peso(WalletAfter), WalletAfter < LowThreshold(f.Wallet) ? "bad" : "muted"));
                    rows.Add(new Row("posting", L["ES.Posting"], L["ES.PostingValue"], "muted"));
                    break;
            }

            return rows;
        }
    }

    private IReadOnlyList<Alert> Alerts
    {
        get
        {
            var alerts = new List<Alert>();
            if (_error is not null)
            {
                alerts.Add(new Alert("error", _error, "bad"));
            }

            var amount = Amount;
            var wallet = Figures.Wallet;
            switch (_tab)
            {
                case EServiceType.CashOut:
                    if (amount > 0 && DrawerAfter < 0)
                    {
                        alerts.Add(new Alert("d", L["ES.DrawerShort", Fmt.Peso(DrawerCash)], "bad"));
                    }
                    else if (amount > 0 && DrawerAfter < Float)
                    {
                        alerts.Add(new Alert("d", L["ES.DrawerLow", PesoWhole(Float)], "warn"));
                    }

                    alerts.Add(new Alert("r", L["ES.RefOnce"], "info"));
                    return alerts;
                case EServiceType.Load:
                    AddWalletAlert(alerts, amount, wallet);
                    alerts.Add(new Alert("l", L["ES.LoadInfo"], "info"));
                    return alerts;
                case EServiceType.Bills:
                    AddWalletAlert(alerts, amount, wallet);
                    alerts.Add(new Alert("b", L["ES.BillsWarn"], "warn"));
                    return alerts;
                default:
                    AddWalletAlert(alerts, amount, wallet);
                    return alerts;
            }
        }
    }

    private void AddWalletAlert(List<Alert> alerts, decimal amount, WalletKind wallet)
    {
        if (amount <= 0)
        {
            return;
        }

        if (WalletAfter < 0)
        {
            alerts.Add(new Alert("w", L["ES.WalletShort." + wallet, Fmt.Peso(WalletBalance(wallet))], "bad"));
        }
        else if (WalletAfter < LowThreshold(wallet))
        {
            alerts.Add(new Alert("w", L["ES.WalletLow." + wallet, PesoWhole(LowThreshold(wallet))], "warn"));
        }
    }

    protected override async Task<bool> OnCounterReadyAsync()
    {
        if (Counter.ModeFor(PermissionKey.EServices) == PermissionMode.Denied)
        {
            _denied = true;
            return true;
        }

        await LoadAsync();
        return true;
    }

    private async Task LoadAsync()
    {
        _loading = true;
        _status = null;
        var todayTask = EServices.GetTodayAsync(Ct);
        var settingsTask = EServices.GetSettingsAsync(Ct);
        var billersTask = EServices.GetBillersAsync(false, Ct);
        var promosTask = EServices.GetLoadPromosAsync(false, Ct);
        await Task.WhenAll(todayTask, settingsTask, billersTask, promosTask);
        var today = todayTask.Result;
        var settings = settingsTask.Result;
        if (today.Status == ApiStatus.Cancelled || settings.Status == ApiStatus.Cancelled)
        {
            return;
        }

        _loading = false;
        if (!today.IsOk || !settings.IsOk)
        {
            var failed = today.IsOk ? settings.Status : today.Status;
            _status = failed == ApiStatus.Offline ? ApiStatus.Offline : ApiStatus.Error;
            return;
        }

        _today = today.Value!;
        _settings = settings.Value!;

        var billers = billersTask.Result;
        _billers = billers.IsOk ? billers.Value!.Where(b => b.IsActive).ToList() : [];
        _billersStatus = billers.IsOk ? null : billers.Status;

        var promos = promosTask.Result;
        _promos = promos.IsOk ? promos.Value!.Where(p => p.IsActive).ToList() : [];
        _promosStatus = promos.IsOk ? null : promos.Status;
    }

    private async Task RefreshTodayAsync()
    {
        var today = await EServices.GetTodayAsync(Ct);
        if (today.IsOk)
        {
            _today = today.Value!;
        }
    }

    private async Task ReloadBillersAsync()
    {
        var billers = await EServices.GetBillersAsync(false, Ct);
        _billers = billers.IsOk ? billers.Value!.Where(b => b.IsActive).ToList() : _billers;
        _billersStatus = billers.IsOk ? null : billers.Status;
    }

    private async Task ReloadPromosAsync()
    {
        var promos = await EServices.GetLoadPromosAsync(false, Ct);
        _promos = promos.IsOk ? promos.Value!.Where(p => p.IsActive).ToList() : _promos;
        _promosStatus = promos.IsOk ? null : promos.Status;
    }

    protected override async Task OnHotkeyAsync(string chord)
    {
        switch (chord)
        {
            case "Escape":
                Back();
                break;
            case "F12":
                await ConfirmAsync();
                break;
            case "Alt+1":
            case "Alt+2":
            case "Alt+3":
            case "Alt+4":
                if (!_busy && !_denied)
                {
                    SelectTab(TabOrder[chord[^1] - '1']);
                }

                break;
        }
    }

    private void Back() => Nav.NavigateTo(Routes.Checkout);

    private void SelectTab(EServiceType type)
    {
        if (_tab == type)
        {
            return;
        }

        _tab = type;
        _showErrors = false;
        _error = null;
        _fieldErrors.Clear();
    }

    private void PickAmount(decimal value)
    {
        D.AmountText = value.ToString("0.##", CultureInfo.InvariantCulture);
        ClearError("amount");
    }

    private void OnAmountInput(ChangeEventArgs e)
    {
        D.AmountText = e.Value?.ToString() ?? "";
        ClearError("amount");
    }

    private void OnNumberInput(ChangeEventArgs e)
    {
        D.Number = e.Value?.ToString() ?? "";
        ClearError("customerNumber");
        if (_tab == EServiceType.Load && !D.NetworkPicked)
        {
            SetNetwork(EServiceMath.NetworkFromNumber(D.Number));
        }
    }

    private void PickNetwork(MobileNetwork network)
    {
        D.NetworkPicked = true;
        SetNetwork(network);
    }

    private void SetNetwork(MobileNetwork? network)
    {
        D.Network = network;
        ClearError("network");
        if (Promo is { Network: { } promoNetwork } && network is not null && promoNetwork != network)
        {
            D.PromoId = null;
        }
    }

    private void SetLoadKind(bool promo)
    {
        D.PromoMode = promo;
        ClearError("amount");
        ClearError("loadPromoId");
    }

    private void PickPromo(Guid id)
    {
        D.PromoId = id;
        ClearError("amount");
        ClearError("loadPromoId");
    }

    private void PickBiller(Guid id)
    {
        D.BillerId = id;
        ClearError("billerId");
    }

    private void PickCategory(string? category) => _billerCategory = category;

    private void OnDueDateChanged(ChangeEventArgs e) =>
        D.DueDate = DateOnly.TryParse(e.Value?.ToString(), CultureInfo.InvariantCulture, out var date) ? date : null;

    private void ClearError(string key)
    {
        _fieldErrors.Remove(key);
        _error = null;
    }

    private void ClearAccountNo() => ClearError("accountNo");

    private void ClearAccountName() => ClearError("accountName");

    private void ClearReference() => ClearError("referenceNo");

    private string? ErrorFor(string key)
    {
        if (_fieldErrors.TryGetValue(key, out var server))
        {
            return server;
        }

        return _showErrors ? ClientError(key) : null;
    }

    /// <summary>"0917 123 4567" → "09171234567"; "+63 917…" → "0917…".</summary>
    public static string Digits(string? number)
    {
        var digits = new string((number ?? "").Where(char.IsAsciiDigit).ToArray());
        return digits.StartsWith("63", StringComparison.Ordinal) && digits.Length == 12 ? "0" + digits[2..] : digits;
    }

    private static bool IsMobile(string? number)
    {
        var digits = Digits(number);
        return digits.Length == 11 && digits.StartsWith("09", StringComparison.Ordinal);
    }

    private string? ClientError(string key)
    {
        switch (key)
        {
            case "amount":
                if (_tab == EServiceType.Load)
                {
                    if (D.PromoMode)
                    {
                        return Promo is null ? L["ES.ErrPromo"].Value : null;
                    }

                    return EServiceMath.RegularLoadAmounts.Contains(Amount) ? null : L["ES.ErrLoadAmount"].Value;
                }

                return Amount < 1 ? L["ES.ErrAmount"].Value : null;
            case "customerNumber":
                return _tab != EServiceType.Bills && !IsMobile(D.Number) ? L["ES.ErrNumber"].Value : null;
            case "referenceNo":
                return _tab != EServiceType.Load && string.IsNullOrWhiteSpace(D.Reference) ? L["ES.ErrReference"].Value : null;
            case "network":
                return _tab == EServiceType.Load && D.Network is null ? L["ES.ErrNetwork"].Value : null;
            case "billerId":
                return _tab == EServiceType.Bills && Biller is null ? L["ES.ErrBiller"].Value : null;
            case "accountNo":
                return _tab == EServiceType.Bills && string.IsNullOrWhiteSpace(D.AccountNo) ? L["ES.ErrAccountNo", Biller?.AccountLabel ?? L["ES.AccountNoDefault"].Value].Value : null;
            case "accountName":
                return _tab == EServiceType.Bills && string.IsNullOrWhiteSpace(D.AccountName) ? L["ES.ErrAccountName"].Value : null;
            default:
                return null;
        }
    }

    private static readonly string[] FieldKeys = ["amount", "customerNumber", "referenceNo", "network", "billerId", "accountNo", "accountName"];

    private async Task ConfirmAsync()
    {
        if (_busy || _denied || _today is null || BlockedLabel is not null)
        {
            return;
        }

        _showErrors = true;
        _fieldErrors.Clear();
        _error = null;
        if (FieldKeys.Any(k => ClientError(k) is not null))
        {
            return;
        }

        var type = _tab;
        var draft = D;
        var figures = Figures;
        var request = BuildRequest(type, draft, figures);

        _busy = true;
        StateHasChanged();
        var result = await EServices.CreateAsync(request, Ct);
        _busy = false;
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (!result.IsOk)
        {
            ShowFailure(result);
            return;
        }

        var recorded = result.Value!;
        var done = L["ES.Done", Printing.EServiceName(recorded.Type), Fmt.Peso(recorded.Amount)].Value;
        if (!string.IsNullOrWhiteSpace(recorded.ReferenceNo))
        {
            done += " · " + L["ES.DoneRef", recorded.ReferenceNo].Value;
        }

        if ((recorded.Collect != 0 || recorded.Give != 0) && Printing.Capabilities.SupportsDrawer)
        {
            var kicked = await Printing.KickDrawerAsync(CancellationToken.None);
            if (!kicked.Succeeded)
            {
                done += " " + L["Drawer.Failed"].Value;
            }
        }

        var printed = await Printing.PrintEServiceSlipAsync(recorded, ct: CancellationToken.None);
        if (!printed.Succeeded && printed.Status != PrinterStatus.Unsupported)
        {
            done += " " + L["ES.PrintFailed"].Value;
        }

        _flash = done;
        _drafts[type] = new Draft { FeeMode = draft.FeeMode };
        _attemptId = Guid.NewGuid();
        _showErrors = false;
        await RefreshTodayAsync();
    }

    private CreateEServiceRequest BuildRequest(EServiceType type, Draft d, EServiceFigures f)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return new CreateEServiceRequest
        {
            Id = _attemptId,
            Type = type,
            Amount = Amount,
            CustomerNumber = type == EServiceType.Bills ? null : Digits(d.Number),
            CustomerName = type is EServiceType.CashIn or EServiceType.CashOut ? Clean(d.Name) : null,
            FeeMode = type == EServiceType.CashOut ? d.FeeMode : CashOutFeeMode.Deduct,
            Network = type == EServiceType.Load ? d.Network : null,
            LoadPromoId = type == EServiceType.Load && d.PromoMode ? d.PromoId : null,
            BillerId = type == EServiceType.Bills ? d.BillerId : null,
            AccountNo = type == EServiceType.Bills ? Clean(d.AccountNo) : null,
            AccountName = type == EServiceType.Bills ? Clean(d.AccountName) : null,
            DueDate = type == EServiceType.Bills ? d.DueDate : null,
            ReferenceNo = Clean(d.Reference),
            ExpectedCollect = f.Collect,
            ExpectedGive = f.Give,
        };
    }

    private void ShowFailure(ApiResult<EServiceDto> result)
    {
        switch (result.Status)
        {
            case ApiStatus.Offline:
                // Same request id on retry, so the e-service is never recorded twice.
                _error = L["ES.Offline"];
                break;
            case ApiStatus.Invalid:
                foreach (var key in FieldKeys.Append("loadPromoId"))
                {
                    if (result.Problem.For(key).FirstOrDefault() is { } message)
                    {
                        _fieldErrors[key == "loadPromoId" ? "amount" : key] = message;
                    }
                }

                _error = _fieldErrors.Count == 0 ? result.Problem.Message ?? L["State.ErrorBody"] : null;
                _attemptId = Guid.NewGuid();
                break;
            case ApiStatus.Conflict:
                // Duplicate reference, a balance or drawer block, or the server's figures differ: show its reason.
                _error = result.Problem.Message ?? L["ES.Conflict"];
                _attemptId = Guid.NewGuid();
                _ = RefreshAfterConflictAsync();
                break;
            case ApiStatus.Forbidden:
                _error = result.Problem.Message ?? L["ES.Forbidden"];
                _attemptId = Guid.NewGuid();
                break;
            default:
                _error = result.Problem.Message ?? L["State.ErrorBody"];
                break;
        }
    }

    private async Task RefreshAfterConflictAsync()
    {
        await RefreshTodayAsync();
        await InvokeAsync(StateHasChanged);
    }

    /// <summary>"09170004821" → "0917 *** 4821".</summary>
    public static string? MaskNumber(string? number)
    {
        var digits = Digits(number);
        return digits.Length < 8 ? null : digits[..4] + " *** " + digits[^4..];
    }

    /// <summary>"₱1,000" for chips and hints; keeps cents when there are any.</summary>
    public static string PesoWhole(decimal value) => "₱" + value.ToString("#,##0.##", CultureInfo.InvariantCulture);

    private string WalletName(WalletKind kind) => L["EService.Wallet." + kind];

    private static string ToneClass(string kind) => kind switch
    {
        "big" => "big",
        "good" => "good",
        "bad" => "bad",
        "muted" => "muted",
        _ => "",
    };
}
