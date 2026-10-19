using System.Text.RegularExpressions;
using Application.Common;
using Contracts.Common;
using Contracts.Sales;

namespace Application.Sales;

public sealed record AllocatedPayment(
    PaymentMethod Method,
    decimal Amount,
    decimal? Tendered,
    decimal Change,
    string? ReferenceNo,
    string? ApprovalCode,
    string? CardLast4);

/// <summary>Validates tenders against the sale total and works out the change. Pure logic.</summary>
public static partial class PaymentAllocator
{
    [GeneratedRegex("^[0-9]{13}$")]
    private static partial Regex WalletReference();

    [GeneratedRegex("^[0-9]{4}$")]
    private static partial Regex Last4();

    /// <summary>
    /// Rules: every payment is positive; GCash/Maya need a 13-digit reference; card needs an approval code and last 4 digits;
    /// non-cash payments may not exceed the total; everything together must cover it. Change comes out of cash.
    /// Stored cash amounts are net of change (tendered − change).
    /// </summary>
    public static (IReadOnlyList<AllocatedPayment> Payments, decimal Change) Allocate(IReadOnlyList<PaymentRequest> payments, decimal total)
    {
        if (payments.Count == 0)
        {
            throw new BadRequestException("payments", "At least one payment is required.");
        }

        for (var i = 0; i < payments.Count; i++)
        {
            var p = payments[i];
            var field = $"payments[{i}]";
            if (p.Amount <= 0)
            {
                throw new BadRequestException($"{field}.amount", "Payment amount must be positive.");
            }

            switch (p.Method)
            {
                case PaymentMethod.GCash or PaymentMethod.Maya when p.ReferenceNo is null || !WalletReference().IsMatch(p.ReferenceNo.Trim()):
                    throw new BadRequestException($"{field}.referenceNo", $"{p.Method} needs the 13-digit reference number.");
                case PaymentMethod.Card when string.IsNullOrWhiteSpace(p.ApprovalCode):
                    throw new BadRequestException($"{field}.approvalCode", "Card payments need the approval code.");
                case PaymentMethod.Card when p.CardLast4 is null || !Last4().IsMatch(p.CardLast4):
                    throw new BadRequestException($"{field}.cardLast4", "Card payments need the last 4 digits of the card.");
            }
        }

        var nonCash = payments.Where(p => p.Method != PaymentMethod.Cash).Sum(p => p.Amount);
        if (nonCash > total)
        {
            throw new BadRequestException("payments", "Only cash may exceed the total.");
        }

        var tendered = payments.Select(p => p.Method == PaymentMethod.Cash ? Math.Max(p.Amount, p.Tendered ?? p.Amount) : p.Amount).ToList();
        var paid = tendered.Sum();
        if (paid < total)
        {
            throw new BadRequestException("payments", $"Payments ({paid:0.00}) do not cover the total ({total:0.00}).");
        }

        var change = paid - total;
        var remaining = change;
        var result = new AllocatedPayment[payments.Count];
        for (var i = payments.Count - 1; i >= 0; i--)
        {
            var p = payments[i];
            if (p.Method == PaymentMethod.Cash)
            {
                var lineChange = Math.Min(remaining, tendered[i]);
                remaining -= lineChange;
                result[i] = new AllocatedPayment(p.Method, tendered[i] - lineChange, tendered[i], lineChange, null, null, null);
            }
            else
            {
                result[i] = new AllocatedPayment(p.Method, p.Amount, null, 0m, p.ReferenceNo?.Trim(), p.ApprovalCode?.Trim(), p.CardLast4);
            }
        }

        // A cash tender handed back in full as change is not a payment.
        return (result.Where(r => r.Amount > 0 || r.Method != PaymentMethod.Cash).ToList(), change);
    }
}
