namespace Pricing;

public static class ReorderMath
{
    /// <summary>
    /// Purchase units to order so stock reaches the reorder quantity, when stock is below the reorder level.
    /// </summary>
    public static int SuggestPurchaseUnits(decimal onHand, decimal reorderLevel, decimal reorderQty, decimal unitSize)
    {
        if (onHand >= reorderLevel || unitSize <= 0)
        {
            return 0;
        }

        var needed = reorderQty - Math.Max(onHand, 0m);
        return needed <= 0 ? 0 : (int)Math.Ceiling(needed / unitSize);
    }
}
