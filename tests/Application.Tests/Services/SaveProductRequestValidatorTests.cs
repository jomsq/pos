using Application.Catalog;
using Contracts.Catalog;
using Contracts.Common;
using FluentAssertions;
using Pricing;

namespace Application.Tests.Services;

public class SaveProductRequestValidatorTests
{
    private readonly SaveProductRequestValidator _validator = new();

    private static SaveProductRequest Valid() => new()
    {
        Name = "Pancit Canton Original 60g",
        Sku = "NDL-0060",
        Barcode = Ean13.InStore(42),
        BaseUnit = "pc",
        CostPrice = 13.2m,
        RetailPrice = 16m,
        Units = [new ProductUnitDto(null, "box", 72, Ean13.InStore(43), true)],
        Tiers =
        [
            new PriceTierDto(null, 1, "Wholesale 1", TierMode.MinQty, 12, 15m),
            new PriceTierDto(null, 2, "Dealer", TierMode.Manual, null, 14m),
        ],
    };

    private static PriceTierDto Tier(int position, string name) => new(null, position, name, TierMode.MinQty, position * 10, 10m);

    [Fact]
    public void Validate_ValidProduct_Passes()
    {
        _validator.Validate(Valid()).IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_NoBarcode_Passes()
    {
        _validator.Validate(Valid() with { Barcode = null }).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("4800016644291")]
    [InlineData("12345")]
    [InlineData("480001664429X")]
    public void Validate_InvalidEan_FailsOnBarcode(string barcode)
    {
        var result = _validator.Validate(Valid() with { Barcode = barcode });

        result.Errors.Should().Contain(e => e.PropertyName == "Barcode");
    }

    [Fact]
    public void Validate_InvalidUnitEan_Fails()
    {
        var result = _validator.Validate(Valid() with { Units = [new ProductUnitDto(null, "box", 72, "4800016644291", true)] });

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_ScannedUpcA_Passes()
    {
        // "0 769503412177" on the pack; scanners send it as 12 digits.
        var result = _validator.Validate(Valid() with
        {
            Barcode = "769503412177",
            Units = [new ProductUnitDto(null, "box", 72, "012345678905", true)],
        });

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_SameCodeAsUpcAAndEan13_IsADuplicate()
    {
        var result = _validator.Validate(Valid() with
        {
            Barcode = "769503412177",
            Units = [new ProductUnitDto(null, "box", 72, "0769503412177", true)],
        });

        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("different barcodes"));
    }

    [Fact]
    public void Validate_SixTiers_Fails()
    {
        var tiers = Enumerable.Range(1, 6).Select(i => Tier(i, $"T{i}")).ToList();

        var result = _validator.Validate(Valid() with { Tiers = tiers });

        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("at most 5"));
    }

    [Fact]
    public void Validate_MinQtyTierWithoutMinimum_Fails()
    {
        var result = _validator.Validate(Valid() with { Tiers = [new PriceTierDto(null, 1, "Bulk", TierMode.MinQty, null, 9m)] });

        result.Errors.Should().Contain(e => e.PropertyName.EndsWith("MinQty"));
    }

    [Fact]
    public void Validate_MinQtyZero_Fails()
    {
        var result = _validator.Validate(Valid() with { Tiers = [new PriceTierDto(null, 1, "Bulk", TierMode.MinQty, 0, 9m)] });

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_DuplicateTierNamesIgnoringCase_Fails()
    {
        var result = _validator.Validate(Valid() with { Tiers = [Tier(1, "Bulk"), Tier(2, "bulk")] });

        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("names must be unique"));
    }

    [Fact]
    public void Validate_DuplicatePositions_Fails()
    {
        var result = _validator.Validate(Valid() with { Tiers = [Tier(1, "A"), Tier(1, "B")] });

        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("positions must be unique"));
    }

    [Fact]
    public void Validate_PositionOutOfRange_Fails()
    {
        var result = _validator.Validate(Valid() with { Tiers = [Tier(6, "A")] });

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validate_TierNamedRetail_Fails()
    {
        var result = _validator.Validate(Valid() with { Tiers = [Tier(1, "Retail")] });

        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("reserved"));
    }

    [Fact]
    public void Validate_UnitReusesProductBarcode_Fails()
    {
        var request = Valid();

        var result = _validator.Validate(request with { Units = [new ProductUnitDto(null, "box", 72, request.Barcode, true)] });

        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("different barcodes"));
    }

    [Fact]
    public void Barcodes_ProductAndUnits_ReturnsAllNonEmpty()
    {
        var codes = SaveProductRequestValidator.Barcodes(Valid() with
        {
            Units = [new ProductUnitDto(null, "box", 72, Ean13.InStore(43), true), new ProductUnitDto(null, "pack", 6, " ", true)],
        });

        codes.Should().Equal(Ean13.InStore(42), Ean13.InStore(43));
    }
}
