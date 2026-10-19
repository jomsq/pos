using Contracts.Common;
using FluentAssertions;
using Pricing;
using static Application.Tests.Pricing.SampleCatalog;

namespace Application.Tests.Pricing;

public class TierResolverTests
{
    [Fact]
    public void Resolve_RetailBelowMinimum_UsesRetailPrice()
    {
        var result = TierResolver.Resolve(Coffee.Retail, Coffee.Tiers, 4, CustomerType.Retail, null);

        result.Tier.Should().BeNull();
        result.UnitPrice.Should().Be(14m);
        result.Source.Should().Be(TierSource.Auto);
    }

    [Fact]
    public void Resolve_QtyReachesMinimum_AppliesTierAutomatically()
    {
        var result = TierResolver.Resolve(PancitCanton.Retail, PancitCanton.Tiers, 12, CustomerType.Retail, null);

        result.Tier!.Name.Should().Be("Wholesale 1");
        result.UnitPrice.Should().Be(15m);
        result.Source.Should().Be(TierSource.Auto);
    }

    [Fact]
    public void Resolve_SeveralTiersQualify_PicksLowestPrice()
    {
        var result = TierResolver.Resolve(PancitCanton.Retail, PancitCanton.Tiers, 72, CustomerType.Retail, null);

        result.Tier!.Name.Should().Be("Per Box (72)");
        result.UnitPrice.Should().Be(14.25m);
    }

    [Fact]
    public void Resolve_ManualTier_IsNeverAppliedByQuantity()
    {
        var result = TierResolver.Resolve(PancitCanton.Retail, PancitCanton.Tiers, 1000, CustomerType.Retail, null);

        result.Tier!.Name.Should().NotBe("Dealer");
    }

    [Fact]
    public void Resolve_WholesaleCustomer_StartsFromFirstQuantityTier()
    {
        var result = TierResolver.Resolve(Coffee.Retail, Coffee.Tiers, 1, CustomerType.Wholesale, null);

        result.Tier!.Name.Should().Be("Wholesale 1");
        result.Source.Should().Be(TierSource.Customer);
    }

    [Fact]
    public void Resolve_DealerCustomer_UsesDealerTier()
    {
        var result = TierResolver.Resolve(Softdrink.Retail, Softdrink.Tiers, 1, CustomerType.Dealer, null);

        result.Tier!.Name.Should().Be("Dealer");
        result.UnitPrice.Should().Be(68m);
        result.Source.Should().Be(TierSource.Customer);
    }

    [Fact]
    public void Resolve_DealerCustomerWithoutDealerTier_FallsBackToWholesale()
    {
        var result = TierResolver.Resolve(CornedBeef.Retail, CornedBeef.Tiers, 2, CustomerType.Dealer, null);

        result.Tier!.Name.Should().Be("Wholesale 1");
        result.UnitPrice.Should().Be(53m);
    }

    [Fact]
    public void Resolve_RetailOverride_BeatsQualifyingTier()
    {
        var result = TierResolver.Resolve(PancitCanton.Retail, PancitCanton.Tiers, 12, CustomerType.Retail, TierResolver.RetailOverride);

        result.Tier.Should().BeNull();
        result.UnitPrice.Should().Be(16m);
        result.Source.Should().Be(TierSource.Override);
    }

    [Fact]
    public void NextTier_BelowMinimum_SuggestsQtyNeeded()
    {
        var hint = TierResolver.NextTier(Coffee.Tiers, 4, 14m, null);

        hint.Should().Be(new UpsellHint("Wholesale 1", 6, 12.75m));
    }

    [Fact]
    public void NextTier_WithOverride_ReturnsNull()
    {
        TierResolver.NextTier(Coffee.Tiers, 4, 14m, "Retail").Should().BeNull();
    }

    [Fact]
    public void CycleOverride_WalksRetailThenTiersThenBackToAuto()
    {
        var steps = new List<string?>();
        string? current = null;
        for (var i = 0; i < 5; i++)
        {
            current = TierResolver.CycleOverride(PancitCanton.Tiers, current);
            steps.Add(current);
        }

        steps.Should().Equal("Retail", "Wholesale 1", "Per Box (72)", "Dealer", null);
    }
}
