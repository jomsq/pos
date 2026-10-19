using Contracts.Catalog;
using Contracts.Common;

namespace Pricing;

/// <summary>The tier a cart line is priced at. Tier is null when the line sells at retail.</summary>
public sealed record TierResult(PriceTierDto? Tier, decimal UnitPrice, TierSource Source);

/// <summary>"Add {QtyNeeded} more for {TierName} at {Price}".</summary>
public sealed record UpsellHint(string TierName, decimal QtyNeeded, decimal Price);

public static class TierResolver
{
    /// <summary>Override value meaning "sell at retail price".</summary>
    public const string RetailOverride = "Retail";

    /// <summary>Name of the manual tier a Dealer customer gets automatically.</summary>
    public const string DealerTierName = "Dealer";

    /// <summary>
    /// Picks the price for a line:
    /// 1. a cashier override wins;
    /// 2. a Dealer customer gets the product's Dealer tier when it has one;
    /// 3. Wholesale and Dealer customers start from the first quantity tier;
    /// 4. any quantity tier the line qualifies for wins when it is cheaper.
    /// Manual tiers are never applied by quantity.
    /// </summary>
    public static TierResult Resolve(
        decimal retailPrice,
        IReadOnlyList<PriceTierDto> tiers,
        decimal qty,
        CustomerType customerType,
        string? tierOverride)
    {
        var ordered = tiers.OrderBy(t => t.Position).ToList();

        if (tierOverride is not null)
        {
            if (string.Equals(tierOverride, RetailOverride, StringComparison.OrdinalIgnoreCase))
            {
                return new TierResult(null, retailPrice, TierSource.Override);
            }

            var picked = ordered.FirstOrDefault(t => string.Equals(t.Name, tierOverride, StringComparison.OrdinalIgnoreCase));
            if (picked is not null)
            {
                return new TierResult(picked, picked.Price, TierSource.Override);
            }
        }

        if (customerType == CustomerType.Dealer)
        {
            var dealer = ordered.FirstOrDefault(t => string.Equals(t.Name, DealerTierName, StringComparison.OrdinalIgnoreCase));
            if (dealer is not null)
            {
                return new TierResult(dealer, dealer.Price, TierSource.Customer);
            }
        }

        var best = new TierResult(null, retailPrice, TierSource.Auto);
        var qtyTiers = ordered.Where(t => t.Mode == TierMode.MinQty).ToList();

        if (customerType != CustomerType.Retail && qtyTiers.Count > 0)
        {
            best = new TierResult(qtyTiers[0], qtyTiers[0].Price, TierSource.Customer);
        }

        foreach (var tier in qtyTiers)
        {
            if (qty >= (tier.MinQty ?? decimal.MaxValue) && tier.Price < best.UnitPrice)
            {
                best = new TierResult(tier, tier.Price, TierSource.Auto);
            }
        }

        return best;
    }

    /// <summary>The nearest quantity tier the line could reach that is cheaper than its current price.</summary>
    public static UpsellHint? NextTier(IReadOnlyList<PriceTierDto> tiers, decimal qty, decimal currentPrice, string? tierOverride)
    {
        if (tierOverride is not null)
        {
            return null;
        }

        var next = tiers
            .Where(t => t.Mode == TierMode.MinQty && t.MinQty > qty && t.Price < currentPrice)
            .OrderBy(t => t.MinQty)
            .FirstOrDefault();

        return next is null ? null : new UpsellHint(next.Name, next.MinQty!.Value - qty, next.Price);
    }

    /// <summary>
    /// The value the tier chip moves to when tapped: auto (null) → Retail → each tier in order → auto.
    /// </summary>
    public static string? CycleOverride(IReadOnlyList<PriceTierDto> tiers, string? current)
    {
        var names = new List<string> { RetailOverride };
        names.AddRange(tiers.OrderBy(t => t.Position).Select(t => t.Name));

        if (current is null)
        {
            return names[0];
        }

        var index = names.FindIndex(n => string.Equals(n, current, StringComparison.OrdinalIgnoreCase));
        return index < 0 || index == names.Count - 1 ? null : names[index + 1];
    }
}
