using System.Text.RegularExpressions;
using Contracts.Common;
using Contracts.Sales;
using Microsoft.AspNetCore.Components;
using Pricing;
using UI.Components;
using UI.Printing;
using UI.Services;
using UI.Services.Api;

namespace UI.Features.Sales;

/// <summary>
/// Refund at the counter: pick lines and quantities (priced at what the customer paid), a reason, whether the items go
/// back on the shelf and how the money goes back. The amount comes from <see cref="RefundCalculator"/>, exactly as the
/// server computes it; it is sent as ExpectedTotal and bound into the manager's approval (Amount, Context = sale id).
/// </summary>
public partial class RefundDialog
{
    private static readonly RefundReason[] Reasons = [RefundReason.DamagedSpoiled, RefundReason.WrongItem, RefundReason.ChangedMind];
    private static readonly PaymentMethod[] Methods = [PaymentMethod.Cash, PaymentMethod.GCash, PaymentMethod.Maya, PaymentMethod.Card];
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<Guid, decimal> _qty = [];
    private Guid _attemptId = Guid.NewGuid();
    private RefundReason _reason = RefundReason.DamagedSpoiled;
    private bool _returnToStock;
    private PaymentMethod _method = PaymentMethod.Cash;
    private string? _reference;
    private bool _showErrors;
    private bool _asking;
    private bool _busy;
    private string? _error;
    private string? _serverReferenceError;

    [Inject] private ISalesClient Sales { get; set; } = default!;

    [Inject] private ReceiptLayout Printing { get; set; } = default!;

    [Parameter, EditorRequired] public SaleDetailDto Detail { get; set; } = default!;

    /// <summary>The role's Refund permission: Allowed refunds directly, Pin asks a manager first.</summary>
    [Parameter] public PermissionMode Mode { get; set; } = PermissionMode.Pin;

    [Parameter] public EventCallback<RefundDto> OnRefunded { get; set; }

    [Parameter] public EventCallback OnClose { get; set; }

    private string Title => L["Refund.Title", Detail.Receipt.SiNo];

    private string SoldLine
    {
        get
        {
            var sold = Fmt.ToLocal(Detail.Receipt.CreatedAt);
            var day = sold.Date == DateTime.Today ? L["Refund.Today"].Value : Fmt.DateShort(sold);
            var methods = string.Join(" + ", Detail.Receipt.Payments.Select(p => p.Method).Distinct().Select(m => Printing.MethodName(m).ToLowerInvariant()));
            return L["Refund.SoldLine", day, Fmt.Time(Detail.Receipt.CreatedAt), Detail.Receipt.CashierName, methods];
        }
    }

    /// <summary>What this refund gives back, priced like the server does.</summary>
    internal RefundTotalsDto Totals
    {
        get
        {
            if (!_qty.Values.Any(q => q > 0))
            {
                return RefundTotalsDto.Zero;
            }

            var lines = Detail.Lines.Select(l => new RefundLineInput(
                l.QtySold, l.QtyRefunded, QtyOf(l), l.RetailPrice, l.UnitPrice, l.ScPwdEligible, l.BasicNecessity, l.VatExempt)).ToList();
            return RefundCalculator.Calculate(lines, Detail.DiscountKind, Detail.DiscountRate, Detail.VatRate, Detail.SaleTotals, Detail.RefundedSoFar);
        }
    }

    private string PriceNote
    {
        get
        {
            var picked = Detail.Lines.Where(l => QtyOf(l) > 0).ToList();
            if (picked.Count == 0)
            {
                return L["Refund.PriceNoteNone"];
            }

            // Only lines sold at a tier name one; retail-priced lines need no explanation.
            var tiers = picked.Where(l => l.TierName is not null).Select(l => l.TierName!).Distinct().ToList();
            return tiers.Count == 0 ? L["Refund.PriceNoteRetail"] : L["Refund.PriceNote", string.Join(", ", tiers)];
        }
    }

    private string DrawerNote => L["Refund.DrawerNote"];

    private string PinDetail => string.Join(", ", Detail.Lines.Where(l => QtyOf(l) > 0).Select(l => Fmt.Qty(QtyOf(l)) + " × " + l.Name));

    private bool ReferenceValid => _method switch
    {
        PaymentMethod.Cash => true,
        PaymentMethod.Card => (_reference?.Trim().Length ?? 0) is >= 4 and <= 40,
        _ => _reference is not null && WalletRef().IsMatch(_reference.Trim()),
    };

    private string? ReferenceError => _serverReferenceError
        ?? (_showErrors && !ReferenceValid ? (_method == PaymentMethod.Card ? L["Refund.CardRefInvalid"].Value : L["Refund.WalletRefInvalid"].Value) : null);

    private bool CanSubmit => !_busy && Totals.Total > 0 && MethodAllowed(_method);

    private decimal QtyOf(RefundableLineDto line) => _qty.TryGetValue(line.SaleLineId, out var q) ? q : 0m;

    private static decimal Remaining(RefundableLineDto line) => Math.Max(0, line.QtySold - line.QtyRefunded);

    private string LineMeta(RefundableLineDto line)
    {
        var unit = Units.Plural(line.Unit, line.QtySold);
        var price = line.TierName is null
            ? L["Refund.Each", Fmt.Peso(line.UnitPrice)].Value
            : L["Refund.EachTier", Fmt.Peso(line.UnitPrice), line.TierName].Value;
        var of = L["Refund.QtyOfSold", Fmt.Qty(QtyOf(line)), Fmt.Qty(line.QtySold), unit].Value;
        return line.QtyRefunded > 0
            ? of + " · " + price + " · " + L["Refund.AlreadyRefunded", Fmt.Qty(line.QtyRefunded)].Value
            : of + " · " + price;
    }

    /// <summary>Cash always works. GCash, Maya and card only up to what that method paid and hasn't refunded yet.</summary>
    internal bool MethodAllowed(PaymentMethod method)
    {
        if (method == PaymentMethod.Cash)
        {
            return true;
        }

        var balance = Detail.Methods.FirstOrDefault(m => m.Method == method);
        if (balance is null)
        {
            return false;
        }

        var left = balance.Paid - balance.Refunded;
        var total = Totals.Total;
        return total > 0 ? left >= total : left > 0;
    }

    private void SetQty(RefundableLineDto line, decimal qty)
    {
        var clamped = Math.Clamp(qty, 0, Remaining(line));
        if (clamped == 0)
        {
            _qty.Remove(line.SaleLineId);
        }
        else
        {
            _qty[line.SaleLineId] = clamped;
        }

        Changed();
        if (!MethodAllowed(_method))
        {
            _method = PaymentMethod.Cash;
        }
    }

    private void SetQty(RefundableLineDto line, object? value) =>
        SetQty(line, Fmt.ParseDecimal(value?.ToString()) ?? 0m);

    private void Step(RefundableLineDto line, int delta) => SetQty(line, Math.Floor(QtyOf(line)) + delta);

    /// <summary>Ticking a line refunds all of what is left of it; unticking clears it.</summary>
    private void Toggle(RefundableLineDto line) => SetQty(line, QtyOf(line) > 0 ? 0 : Remaining(line));

    private void PickReason(RefundReason reason)
    {
        _reason = reason;

        // Damaged or spoiled goods are thrown away; other returns go back on the shelf.
        _returnToStock = reason != RefundReason.DamagedSpoiled;
        Changed();
    }

    private void ToggleRestock()
    {
        _returnToStock = !_returnToStock;
        Changed();
    }

    private void PickMethod(PaymentMethod method)
    {
        if (!MethodAllowed(method))
        {
            return;
        }

        _method = method;
        _serverReferenceError = null;
        Changed();
    }

    /// <summary>Any change makes it a different refund, so it gets a new idempotency id.</summary>
    private void Changed()
    {
        _attemptId = Guid.NewGuid();
        _error = null;
    }

    private async Task SubmitAsync()
    {
        _showErrors = true;
        _serverReferenceError = null;
        _error = null;
        if (!CanSubmit || !ReferenceValid)
        {
            return;
        }

        switch (Mode)
        {
            case PermissionMode.Denied:
                _error = L["Refund.Denied"];
                return;
            case PermissionMode.Pin:
                _asking = true;
                return;
            default:
                await PostAsync(null);
                return;
        }
    }

    private async Task OnApprovedAsync(ApprovalOutcome outcome)
    {
        _asking = false;
        await PostAsync(outcome.Token);
    }

    private async Task PostAsync(string? approvalToken)
    {
        var totals = Totals;
        var request = new CreateRefundRequest
        {
            Id = _attemptId,
            SaleId = Detail.Receipt.Id,
            Lines = Detail.Lines.Where(l => QtyOf(l) > 0).Select(l => new RefundLineRequest(l.SaleLineId, QtyOf(l))).ToList(),
            Reason = _reason,
            ReturnToStock = _returnToStock,
            Method = _method,
            ReferenceNo = _method == PaymentMethod.Cash ? null : _reference?.Trim(),
            ExpectedTotal = totals.Total,
            ApprovalToken = approvalToken,
        };

        _busy = true;
        var result = await Sales.CreateRefundAsync(request, _cts.Token);
        _busy = false;
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            await OnRefunded.InvokeAsync(result.Value!);
            return;
        }

        switch (result.Status)
        {
            case ApiStatus.Offline:
                // Same id on retry: the server returns the refund if the first try went through.
                _error = L["State.OfflineBody"];
                return;
            case ApiStatus.Invalid:
                _serverReferenceError = result.Problem.For("referenceNo").FirstOrDefault();
                _error = ProblemText.Banner(result.Problem, [], "^referenceNo$") ?? (_serverReferenceError is null ? L["State.ErrorBody"].Value : null);
                break;
            case ApiStatus.Forbidden:
                _error = result.Problem.Message ?? L["Refund.Forbidden"];
                break;
            case ApiStatus.Conflict:
                _error = result.Problem.Message ?? L["Refund.Conflict"];
                break;
            default:
                _error = result.Problem.Message ?? L["State.ErrorBody"];
                break;
        }

        _attemptId = Guid.NewGuid();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }

    [GeneratedRegex("^[0-9]{13}$")]
    private static partial Regex WalletRef();
}
