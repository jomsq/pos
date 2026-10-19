using Contracts.Catalog;
using Contracts.Common;
using Pricing;

namespace Application.Tests.Pricing;

/// <summary>The six sample products and the cart from the checkout design.</summary>
internal static class SampleCatalog
{
    internal sealed record Item(string Name, decimal Retail, PriceTierDto[] Tiers, bool BasicNecessity = true, bool ScPwdEligible = true);

    private static PriceTierDto Qty(int pos, string name, decimal min, decimal price) => new(null, pos, name, TierMode.MinQty, min, price);
    private static PriceTierDto Manual(int pos, string name, decimal price) => new(null, pos, name, TierMode.Manual, null, price);

    public static readonly Item PancitCanton = new("Pancit Canton Original 60g", 16m,
        [Qty(1, "Wholesale 1", 12, 15m), Qty(2, "Per Box (72)", 72, 14.25m), Manual(3, "Dealer", 14m)]);

    public static readonly Item Coffee = new("3-in-1 Coffee Twin Pack", 14m,
        [Qty(1, "Wholesale 1", 10, 12.75m), Manual(2, "Dealer", 12.25m)]);

    public static readonly Item Sardines = new("Sardines in Tomato Sauce 155g", 27m,
        [Qty(1, "Wholesale 1", 6, 25.5m), Qty(2, "Per Box (100)", 100, 24m), Manual(3, "Dealer", 24.5m)]);

    public static readonly Item CornedBeef = new("Corned Beef 150g", 56m, [Qty(1, "Wholesale 1", 6, 53m)]);

    public static readonly Item Rice = new("Rice, Well-milled", 52m, [Qty(1, "Per Sack (25 kg)", 25, 49m)]);

    public static readonly Item Softdrink = new("Softdrink 1.5L", 75m,
        [Qty(1, "Per Case (12)", 12, 70m), Manual(2, "Dealer", 68m)], BasicNecessity: false, ScPwdEligible: false);

    public static readonly (Item Item, decimal Qty)[] DesignCart =
    [
        (PancitCanton, 12), (Coffee, 4), (Sardines, 6), (CornedBeef, 2), (Rice, 5), (Softdrink, 1),
    ];

    public static List<CartLineInput> Lines(CustomerType customer = CustomerType.Retail, bool allScPwdEligible = false) =>
        DesignCart.Select(c =>
        {
            var tier = TierResolver.Resolve(c.Item.Retail, c.Item.Tiers, c.Qty, customer, null);
            return new CartLineInput(c.Qty, c.Item.Retail, tier.UnitPrice,
                allScPwdEligible || c.Item.ScPwdEligible, c.Item.BasicNecessity, VatExempt: false);
        }).ToList();
}
