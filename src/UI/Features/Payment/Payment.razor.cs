using Contracts.Common;
using Contracts.Sales;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using UI.Platform;
using UI.Printing;
using UI.Services;
using UI.Services.Api;
using UI.Services.Counter;

namespace UI.Features.Payment;

public enum PayMethod
{
    Cash,
    GCash,
    Maya,
    Card,
    Split,
}

/// <summary>Take payment and complete the sale (POST /api/sales, retry-safe on the cart's attempt id).</summary>
public partial class Payment
{
    private static readonly PayMethod[] Methods = [PayMethod.Cash, PayMethod.GCash, PayMethod.Maya, PayMethod.Card, PayMethod.Split];
    private static readonly decimal[] QuickBills = [20m, 50m, 100m, 500m, 1000m];
    private static readonly string[] CashKeys = ["7", "8", "9", "4", "5", "6", "1", "2", "3", "C", "0", "00"];
    private static readonly string[] Chords =
        ["Escape", "F12", "Alt+1", "Alt+2", "Alt+3", "Alt+4", "Alt+5", "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "Backspace"];

    private readonly List<SplitRow> _splits = [];
    private PayMethod _method = PayMethod.Cash;
    private string _tenderText = "0";
    private string? _reference;
    private string? _approval;
    private string? _last4;
    private string? _error;
    private bool _showErrors;
    private bool _busy;

    [Inject] private ISalesClient Sales { get; set; } = default!;

    [Inject] private ReceiptPrinting Printing { get; set; } = default!;

    [Inject] private IOfflineCapability OfflineCapability { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private bool OfflineCapable => OfflineCapability.IsOfflineCapable;

    private IOfflineSales? OfflineSales => OfflineCapable ? Services.GetService<IOfflineSales>() : null;

    protected override IReadOnlyCollection<string> HotkeyChords => Chords;

    private CartTotalsDto Totals => Cart.Totals;

    private decimal Due => Totals.Total;

    public decimal Tendered => Fmt.ParseDecimal(_tenderText) ?? 0m;

    private bool CashShort => Tendered < Due;

    private decimal SplitRemaining => Due - _splits.Sum(s => s.Amount);

    private string HeaderSub => Cart.Customer?.Name ?? L["Customer.WalkIn"];

    private string FootNote => _method switch
    {
        PayMethod.Cash => L["Pay.NoteCash"],
        PayMethod.GCash or PayMethod.Maya => L["Pay.NoteWallet"],
        PayMethod.Card => L["Pay.NoteCard"],
        _ => _splits.Any(s => s.Method == PaymentMethod.Cash) ? L["Pay.NoteSplitCash"] : L["Pay.NoteSplit"],
    };

    /// <summary>Why the sale cannot be completed yet; null when it can.</summary>
    private string? BlockReason
    {
        get
        {
            if (!Connection.IsOnline && !OfflineCapable)
            {
                return L["Checkout.Reconnect"];
            }

            return _method switch
            {
                PayMethod.Cash when CashShort => L["Pay.NotEnoughCash"].Value,
                PayMethod.Split when _splits.Count == 0 || SplitRemaining > 0 => L["Pay.NotCovered"].Value,
                PayMethod.Split when _splits.Any(s => s.Method != PaymentMethod.Cash && s.Amount > 0) && SplitRemaining < 0
                    && _splits.Where(s => s.Method == PaymentMethod.Cash).Sum(s => s.Amount) < -SplitRemaining => L["Pay.OnlyCashOver"].Value,
                _ => null,
            };
        }
    }

    protected override Task<bool> OnCounterReadyAsync()
    {
        if (Cart.IsEmpty)
        {
            Nav.NavigateTo(Routes.Checkout, replace: true);
            return Task.FromResult(false);
        }

        return Task.FromResult(true);
    }

    protected override async Task OnHotkeyAsync(string chord)
    {
        switch (chord)
        {
            case "Escape":
                Back();
                return;
            case "F12":
                await CompleteAsync();
                return;
            case "Backspace":
                if (_method == PayMethod.Cash)
                {
                    _tenderText = _tenderText.Length > 1 ? _tenderText[..^1] : "0";
                }

                return;
        }

        if (chord.StartsWith("Alt+", StringComparison.Ordinal) && int.TryParse(chord[4..], out var n) && n is >= 1 and <= 5)
        {
            SelectMethod(Methods[n - 1]);
        }
        else if (chord.Length == 1 && _method == PayMethod.Cash)
        {
            PressCash(chord);
        }
    }

    public void SelectMethod(PayMethod method)
    {
        _method = method;
        _showErrors = false;
        _error = null;
        if (method == PayMethod.Split && _splits.Count == 0)
        {
            AddSplit(PaymentMethod.Cash);
        }
    }

    private string MethodLabel(PayMethod method) => method switch
    {
        PayMethod.Cash => L["Pay.Cash"],
        PayMethod.GCash => L["Pay.GCash"],
        PayMethod.Maya => L["Pay.Maya"],
        PayMethod.Card => L["Pay.Card"],
        _ => L["Pay.Split"],
    };

    private string MethodLabel(PaymentMethod method) => method switch
    {
        PaymentMethod.Cash => L["Pay.Cash"],
        PaymentMethod.GCash => L["Pay.GCash"],
        PaymentMethod.Maya => L["Pay.Maya"],
        _ => L["Pay.Card"],
    };

    private string ItemQty(CartLine line) => line.IsWeighed ? Fmt.Qty(line.Qty) + " " + line.Product.BaseUnit : Fmt.Qty(line.Qty);

    private string CashKeyLabel(string key) => key switch
    {
        "C" => L["Pay.ClearAmount"],
        "00" => L["Pay.DoubleZero"],
        _ => key,
    };

    public void PressCash(string key)
    {
        _error = null;
        if (key == "C")
        {
            _tenderText = "0";
            return;
        }

        var next = (_tenderText == "0" ? "" : _tenderText) + key;
        if (next.Length <= 7)
        {
            _tenderText = next.TrimStart('0').Length == 0 ? "0" : next.TrimStart('0');
        }
    }

    public void AddBill(decimal bill) => _tenderText = (Tendered + bill).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public void Exact() => _tenderText = Due.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private void AddSplit(PaymentMethod method)
    {
        var remaining = Math.Max(0, SplitRemaining);
        _splits.Add(new SplitRow { Method = method, AmountText = remaining.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) });
    }

    /// <summary>A 13-digit GCash/Maya reference (spaces ignored).</summary>
    public static bool RefValid(string? reference)
    {
        var digits = Clean(reference);
        return digits.Length == 13 && digits.All(char.IsAsciiDigit);
    }

    public static bool ApprovalValid(string? code) => !string.IsNullOrWhiteSpace(code) && code.Trim().Length <= 20;

    public static bool Last4Valid(string? last4) => last4 is { Length: 4 } && last4.All(char.IsAsciiDigit);

    private static string Clean(string? value) => (value ?? "").Replace(" ", "", StringComparison.Ordinal).Trim();

    /// <summary>The payment lines for the request, or null when a field is missing.</summary>
    private List<PaymentRequest>? BuildPayments()
    {
        switch (_method)
        {
            case PayMethod.Cash:
                return CashShort ? null : [new PaymentRequest(PaymentMethod.Cash, Tendered, Tendered, null, null, null)];
            case PayMethod.GCash:
            case PayMethod.Maya:
                return RefValid(_reference)
                    ? [new PaymentRequest(_method == PayMethod.GCash ? PaymentMethod.GCash : PaymentMethod.Maya, Due, null, Clean(_reference), null, null)]
                    : null;
            case PayMethod.Card:
                return ApprovalValid(_approval) && Last4Valid(_last4)
                    ? [new PaymentRequest(PaymentMethod.Card, Due, null, null, _approval!.Trim(), _last4)]
                    : null;
            default:
                var rows = _splits.Where(s => s.Amount > 0).ToList();
                if (rows.Count == 0 || rows.Any(r => !r.IsValid))
                {
                    return null;
                }

                return rows.Select(r => r.Method switch
                {
                    PaymentMethod.Cash => new PaymentRequest(PaymentMethod.Cash, r.Amount, r.Amount, null, null, null),
                    PaymentMethod.Card => new PaymentRequest(PaymentMethod.Card, r.Amount, null, null, r.Approval!.Trim(), r.Last4),
                    _ => new PaymentRequest(r.Method, r.Amount, null, Clean(r.Reference), null, null),
                }).ToList();
        }
    }

    public async Task CompleteAsync()
    {
        if (_busy || BlockReason is not null)
        {
            return;
        }

        _showErrors = true;
        var payments = BuildPayments();
        if (payments is null)
        {
            return;
        }

        _busy = true;
        _error = null;
        StateHasChanged();
        var request = Cart.BuildSale(payments);

        // Local-first: the desktop records the sale in its own store, numbers it and returns the receipt at once,
        // online or not; the background engine drains it to the server later. The web host keeps the online path.
        if (OfflineSales is { } offline)
        {
            try
            {
                var localReceipt = await offline.RecordSaleAsync(request, Ct);
                _busy = false;
                await CompleteWithReceiptAsync(localReceipt, payments);
            }
            catch (OperationCanceledException)
            {
                // page closed
            }
            catch (Exception)
            {
                _busy = false;
                _error = L["State.ErrorBody"];
            }

            return;
        }

        var result = await Sales.CreateAsync(request, Ct);
        _busy = false;

        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (!result.IsOk)
        {
            _error = result.Status switch
            {
                ApiStatus.Offline => L["Pay.Offline"],
                ApiStatus.Conflict => result.Problem.Message ?? L["Pay.Conflict"],
                ApiStatus.Forbidden => result.Problem.Message ?? L["Pay.Forbidden"],
                _ => result.Problem.Message ?? L["State.ErrorBody"],
            };
            return;
        }

        await CompleteWithReceiptAsync(result.Value!, payments);
    }

    private async Task CompleteWithReceiptAsync(ReceiptDto receipt, IReadOnlyList<PaymentRequest> payments)
    {
        Counter.SetLastReceipt(receipt);
        var hasCash = payments.Any(p => p.Method == PaymentMethod.Cash);
        Cart.Clear();
        Nav.NavigateTo(Routes.Receipt(receipt.Id));
        await Printing.PrintReceiptAsync(receipt, openDrawer: hasCash, CancellationToken.None);
    }

    private void Back() => Nav.NavigateTo(Routes.Checkout);

    private sealed class SplitRow
    {
        public Guid Id { get; } = Guid.NewGuid();

        public PaymentMethod Method { get; set; }

        public string AmountText { get; set; } = "";

        public string? Reference { get; set; }

        public string? Approval { get; set; }

        public string? Last4 { get; set; }

        public decimal Amount => Fmt.ParseDecimal(AmountText) is { } v && v > 0 ? Math.Round(v, 2) : 0m;

        public bool IsValid => Method switch
        {
            PaymentMethod.Cash => true,
            PaymentMethod.Card => ApprovalValid(Approval) && Last4Valid(Last4),
            _ => RefValid(Reference),
        };
    }
}
