using Bunit;
using Contracts.Catalog;
using Contracts.Settings;
using FluentAssertions;
using NSubstitute;
using UI.Features.Products;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class ProductEditTests : PosTestContext
{
    public ProductEditTests()
    {
        SignInBackOffice();
        Catalog.GetCategoriesAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CategoryDto>>.Success([new CategoryDto(Guid.NewGuid(), "Noodles")]));
        Settings.GetStoreAsync(default).ReturnsForAnyArgs(ApiResult<StoreSettingsDto>.Success(new StoreSettingsDto { StoreName = "Mini Grocery", MarginWarnFloor = 0.06m }));
    }

    [Fact]
    public void ProductEdit_InvalidEan13_ShowsValidationAndDoesNotSave()
    {
        var cut = Render<ProductEdit>();
        cut.WaitForAssertion(() => cut.Find("#barcode"));

        cut.Find("#barcode").Change("4800016644291");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Not a valid EAN-13 barcode"));
        cut.Markup.Should().Contain("The Name field is required.");
        Catalog.DidNotReceiveWithAnyArgs().CreateProductAsync(default!, default);
    }

    [Fact]
    public void ProductEdit_ValidEan13_ShowsValidHint()
    {
        var cut = Render<ProductEdit>();
        cut.WaitForAssertion(() => cut.Find("#barcode"));

        cut.Find("#barcode").Change("4800016644290");

        cut.Find(".field-ok").TextContent.Should().Be("Valid EAN-13");
        cut.Markup.Should().NotContain("Not a valid EAN-13 barcode");
    }

    [Fact]
    public void ProductEdit_ScannedUpcA_GetsLeadingZeroAndIsValid()
    {
        var cut = Render<ProductEdit>();
        cut.WaitForAssertion(() => cut.Find("#barcode"));

        // Pack shows "0 769503412177"; the scanner sends 12 digits.
        cut.Find("#barcode").Change("769503412177");

        cut.WaitForAssertion(() => cut.Find("#barcode").GetAttribute("value").Should().Be("0769503412177"));
        cut.Find(".field-ok").TextContent.Should().Be("Valid EAN-13");
    }

    [Fact]
    public void ProductForm_ToRequest_SavesUpcAAsEan13()
    {
        var form = new ProductForm { Name = "Imported Chips", Sku = "SNK-1", Barcode = "769503412177" };
        form.Units.Add(new UnitRow { Name = "box", QtyInBase = 12, Barcode = " 012345678905 " });

        var request = form.ToRequest(isNew: true);

        request.Barcode.Should().Be("0769503412177");
        request.Units.Should().ContainSingle().Which.Barcode.Should().Be("0012345678905");
        form.Problems().Should().NotContain(p => p.Field == nameof(ProductForm.Barcode));
    }

    [Fact]
    public void ProductEdit_TierBelowMarginFloor_ShowsSoftWarning()
    {
        var product = new ProductDto(Guid.NewGuid(), "Pancit Canton Original 60g", "NDL-0060", "4800016644290", null, "pc",
            13.20m, 16m, 144, 288, true, true, false, false, true, 342,
            [new ProductUnitDto(Guid.NewGuid(), "box", 72, null, true)],
            [
                new PriceTierDto(Guid.NewGuid(), 1, "Wholesale 1", Contracts.Common.TierMode.MinQty, 12, 15m),
                new PriceTierDto(Guid.NewGuid(), 2, "Per Box (72)", Contracts.Common.TierMode.MinQty, 72, 14.25m),
                new PriceTierDto(Guid.NewGuid(), 3, "Dealer", Contracts.Common.TierMode.Manual, null, 14m),
            ]);
        Catalog.GetProductAsync(product.Id, Arg.Any<CancellationToken>()).Returns(ApiResult<ProductDto>.Success(product));

        var cut = Render<ProductEdit>(p => p.Add(x => x.Id, product.Id));

        cut.WaitForAssertion(() => cut.Find("[data-testid=retail-margin]").TextContent.Trim().Should().Be("17.5% · ₱2.80"));
        var warning = cut.FindAll(".banner-warn").Should().ContainSingle().Subject;
        warning.TextContent.Should().Contain("Dealer margin is 5.7%, below your 6% floor in Settings. You can still save.");
        cut.Markup.Should().Contain("342 pcs");
        cut.Markup.Should().Contain("= 4 boxes + 54 pcs");
    }

    [Fact]
    public void ProductEdit_ServerConflict_ShowsMessageNextToBarcode()
    {
        Catalog.CreateProductAsync(default!, default).ReturnsForAnyArgs(ApiResult<ProductDto>.Fail(ApiStatus.Conflict,
            new Problem("Conflict", "Barcode 4800016644290 is already used by another product.", new Dictionary<string, string[]>())));
        var cut = Render<ProductEdit>();
        cut.WaitForAssertion(() => cut.Find("#barcode"));

        cut.FindAll("input.input").First().Change("Pancit");
        cut.FindAll("input.input.mono").First().Change("NDL-0060");
        cut.Find("#barcode").Change("4800016644290");
        cut.FindAll("input.price")[1].Change("16");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => cut.FindAll(".validation-message").Select(m => m.TextContent)
            .Should().Contain("Barcode 4800016644290 is already used by another product."));
    }

    [Fact]
    public void ProductForm_FourDecimalCost_ShowsCentsAndSavesValueUnchanged()
    {
        var product = new ProductDto(Guid.NewGuid(), "Pancit Canton Original 60g", "NDL-0060", "4800016644290", null, "pc",
            13.2000m, 16.0000m, 144, 288, true, true, false, false, true, 342, [], []);

        var form = ProductForm.From(product);
        var precise = ProductForm.From(product with { CostPrice = 13.2417m });

        form.CostPrice.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be("13.20");
        form.RetailPrice.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be("16.00");
        form.ToRequest(isNew: false).CostPrice.Should().Be(13.2m);
        precise.CostPrice.ToString(System.Globalization.CultureInfo.InvariantCulture).Should().Be("13.2417");
        precise.ToRequest(isNew: false).CostPrice.Should().Be(13.2417m, "an untouched weighted-average cost is saved back unchanged");
    }
}
