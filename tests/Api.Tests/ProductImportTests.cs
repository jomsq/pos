using System.Net;
using System.Net.Http.Json;
using System.Text;
using Api.Tests.Infrastructure;
using Contracts.Catalog;
using Contracts.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class ProductImportTests(PosApiFactory factory)
{
    private const string Header = "sku,name,retail_price,category,tier1_name,tier1_min_qty,tier1_price";

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task Export_ThenPreview_EveryRowUnchanged()
    {
        using var owner = await factory.OwnerClientAsync();
        await owner.CreateProductAsync(InventoryData.Product(stock: 5, cost: 13.2083m, retail: 16m) with
        {
            Name = "-Leading dash " + Tag(),
            Tiers = [new PriceTierDto(null, 2, "Wholesale 1", TierMode.MinQty, 12, 15m), new PriceTierDto(null, 4, "Dealer", TierMode.Manual, null, 14m)],
            Units = [new ProductUnitDto(null, "box", 72, null, true)],
        });

        var export = await owner.GetAsync("/api/products/export");
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        export.Content.Headers.ContentDisposition!.FileName.Should().StartWith("products-").And.EndWith(".csv");
        var bytes = await export.Content.ReadAsByteArrayAsync();

        var preview = await (await owner.PostAsync("/api/products/import/preview", Phase3Data.CsvUpload(bytes)))
            .ReadAsync<ImportPreviewDto>(HttpStatusCode.OK);

        preview.FileErrors.Should().BeEmpty();
        preview.RowCount.Should().Be(await factory.WithDbAsync(db => db.Products.CountAsync()));
        preview.Rows.Where(r => r.Action != ImportAction.Unchanged)
            .Should().BeEmpty(string.Join("\n", preview.Rows.Where(r => r.Action != ImportAction.Unchanged)
                .Select(r => $"{r.LineNo} {r.Sku} {r.Action}: {string.Join("; ", r.Errors.Concat(r.Changes))}")));
        preview.NewCategories.Should().BeEmpty();
    }

    [Fact]
    public async Task Preview_EditedPrice_IsUpdateWithChangeText()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 0, cost: 10m, retail: 16m));

        var csv = $"sku,retail_price,opening_stock\r\n{product.Sku},₱17.00,5\r\n";
        var preview = await (await owner.PostAsync("/api/products/import/preview", Phase3Data.CsvUpload(csv)))
            .ReadAsync<ImportPreviewDto>(HttpStatusCode.OK);

        preview.FileErrors.Should().ContainSingle(e => e.Contains("\"name\""));

        csv = $"sku,name,retail_price,opening_stock\r\n{product.Sku},,₱17.00,5\r\n";
        preview = await (await owner.PostAsync("/api/products/import/preview", Phase3Data.CsvUpload(csv)))
            .ReadAsync<ImportPreviewDto>(HttpStatusCode.OK);
        var row = preview.Rows.Should().ContainSingle().Subject;
        row.Action.Should().Be(ImportAction.Update);
        row.LineNo.Should().Be(2);
        row.Name.Should().Be(product.Name);
        row.Changes.Should().Equal("retail_price 16.00 → 17.00", "opening stock ignored for existing products");
        preview.UpdateCount.Should().Be(1);

        var result = await (await owner.PostAsync("/api/products/import", Phase3Data.CsvUpload(csv))).ReadAsync<ImportResultDto>(HttpStatusCode.OK);
        result.Updated.Should().Be(1);
        var saved = await owner.GetProductAsync(product.Id);
        saved.RetailPrice.Should().Be(17m);
        saved.Name.Should().Be(product.Name);
        saved.StockOnHand.Should().Be(0);
    }

    [Fact]
    public async Task Import_RowError_BadRequestKeyedByLineAndNothingSaved()
    {
        using var owner = await factory.OwnerClientAsync();
        var tag = Tag();
        var category = "P3 New Cat " + tag;
        var csv = new StringBuilder(Header + ",unit1_name,unit1_qty,opening_stock\r\n")
            .Append($"IMP-{tag}-1,Imported {tag},20.00,{category},Wholesale 1,12,18.50,box,24,10\r\n")
            .Append($"IMP-{tag}-2,Broken {tag},abc,{category},,,,,,\r\n")
            .ToString();

        var preview = await (await owner.PostAsync("/api/products/import/preview", Phase3Data.CsvUpload(csv)))
            .ReadAsync<ImportPreviewDto>(HttpStatusCode.OK);
        preview.CreateCount.Should().Be(1);
        preview.ErrorCount.Should().Be(1);
        preview.Rows[1].Errors.Should().ContainSingle(e => e.StartsWith("retail_price"));
        preview.NewCategories.Should().Equal(category);

        var failed = await owner.PostAsync("/api/products/import", Phase3Data.CsvUpload(csv));
        var problem = await failed.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest);
        problem.Errors.Should().ContainKey("line 3");
        (await factory.WithDbAsync(db => db.Products.AnyAsync(p => p.Sku.StartsWith("IMP-" + tag)))).Should().BeFalse();
        (await factory.WithDbAsync(db => db.Categories.AnyAsync(c => c.Name == category))).Should().BeFalse();

        // Without the bad row everything is created, with the new category, tiers, unit and opening stock.
        var good = string.Join("\r\n", csv.Split("\r\n").Take(2)) + "\r\n";
        var result = await (await owner.PostAsync("/api/products/import", Phase3Data.CsvUpload(good))).ReadAsync<ImportResultDto>(HttpStatusCode.OK);
        result.Created.Should().Be(1);
        result.CreatedCategories.Should().Equal(category);

        var page = await owner.GetFromJsonAsync<PagedResult<ProductListItemDto>>($"/api/products?search=IMP-{tag}-1");
        var created = await owner.GetProductAsync(page!.Items.Single().Id);
        created.Tiers.Should().ContainSingle(t => t.Name == "Wholesale 1" && t.MinQty == 12 && t.Price == 18.50m && t.Mode == TierMode.MinQty);
        created.Units.Should().ContainSingle(u => u.Name == "box" && u.QtyInBase == 24 && u.Sellable);
        created.StockOnHand.Should().Be(10);
        created.ScPwdEligible.Should().BeTrue();
        created.IsActive.Should().BeTrue();
        page.Items.Single().CategoryName.Should().Be(category);
    }

    [Fact]
    public async Task Preview_DuplicatesUnknownSupplierAndTakenBarcode_AreRowErrors()
    {
        using var owner = await factory.OwnerClientAsync();
        var existing = await owner.GetFromJsonAsync<PagedResult<ProductListItemDto>>("/api/products?search=NDL-0060");
        var takenBarcode = existing!.Items.Single().Barcode;
        var tag = Tag();
        var csv = $"sku,name,retail_price,barcode,preferred_supplier\r\n"
                  + $"DUP-{tag},A,1,,\r\n"
                  + $"DUP-{tag},B,1,,\r\n"
                  + $"NEW-{tag},C,1,{takenBarcode},\r\n"
                  + $"SUP-{tag},D,1,,Nobody {tag}\r\n";

        var preview = await (await owner.PostAsync("/api/products/import/preview", Phase3Data.CsvUpload(csv)))
            .ReadAsync<ImportPreviewDto>(HttpStatusCode.OK);

        preview.ErrorCount.Should().Be(4);
        preview.Rows[0].Errors.Should().ContainSingle(e => e.Contains("more than once"));
        preview.Rows[1].Errors.Should().ContainSingle(e => e.Contains("more than once"));
        preview.Rows[2].Errors.Should().ContainSingle(e => e.Contains("already used"));
        preview.Rows[3].Errors.Should().ContainSingle(e => e.StartsWith("preferred_supplier"));
    }

    [Fact]
    public async Task Preview_UnknownColumnOrNoFile_Rejected()
    {
        using var owner = await factory.OwnerClientAsync();

        var preview = await (await owner.PostAsync("/api/products/import/preview", Phase3Data.CsvUpload("sku,name,retail_price,colour\r\n")))
            .ReadAsync<ImportPreviewDto>(HttpStatusCode.OK);
        preview.FileErrors.Should().ContainSingle(e => e.Contains("colour"));

        var noFile = await owner.PostAsync("/api/products/import/preview", new MultipartFormDataContent { { new StringContent("x"), "other" } });
        noFile.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var counter = await factory.OpenCounterAsync();
        (await counter.Cashier.PostAsync("/api/products/import/preview", Phase3Data.CsvUpload("sku,name,retail_price\r\n")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Template_HasHeaderAndTwoExamples()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.GetAsync("/api/products/import/template");

        response.Content.Headers.ContentDisposition!.FileName.Should().Be("products-template.csv");
        var text = Encoding.UTF8.GetString((await response.Content.ReadAsByteArrayAsync())[3..]);
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(3);
        lines[0].Should().StartWith("sku,name,barcode,category,base_unit,cost_price,retail_price").And.EndWith("unit3_sellable");
    }

    [Fact]
    public async Task Suggest_SimilarName_FindsTheProduct()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 10, cost: 13m, retail: 16m) with { Name = "Pancit Canton Chilimansi 60g" });

        var suggestions = await owner.GetFromJsonAsync<List<CounterProductDto>>("/api/products/suggest?q=chilimansi%2080g");

        suggestions.Should().NotBeEmpty().And.HaveCountLessThanOrEqualTo(3);
        suggestions!.Select(s => s.Id).Should().Contain(product.Id);
        (await owner.GetFromJsonAsync<List<CounterProductDto>>("/api/products/suggest?q=ch")).Should().BeEmpty();
        (await owner.GetFromJsonAsync<List<CounterProductDto>>("/api/products/suggest?q=zzqqxxyy")).Should().BeEmpty();
    }

    [Fact]
    public async Task Search_PercentAndUnderscore_MatchLiterally()
    {
        using var owner = await factory.OwnerClientAsync();
        var tag = Tag();
        var percent = await owner.CreateProductAsync(InventoryData.Product(stock: 1, cost: 1m, retail: 2m) with { Name = $"Juice 100% {tag}" });
        var plain = await owner.CreateProductAsync(InventoryData.Product(stock: 1, cost: 1m, retail: 2m) with { Name = $"Juice 1000 {tag}" });

        var list = await owner.GetFromJsonAsync<PagedResult<ProductListItemDto>>($"/api/products?search={Uri.EscapeDataString($"100% {tag}")}");
        list!.Items.Select(p => p.Id).Should().Equal(percent.Id);

        var lookup = await owner.GetFromJsonAsync<List<CounterProductDto>>($"/api/products/lookup?q={Uri.EscapeDataString("Juice 1_0")}");
        lookup.Should().NotContain(p => p.Id == plain.Id || p.Id == percent.Id);
    }

    [Fact]
    public async Task SaveProduct_UnknownCategory_BadRequest()
    {
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PostAsJsonAsync("/api/products", InventoryData.Product(stock: 0, cost: 1m) with { CategoryId = Guid.NewGuid() });

        (await response.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("categoryId");
    }
}
