using FluentAssertions;
using Pricing;

namespace Application.Tests.Pricing;

public class InventoryMathTests
{
    [Fact]
    public void WeightedAverage_SameCostReceived_KeepsCost()
    {
        // 342 pcs at ₱13.20, then a box of 72 at ₱950.40 (₱13.20 per pc).
        CostMath.WeightedAverage(342, 13.20m, 72, 950.40m / 72).Should().Be(13.20m);
    }

    [Fact]
    public void WeightedAverage_HigherCost_BlendsByQuantity()
    {
        // 100 at ₱10 + 100 at ₱12 → ₱11.
        CostMath.WeightedAverage(100, 10m, 100, 12m).Should().Be(11m);
    }

    [Fact]
    public void WeightedAverage_NegativeStock_UsesReceivedCost()
    {
        CostMath.WeightedAverage(-5, 10m, 20, 12.5m).Should().Be(12.5m);
    }

    [Fact]
    public void WeightedAverage_NothingReceived_KeepsOldCost()
    {
        CostMath.WeightedAverage(10, 9.99m, 0, 50m).Should().Be(9.99m);
    }

    [Fact]
    public void StockValue_NegativeStock_IsZero()
    {
        CostMath.StockValue(-3, 22.80m).Should().Be(0m);
        CostMath.StockValue(3, 22.80m).Should().Be(68.40m);
    }

    [Fact]
    public void Allocate_TakesSoonestExpiryFirstAndNeverGoesNegative()
    {
        var late = new LotBalance(Guid.NewGuid(), new DateOnly(2026, 12, 1), new DateTime(2026, 10, 1), 10);
        var soon = new LotBalance(Guid.NewGuid(), new DateOnly(2026, 10, 20), new DateTime(2026, 10, 5), 4);
        var noDate = new LotBalance(Guid.NewGuid(), null, new DateTime(2026, 9, 1), 5);

        var result = LotAllocator.Allocate([late, noDate, soon], 20);

        result.Deductions.Should().Equal(
            new LotDeduction(soon.LotId, 4),
            new LotDeduction(late.LotId, 10),
            new LotDeduction(noDate.LotId, 5));
        result.Untracked.Should().Be(1);
    }

    [Fact]
    public void Allocate_ExpiredLastOn_UsesGoodStockBeforeExpiredLots()
    {
        var today = new DateOnly(2026, 10, 19);
        var expired = new LotBalance(Guid.NewGuid(), today.AddDays(-3), new DateTime(2026, 9, 1), 4);
        var expiresToday = new LotBalance(Guid.NewGuid(), today, new DateTime(2026, 9, 15), 2);
        var later = new LotBalance(Guid.NewGuid(), today.AddDays(20), new DateTime(2026, 10, 1), 10);

        var result = LotAllocator.Allocate([expired, later, expiresToday], 5, expiredLastOn: today);

        // A lot expiring today is still sellable; the expired lot is untouched while good stock is left.
        result.Deductions.Should().Equal(new LotDeduction(expiresToday.LotId, 2), new LotDeduction(later.LotId, 3));
        result.Untracked.Should().Be(0);
    }

    [Fact]
    public void Allocate_ExpiredLastOn_FallsBackToExpiredLotsWhenGoodStockRunsOut()
    {
        var today = new DateOnly(2026, 10, 19);
        var expired = new LotBalance(Guid.NewGuid(), today.AddDays(-3), new DateTime(2026, 9, 1), 4);
        var good = new LotBalance(Guid.NewGuid(), today.AddDays(20), new DateTime(2026, 10, 1), 1);

        var result = LotAllocator.Allocate([expired, good], 3, expiredLastOn: today);

        result.Deductions.Should().Equal(new LotDeduction(good.LotId, 1), new LotDeduction(expired.LotId, 2));
    }

    [Fact]
    public void Allocate_WithoutDate_TakesExpiredLotFirst()
    {
        var expired = new LotBalance(Guid.NewGuid(), new DateOnly(2026, 10, 16), new DateTime(2026, 9, 1), 4);
        var good = new LotBalance(Guid.NewGuid(), new DateOnly(2026, 11, 8), new DateTime(2026, 10, 1), 10);

        LotAllocator.Allocate([good, expired], 1).Deductions.Should().Equal(new LotDeduction(expired.LotId, 1));
    }

    [Fact]
    public void Allocate_SameExpiry_OldestReceiptFirst()
    {
        var newer = new LotBalance(Guid.NewGuid(), new DateOnly(2026, 11, 1), new DateTime(2026, 10, 10), 5);
        var older = new LotBalance(Guid.NewGuid(), new DateOnly(2026, 11, 1), new DateTime(2026, 10, 1), 5);

        LotAllocator.Allocate([newer, older], 3).Deductions.Should().Equal(new LotDeduction(older.LotId, 3));
    }

    [Theory]
    [InlineData(9, 24, 48, 12, 4)]    // softdrink: need 39 → 4 cases
    [InlineData(100, 144, 288, 72, 3)] // pancit: need 188 → 3 boxes
    [InlineData(150, 144, 288, 72, 0)] // not low
    [InlineData(-6, 24, 48, 12, 4)]    // oversold counts as zero
    public void SuggestPurchaseUnits_ReachesReorderQty(decimal onHand, decimal level, decimal qty, decimal unit, int expected)
    {
        ReorderMath.SuggestPurchaseUnits(onHand, level, qty, unit).Should().Be(expected);
    }

    [Fact]
    public void Variance_SalesDuringCount_AreAdjustedFor()
    {
        // System said 24 at the start; 3 sold before the shelf was counted; 20 counted → 1 missing.
        StockCountMath.Variance(24, -3, 20).Should().Be(-1);
    }

    [Fact]
    public void Encode_ValidCode_Has95ModulesWithGuards()
    {
        var pattern = Ean13.Encode("4800016644290");

        pattern.Should().HaveLength(95);
        pattern.Should().StartWith("101").And.EndWith("101");
        pattern.Substring(45, 5).Should().Be("01010");
    }

    [Fact]
    public void Encode_KnownCode_MatchesReferencePattern()
    {
        // 5901234123457 is the standard EAN-13 example.
        Ean13.Encode("5901234123457").Should().Be(
            "101" + "0001011" + "0100111" + "0110011" + "0010011" + "0111101" + "0011101" +
            "01010" + "1100110" + "1101100" + "1000010" + "1011100" + "1001110" + "1000100" + "101");
    }

    [Fact]
    public void Encode_InvalidCode_Throws()
    {
        var act = () => Ean13.Encode("4806502170126");
        act.Should().Throw<ArgumentException>();
    }
}
