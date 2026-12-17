using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Contracts.Catalog;
using Contracts.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Pricing;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class CatalogTests(PosApiFactory factory)
{
    private const string PancitBoxBarcode = "4800016644368";

    private static SaveProductRequest NewProduct(string? barcode = null) => new()
    {
        Name = "Test Product " + Guid.NewGuid().ToString("N")[..6],
        Sku = "TST-" + Guid.NewGuid().ToString("N")[..8],
        Barcode = barcode ?? Ean13.InStore(Random.Shared.NextInt64(500_000_000, 999_999_999)),
        BaseUnit = "pc",
        CostPrice = 8m,
        RetailPrice = 10m,
        OpeningStock = 50,
        Tiers = [new PriceTierDto(null, 1, "Wholesale 1", TierMode.MinQty, 12, 9.5m)],
        Units = [new ProductUnitDto(null, "box", 24, null, true)],
    };

    [Fact]
    public async Task CreateProduct_AsCashier_Forbidden()
    {
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);

        var response = await cashier.PostAsJsonAsync("/api/products", NewProduct());

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateProduct_AsOwner_CreatedWithOpeningStock()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PostAsJsonAsync("/api/products", NewProduct());

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        response.Headers.Location.Should().NotBeNull();
        var product = await response.Content.ReadFromJsonAsync<ProductDto>();
        product!.StockOnHand.Should().Be(50);
        product.Tiers.Should().ContainSingle();
        product.Units.Should().ContainSingle(u => u.QtyInBase == 24);
    }

    [Fact]
    public async Task CreateProduct_InvalidEan_BadRequest()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PostAsJsonAsync("/api/products", NewProduct(barcode: "4800016644291"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem!.Errors.Should().ContainKey("barcode");
    }

    [Fact]
    public async Task CreateProduct_MinQtyTierWithoutMinimum_BadRequest()
    {
        using var owner = await factory.OwnerClientAsync();
        var request = NewProduct() with { Tiers = [new PriceTierDto(null, 1, "Bulk", TierMode.MinQty, null, 9m)] };

        var response = await owner.PostAsJsonAsync("/api/products", request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateProduct_BarcodeUsedByAnotherProductsUnit_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PostAsJsonAsync("/api/products", NewProduct(barcode: PancitBoxBarcode));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateProduct_DuplicateSku_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PostAsJsonAsync("/api/products", NewProduct() with { Sku = "NDL-0060" });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ByBarcode_UnitBarcode_ReturnsPackSize()
    {
        using var owner = await factory.OwnerClientAsync();

        var result = await owner.GetFromJsonAsync<BarcodeLookupDto>($"/api/products/by-barcode/{PancitBoxBarcode}");

        result!.QtyInBase.Should().Be(72);
        result.UnitName.Should().Be("box");
        result.Product.Sku.Should().Be("NDL-0060");
        result.Product.Tiers.Should().HaveCount(3);
    }

    [Fact]
    public async Task CreateProduct_ScannedUpcA_StoredAsEan13AndFoundBothWays()
    {
        using var owner = await factory.OwnerClientAsync();
        var first12 = "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var ean13 = first12 + Ean13.CheckDigit(first12);
        var upcA = ean13[1..]; // what the scanner sends: 12 digits, no leading 0

        var response = await owner.PostAsJsonAsync("/api/products", NewProduct(barcode: upcA));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (await response.Content.ReadFromJsonAsync<ProductDto>())!.Barcode.Should().Be(ean13);
        (await owner.GetFromJsonAsync<BarcodeLookupDto>($"/api/products/by-barcode/{upcA}"))!.Product.Barcode.Should().Be(ean13);
        (await owner.GetFromJsonAsync<BarcodeLookupDto>($"/api/products/by-barcode/{ean13}"))!.Product.Barcode.Should().Be(ean13);
    }

    [Fact]
    public async Task ByBarcode_Unknown_NotFound()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.GetAsync("/api/products/by-barcode/0000000000000");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ListProducts_Search_FiltersBySku()
    {
        using var owner = await factory.OwnerClientAsync();

        var page = await owner.GetFromJsonAsync<PagedResult<ProductListItemDto>>("/api/products?search=can-01&page=1&pageSize=10");

        page!.Items.Should().HaveCount(2).And.OnlyContain(p => p.Sku.StartsWith("CAN-"));
        page.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task GenerateBarcode_ReturnsUnusedInStoreCode()
    {
        using var owner = await factory.OwnerClientAsync();

        var generated = await owner.GetFromJsonAsync<GeneratedBarcodeDto>("/api/products/barcodes/generate");

        generated!.Barcode.Should().StartWith("200");
        Ean13.IsValid(generated.Barcode).Should().BeTrue();
        generated.Barcode.Should().NotBe(Ean13.InStore(1));
    }
}
