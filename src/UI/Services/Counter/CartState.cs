using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Pricing;

namespace UI.Services.Counter;

public sealed class CartLine(Guid id, CounterProductDto product, decimal qty)
{
    public Guid Id { get; } = id;

    public CounterProductDto Product { get; internal set; } = product;

    /// <summary>Always in the product's base unit.</summary>
    public decimal Qty { get; internal set; } = qty;

    /// <summary>Null = automatic; "Retail" or a tier name when the cashier picked one.</summary>
    public string? TierOverride { get; internal set; }

    /// <summary>Weighed goods (kg, g, L) allow decimal quantities.</summary>
    public bool IsWeighed => CartState.IsWeighedUnit(Product.BaseUnit);
}

public sealed record PricedLine(
    CartLine Line,
    TierResult Tier,
    decimal Total,
    decimal RetailTotal,
    UpsellHint? Hint)
{
    public decimal Savings => RetailTotal - Total;

    public bool HasTier => Tier.Tier is not null;

    public string TierName => Tier.Tier?.Name ?? TierResolver.RetailOverride;
}

public sealed record CartDiscount(
    DiscountKind Kind,
    decimal ManualRate = 0m,
    string? IdNumber = null,
    string? IdName = null,
    string? ApprovalToken = null,
    ScPwdType? IdType = null,
    Guid? OfflineApproverId = null)
{
    public static readonly CartDiscount None = new(DiscountKind.None);

    public DiscountInput ToInput() => new(Kind, ManualRate);
}

/// <summary>The sale being rung up. Scoped: one cart per app window.</summary>
public sealed class CartState
{
    private static readonly string[] WeighedUnits = ["kg", "g", "l", "liter", "litre"];
    private readonly List<CartLine> _lines = [];
    private readonly List<VoidedLineRequest> _voided = [];
    private Guid? _attemptId;

    public event Action? Changed;

    public IReadOnlyList<CartLine> Lines => _lines;

    public IReadOnlyList<VoidedLineRequest> VoidedLines => _voided;

    public bool IsEmpty => _lines.Count == 0;

    public CustomerType CustomerType { get; private set; } = CustomerType.Retail;

    public CustomerDto? Customer { get; private set; }

    public CartDiscount Discount { get; private set; } = CartDiscount.None;

    public PricingRates Rates { get; set; } = PricingRates.Default;

    public Guid? LastAddedLineId { get; private set; }

    /// <summary>
    /// Id of the sale being paid. Created once per checkout attempt so a retried POST never makes a second sale;
    /// it changes whenever the cart changes.
    /// </summary>
    public Guid AttemptId => _attemptId ??= Guid.NewGuid();

    public static bool IsWeighedUnit(string unit) => WeighedUnits.Contains(unit.Trim().ToLowerInvariant());

    public PricedLine Price(CartLine line)
    {
        var p = line.Product;
        var tier = TierResolver.Resolve(p.RetailPrice, p.Tiers, line.Qty, CustomerType, line.TierOverride);
        var total = CartCalculator.LineTotal(line.Qty, tier.UnitPrice);
        var retail = CartCalculator.LineTotal(line.Qty, p.RetailPrice);
        var hint = TierResolver.NextTier(p.Tiers, line.Qty, tier.UnitPrice, line.TierOverride);
        return new PricedLine(line, tier, total, retail, hint);
    }

    public IReadOnlyList<PricedLine> PricedLines => _lines.Select(Price).ToList();

    public CartTotalsDto Totals => CartCalculator.Calculate(
        _lines.Select(l =>
        {
            var priced = Price(l);
            return new CartLineInput(l.Qty, l.Product.RetailPrice, priced.Tier.UnitPrice, l.Product.ScPwdEligible, l.Product.BasicNecessity, l.Product.VatExempt);
        }).ToList(),
        Discount.ToInput(),
        Rates);

    /// <summary>Adds a scanned or found product; the same product merges into its existing line.</summary>
    public CartLine Add(CounterProductDto product, decimal qty)
    {
        var line = _lines.FirstOrDefault(l => l.Product.Id == product.Id);
        if (line is null)
        {
            line = new CartLine(Guid.NewGuid(), product, qty);
            _lines.Add(line);
        }
        else
        {
            line.Product = product;
            line.Qty += qty;
        }

        LastAddedLineId = line.Id;
        Touch();
        return line;
    }

    /// <summary>Sets the quantity; at least 1 for counted goods, more than 0 for weighed goods.</summary>
    public bool SetQty(Guid lineId, decimal qty)
    {
        var line = Find(lineId);
        if (line is null || qty <= 0 || (!line.IsWeighed && (qty < 1 || decimal.Truncate(qty) != qty)))
        {
            return false;
        }

        line.Qty = Math.Round(qty, 3);
        Touch();
        return true;
    }

    public bool Step(Guid lineId, int delta)
    {
        var line = Find(lineId);
        return line is not null && SetQty(lineId, line.Qty + delta);
    }

    /// <summary>Tier chip tap: auto → Retail → each tier → auto.</summary>
    public void CycleTier(Guid lineId)
    {
        var line = Find(lineId);
        if (line is null)
        {
            return;
        }

        line.TierOverride = TierResolver.CycleOverride(line.Product.Tiers, line.TierOverride);
        Touch();
    }

    /// <summary>Removes a line. With an approval token (online) or an offline approver id the void is recorded on the sale.</summary>
    public void Void(Guid lineId, string reason, string? approvalToken, Guid? offlineApproverId = null)
    {
        var line = Find(lineId);
        if (line is null)
        {
            return;
        }

        var priced = Price(line);
        _lines.Remove(line);
        if (!string.IsNullOrEmpty(approvalToken) || offlineApproverId is not null)
        {
            _voided.Add(new VoidedLineRequest(line.Product.Id, line.Qty, priced.Total, reason, approvalToken, offlineApproverId));
        }

        if (LastAddedLineId == lineId)
        {
            LastAddedLineId = _lines.LastOrDefault()?.Id;
        }

        Touch();
    }

    public void SetCustomer(CustomerType type, CustomerDto? customer)
    {
        CustomerType = type;
        Customer = type == CustomerType.Retail ? null : customer;
        Touch();
    }

    public void SetDiscount(CartDiscount discount)
    {
        Discount = discount;
        Touch();
    }

    public CartLine? Find(Guid lineId) => _lines.FirstOrDefault(l => l.Id == lineId);

    public CreateSaleRequest BuildSale(IReadOnlyList<PaymentRequest> payments) => new()
    {
        Id = AttemptId,
        CustomerType = CustomerType,
        CustomerId = Customer?.Id,
        Lines = _lines.Select(l => new SaleLineRequest(l.Product.Id, l.Qty, l.TierOverride)).ToList(),
        Discount = Discount.Kind == DiscountKind.None
            ? null
            : new DiscountRequest(
                Discount.Kind,
                Discount.Kind == DiscountKind.Manual ? Discount.ManualRate : null,
                Discount.IdNumber,
                Discount.IdName,
                Discount.ApprovalToken,
                Discount.Kind is DiscountKind.ScPwd or DiscountKind.Bnpc ? Discount.IdType : null,
                Discount.OfflineApproverId),
        Payments = payments,
        ExpectedTotal = Totals.Total,
        VoidedLines = _voided.Count == 0 ? null : _voided.ToList(),
    };

    public HoldSaleRequest BuildHold(string? note) => new()
    {
        Id = Guid.NewGuid(),
        CustomerType = CustomerType,
        CustomerId = Customer?.Id,
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
        Lines = _lines.Select(l => new HeldLineDto(l.Product.Id, l.Qty, l.TierOverride)).ToList(),
        Total = Totals.Total,
    };

    /// <summary>Replaces the cart with a held sale.</summary>
    public void LoadHeld(HeldSaleDto held, IReadOnlyDictionary<Guid, CounterProductDto> products, CustomerDto? customer)
    {
        ClearCore();
        CustomerType = held.CustomerType;
        Customer = customer;
        foreach (var heldLine in held.Lines)
        {
            if (!products.TryGetValue(heldLine.ProductId, out var product))
            {
                continue;
            }

            var line = new CartLine(Guid.NewGuid(), product, heldLine.Qty) { TierOverride = heldLine.TierOverride };
            _lines.Add(line);
            LastAddedLineId = line.Id;
        }

        Touch();
    }

    public void Clear()
    {
        ClearCore();
        Touch();
    }

    /// <summary>Product as the counter sees it, from the full product record.</summary>
    public static CounterProductDto ToCounterProduct(ProductDto p) =>
        new(p.Id, p.Name, p.Sku, p.Barcode, p.BaseUnit, p.RetailPrice, p.ScPwdEligible, p.BasicNecessity, p.VatExempt, p.StockOnHand, p.Tiers);

    private void ClearCore()
    {
        _lines.Clear();
        _voided.Clear();
        CustomerType = CustomerType.Retail;
        Customer = null;
        Discount = CartDiscount.None;
        LastAddedLineId = null;
    }

    private void Touch()
    {
        _attemptId = null;
        Changed?.Invoke();
    }
}
