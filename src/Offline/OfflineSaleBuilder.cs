using Contracts.Common;
using Contracts.Sales;
using Contracts.Sync;
using Pricing;

namespace Offline;

/// <summary>One line of an offline cart: a product, a quantity in the base unit, and an optional tier override.</summary>
public sealed record OfflineCartLine(Guid ProductId, decimal Qty, string? TierOverride = null);

/// <summary>An SC/PWD, BNPC or manual discount captured offline; the approver is carried as an id, not a token.</summary>
public sealed record OfflineDiscount(
    DiscountKind Kind,
    decimal? ManualRate = null,
    string? IdNumber = null,
    string? IdName = null,
    ScPwdType? IdType = null,
    Guid? OfflineApproverId = null);

/// <summary>A line voided before payment, approved offline.</summary>
public sealed record OfflineVoidedLine(Guid ProductId, decimal Qty, decimal Amount, string Reason, Guid? OfflineApproverId = null);

/// <summary>What the cashier rang up offline, before pricing.</summary>
public sealed record OfflineCart(
    CustomerType CustomerType,
    Guid? CustomerId,
    IReadOnlyList<OfflineCartLine> Lines,
    IReadOnlyList<PaymentRequest> Payments,
    OfflineDiscount? Discount = null,
    IReadOnlyList<OfflineVoidedLine>? VoidedLines = null);

/// <summary>The sale context the terminal supplies: who is selling, the numbers it reserved, and the client time.</summary>
public sealed record OfflineSaleContext(Guid SaleId, long SiNumber, int ShiftNumber, string CashierName, DateTime ClientCreatedAt);

/// <summary>The printable receipt plus the request to enqueue for sync. Both describe the same sale.</summary>
public sealed record OfflineSale(ReceiptDto Receipt, CreateSaleRequest Request);

/// <summary>
/// Prices an offline cart with the cached catalog and the SAME math the server uses
/// (<see cref="TierResolver"/> + <see cref="CartCalculator"/> over the cached <see cref="Contracts.Settings.StoreSettingsDto"/>
/// rates), then produces a full local <see cref="ReceiptDto"/> and the <see cref="CreateSaleRequest"/> to queue.
/// </summary>
public sealed class OfflineSaleBuilder
{
    private readonly ILocalStore _store;

    public OfflineSaleBuilder(ILocalStore store) => _store = store;

    /// <summary>
    /// Prices a <see cref="CreateSaleRequest"/> the UI already assembled, preserving its <c>Id</c>. Returns the
    /// receipt plus the same request re-stamped with the terminal's SI/shift numbers and client time.
    /// </summary>
    public Task<OfflineSale> BuildAsync(CreateSaleRequest request, OfflineSaleContext context, CancellationToken cancellationToken = default)
    {
        var discount = request.Discount is null
            ? null
            : new OfflineDiscount(
                request.Discount.Kind, request.Discount.ManualRate, request.Discount.IdNumber,
                request.Discount.IdName, request.Discount.IdType, request.Discount.OfflineApproverId);

        var cart = new OfflineCart(
            request.CustomerType,
            request.CustomerId,
            request.Lines.Select(l => new OfflineCartLine(l.ProductId, l.Qty, l.TierOverride)).ToList(),
            request.Payments,
            discount,
            request.VoidedLines?
                .Select(v => new OfflineVoidedLine(v.ProductId, v.Qty, v.Amount, v.Reason, v.OfflineApproverId))
                .ToList());

        return BuildAsync(cart, context with { SaleId = request.Id }, cancellationToken);
    }

    public async Task<OfflineSale> BuildAsync(OfflineCart cart, OfflineSaleContext context, CancellationToken cancellationToken = default)
    {
        var settings = await _store.GetSettingsAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No cached store settings; cannot price offline.");
        var terminal = await _store.GetTerminalAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No cached terminal; cannot build a receipt offline.");

        var rates = new PricingRates(settings.VatRate, settings.ScPwdRate, settings.BnpcRate);

        var pricingLines = new List<CartLineInput>(cart.Lines.Count);
        var receiptLines = new List<ReceiptLineDto>(cart.Lines.Count);
        var saleLines = new List<SaleLineRequest>(cart.Lines.Count);

        foreach (var line in cart.Lines)
        {
            var product = await _store.GetProductAsync(line.ProductId, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Product {line.ProductId} is not in the cached catalog.");

            var tier = TierResolver.Resolve(product.RetailPrice, product.Tiers, line.Qty, cart.CustomerType, line.TierOverride);
            var lineTotal = CartCalculator.LineTotal(line.Qty, tier.UnitPrice);
            var retailLineTotal = CartCalculator.LineTotal(line.Qty, product.RetailPrice);

            pricingLines.Add(new CartLineInput(
                line.Qty, product.RetailPrice, tier.UnitPrice,
                product.ScPwdEligible, product.BasicNecessity, product.VatExempt));

            receiptLines.Add(new ReceiptLineDto(
                product.Name, line.Qty, product.BaseUnit, product.RetailPrice, tier.UnitPrice, lineTotal,
                tier.Tier?.Name, retailLineTotal - lineTotal));

            saleLines.Add(new SaleLineRequest(line.ProductId, line.Qty, line.TierOverride));
        }

        var discountInput = cart.Discount is null
            ? DiscountInput.None
            : new DiscountInput(cart.Discount.Kind, cart.Discount.ManualRate ?? 0m);

        var totals = CartCalculator.Calculate(pricingLines, discountInput, rates);

        var totalTendered = cart.Payments.Sum(p => p.Tendered ?? p.Amount);
        var change = CartCalculator.Round(totalTendered - totals.Total);
        var payments = cart.Payments.Select(p => new PaymentDto(
            p.Method, p.Amount, p.Tendered,
            p.Tendered.HasValue ? CartCalculator.Round(p.Tendered.Value - p.Amount) : 0m,
            p.ReferenceNo, p.ApprovalCode, p.CardLast4)).ToList();

        var customerName = await ResolveCustomerNameAsync(cart.CustomerId, cancellationToken).ConfigureAwait(false);

        var header = new ReceiptHeaderDto(
            settings.StoreName, settings.OperatorName, settings.Address, settings.VatRegTin,
            terminal.MachineId, terminal.SerialNo, terminal.PtuNo,
            settings.PosProviderName, settings.AccreditationNo, settings.ReceiptFooter);

        var discountKind = cart.Discount?.Kind ?? DiscountKind.None;

        var receipt = new ReceiptDto(
            context.SaleId, CashMath.FormatSiNo(context.SiNumber), terminal.Code, context.CashierName,
            context.ClientCreatedAt, cart.CustomerType, customerName, receiptLines, totals, payments, change,
            discountKind, cart.Discount?.IdNumber, cart.Discount?.IdName, ReprintCount: 0, header, cart.Discount?.IdType);

        var request = new CreateSaleRequest
        {
            Id = context.SaleId,
            CustomerType = cart.CustomerType,
            CustomerId = cart.CustomerId,
            Lines = saleLines,
            Discount = cart.Discount is null
                ? null
                : new DiscountRequest(
                    cart.Discount.Kind, cart.Discount.ManualRate, cart.Discount.IdNumber, cart.Discount.IdName,
                    ApprovalToken: null, cart.Discount.IdType, cart.Discount.OfflineApproverId),
            Payments = cart.Payments,
            ExpectedTotal = totals.Total,
            VoidedLines = cart.VoidedLines?
                .Select(v => new VoidedLineRequest(v.ProductId, v.Qty, v.Amount, v.Reason, ApprovalToken: null, v.OfflineApproverId))
                .ToList(),
            SiNumber = context.SiNumber,
            ShiftNumber = context.ShiftNumber,
            ClientCreatedAt = context.ClientCreatedAt,
        };

        return new OfflineSale(receipt, request);
    }

    private async Task<string?> ResolveCustomerNameAsync(Guid? customerId, CancellationToken cancellationToken)
    {
        if (customerId is null)
        {
            return null;
        }

        var customers = await _store.GetCustomersAsync(cancellationToken).ConfigureAwait(false);
        return customers.FirstOrDefault(c => c.Id == customerId.Value)?.Name;
    }
}
