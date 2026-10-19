using System.Net;
using System.Net.Http.Json;
using System.Text;
using Api.Tests.Infrastructure;
using Application.Common;
using Contracts.Catalog;
using Contracts.Reports;
using FluentAssertions;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class ReportTests(PosApiFactory factory)
{
    private static DateOnly Today => StoreTime.Today(TimeProvider.System);

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd");

    [Fact]
    public async Task SalesReport_GrossProfitUsesCostSnapshot_AndListsDailyComparisonAndCategories()
    {
        using var owner = await factory.OwnerClientAsync();
        var category = await (await owner.PostAsJsonAsync("/api/categories", new SaveCategoryRequest("P3 Cat " + Guid.NewGuid().ToString("N")[..6])))
            .ReadAsync<CategoryDto>(HttpStatusCode.Created);
        var request = InventoryData.Product(stock: 100, cost: 10m, retail: 20m) with { CategoryId = category.Id };
        var product = await owner.CreateProductAsync(request);
        var counter = await factory.OpenCounterAsync();
        var sale = await counter.Cashier.SellAtAsync(product.Id, 5, 20m);

        // A refund of 1 back to stock: net sales 80, cost 40.
        var lineId = (await counter.Cashier.SaleDetailAsync(sale.Id)).Lines.Single().SaleLineId;
        var (manager, _) = await factory.PinClientAsync(counter.Key, PosApiFactory.ManagerName, PosApiFactory.ManagerPin);
        (await manager.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 1, 20m))).StatusCode.Should().Be(HttpStatusCode.Created);

        // Changing the cost afterwards doesn't change past gross profit.
        (await owner.PutAsJsonAsync($"/api/products/{product.Id}", request with { CostPrice = 15m })).StatusCode.Should().Be(HttpStatusCode.OK);

        var url = $"/api/reports/sales?from={Day(Today)}&to={Day(Today)}&terminalId={counter.TerminalId}";
        var report = await (await owner.GetAsync(url)).ReadAsync<SalesReportDto>(HttpStatusCode.OK);

        report.NetSales.Value.Should().Be(80m);
        report.Transactions.Value.Should().Be(1);
        report.AverageBasket.Value.Should().Be(100m);
        report.GrossProfit.Value.Should().Be(40m);
        report.Margin.Should().Be(0.5m);
        report.RefundTotal.Should().Be(20m);
        report.ComparedFrom.Should().Be(Today.AddDays(-7));
        report.ComparedTo.Should().Be(Today.AddDays(-7));
        report.NetSales.Previous.Should().Be(0m);
        report.NetSales.Change.Should().BeNull();
        report.PreviousMargin.Should().BeNull();

        report.Daily.Should().HaveCount(14);
        report.Daily[0].Date.Should().Be(Today.AddDays(-13));
        report.Daily[^1].Should().Be(new DailySalesDto(Today, 80m, 1));
        report.TopSellers.Should().ContainSingle().Which.Should().Be(new TopSellerDto(product.Id, product.Name, "pc", 4m, 80m));
        report.Categories.Should().ContainSingle().Which.Should().Be(new CategoryMarginDto(category.Id, category.Name, 80m, 40m, 0.5m));
        report.Shifts.Should().ContainSingle(s => s.ShiftId == counter.Shift.Id && s.SalesCount == 1 && s.Total == 100m && s.IsOpen);

        // A two-day range compares with the two days before it.
        var range = await owner.GetFromJsonAsync<SalesReportDto>(
            $"/api/reports/sales?from={Day(Today.AddDays(-1))}&to={Day(Today)}&terminalId={counter.TerminalId}");
        range!.ComparedFrom.Should().Be(Today.AddDays(-3));
        range.ComparedTo.Should().Be(Today.AddDays(-2));
        range.NetSales.Value.Should().Be(80m);
    }

    [Fact]
    public async Task SalesReport_BadRangesAndCashier_Rejected()
    {
        using var owner = await factory.OwnerClientAsync();
        (await owner.GetAsync($"/api/reports/sales?from={Day(Today)}&to={Day(Today.AddDays(-1))}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.GetAsync($"/api/reports/sales?from={Day(Today.AddDays(-366))}&to={Day(Today)}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await owner.GetAsync($"/api/reports/sales?from={Day(Today.AddDays(-365))}&to={Day(Today)}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var counter = await factory.OpenCounterAsync();
        (await counter.Cashier.GetAsync($"/api/reports/sales?from={Day(Today)}&to={Day(Today)}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ReportCsvs_HaveBomHeaderAndAttachmentName()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 100, cost: 10m, retail: 20m) with { Name = "=cmd|' /C calc'!A0 " + Guid.NewGuid().ToString("N")[..6] });
        var counter = await factory.OpenCounterAsync();
        var sale = await counter.Cashier.SellAtAsync(product.Id, 2, 20m);

        var lines = await owner.GetAsync($"/api/reports/sales-lines.csv?from={Day(Today)}&to={Day(Today)}&terminalId={counter.TerminalId}");
        lines.StatusCode.Should().Be(HttpStatusCode.OK);
        lines.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        lines.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        lines.Content.Headers.ContentDisposition.FileName.Should().Be($"sales-lines-{Day(Today)}.csv");
        var bytes = await lines.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        var text = Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        text[0].Should().Be("si_no,date,time,terminal,cashier,customer_type,customer,product,sku,qty,unit,retail_price,unit_price,tier,line_total,discount_kind,sale_total,payment_methods");
        text.Should().HaveCount(2);
        text[1].Should().StartWith(sale.SiNo + "," + Day(Today) + ",");
        text[1].Should().Contain(",'=cmd|").And.Contain(",2,pc,20.00,20.00,,40.00,None,40.00,Cash");

        var daily = await owner.GetAsync($"/api/reports/daily.csv?from={Day(Today.AddDays(-2))}&to={Day(Today)}&terminalId={counter.TerminalId}");
        daily.Content.Headers.ContentDisposition!.FileName.Should().Be($"daily-{Day(Today.AddDays(-2))}-to-{Day(Today)}.csv");
        var rows = Encoding.UTF8.GetString((await daily.Content.ReadAsByteArrayAsync())[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        rows.Should().HaveCount(4);
        rows[0].Should().Be("date,transactions,gross,discounts,less_vat,refunds,net_sales,vatable_sales,vat,vat_exempt,zero_rated,cash,gcash,maya,card");
        rows[1].Should().Be($"{Day(Today.AddDays(-2))},0,0.00,0.00,0.00,0.00,0.00,0.00,0.00,0.00,0.00,0.00,0.00,0.00,0.00");
        rows[3].Should().StartWith($"{Day(Today)},1,40.00,0.00,0.00,0.00,40.00,");
        rows[3].Should().EndWith(",40.00,0.00,0.00,0.00");
    }
}
