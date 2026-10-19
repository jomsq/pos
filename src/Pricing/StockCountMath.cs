namespace Pricing;

public static class StockCountMath
{
    /// <summary>
    /// Selling continues during a count: the expected quantity is the snapshot at the start plus every
    /// movement (in − out) between the start and the moment the line was counted.
    /// </summary>
    public static decimal Expected(decimal systemAtStart, decimal netMovementSinceStart) =>
        systemAtStart + netMovementSinceStart;

    /// <summary>Counted − expected; negative means stock is missing.</summary>
    public static decimal Variance(decimal systemAtStart, decimal netMovementSinceStart, decimal counted) =>
        counted - Expected(systemAtStart, netMovementSinceStart);
}
