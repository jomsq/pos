namespace Pricing;

public static class CostMath
{
    /// <summary>
    /// Weighted average cost per base unit after receiving stock.
    /// Negative stock on hand counts as zero, so a receipt never inherits a cost from oversold stock.
    /// </summary>
    public static decimal WeightedAverage(decimal onHand, decimal oldCost, decimal receivedQty, decimal unitCost)
    {
        if (receivedQty <= 0)
        {
            return oldCost;
        }

        var existing = Math.Max(onHand, 0m);
        if (existing == 0)
        {
            return Math.Round(unitCost, 4, MidpointRounding.AwayFromZero);
        }

        var average = (existing * oldCost + receivedQty * unitCost) / (existing + receivedQty);
        return Math.Round(average, 4, MidpointRounding.AwayFromZero);
    }

    /// <summary>Stock value at cost; negative stock is valued at zero.</summary>
    public static decimal StockValue(decimal onHand, decimal cost) =>
        CartCalculator.Round(Math.Max(onHand, 0m) * cost);
}
