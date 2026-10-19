using Bunit;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Reports;
using FluentAssertions;
using NSubstitute;
using UI.Features.Reports;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class ReportsTests : PosTestContext
{
    // A Thursday, like the design.
    private static readonly DateOnly Today = new(2026, 10, 15);

    public ReportsTests()
    {
        SignInBackOffice();
        Catalog.GetProductsAsync(default!, default).ReturnsForAnyArgs(ApiResult<PagedResult<ProductListItemDto>>.Success(new([], 0, 1, 5)));
    }

    [Fact]
    public void ReportsOverview_Today_ShowsKpisWithDeltasAgainstLastThursday()
    {
        Reports.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<SalesReportDto>.Success(Phase3Data.Report(Today)));

        var cut = Render<ReportsOverview>(p => p.Add(x => x.Today, Today));

        cut.WaitForAssertion(() => cut.Find("[data-testid=kpi-sales] .kpi-value").TextContent.Should().Be("₱24,812.00"));
        cut.Find("[data-testid=kpi-sales] .kpi-label").TextContent.Should().Be("Sales today");
        cut.Find("[data-testid=kpi-sales] .kpi-delta").TextContent.Should().Be("+19% vs last Thursday");
        cut.Find("[data-testid=kpi-tx] .kpi-delta").TextContent.Should().Be("+11% vs last Thursday");
        cut.Find("[data-testid=kpi-basket] .kpi-delta").TextContent.Should().Be("+7% vs last Thursday");
        var gp = cut.Find("[data-testid=kpi-gp] .kpi-delta");
        gp.TextContent.Should().Be("18.0% margin · down 0.6 pts");
        gp.ClassList.Should().Contain("down");
        cut.Find("[data-testid=report-sub]").TextContent.Should().StartWith("Today, Thu Oct 15");
        Reports.Received().GetSalesAsync(Arg.Is<ReportQuery>(q => q.From == Today && q.To == Today && q.TerminalId == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ReportsOverview_DailyChart_Has14BarsTodayHighlightedAndATableView()
    {
        Reports.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<SalesReportDto>.Success(Phase3Data.Report(Today)));

        var cut = Render<ReportsOverview>(p => p.Add(x => x.Today, Today));

        cut.WaitForAssertion(() => cut.FindAll("path.bar").Should().HaveCount(14));
        var today = cut.FindAll("path.bar.today").Should().ContainSingle().Subject;
        today.GetAttribute("data-date").Should().Be("2026-10-15");

        // Direct labels only on today and the highest day (₱25.6k on Oct 14).
        cut.FindAll("text.value").Select(t => t.TextContent).Should().BeEquivalentTo(["₱25.6k", "₱24.8k"]);
        cut.FindAll("rect.hit").Should().HaveCount(14);
        cut.FindAll("rect.hit")[^1].GetAttribute("aria-label").Should().Be("Thu, Oct 15: ₱24,812.00 net sales, 248 transactions");

        var table = cut.Find("[data-testid=daily-table]");
        table.ClassList.Should().Contain("sr-only");
        table.QuerySelectorAll("tbody tr").Length.Should().Be(14);
        cut.FindAll("button").Single(b => b.TextContent == "Show as table").Click();
        cut.Find("[data-testid=daily-table]").ClassList.Should().NotContain("sr-only");
    }

    [Fact]
    public void ReportsOverview_BarHover_ShowsTooltipWithDateSalesAndTransactions()
    {
        Reports.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<SalesReportDto>.Success(Phase3Data.Report(Today)));
        var cut = Render<ReportsOverview>(p => p.Add(x => x.Today, Today));
        cut.WaitForAssertion(() => cut.FindAll("rect.hit").Should().HaveCount(14));

        cut.FindAll("rect.hit")[12].MouseEnter();

        var tip = cut.Find(".tooltip");
        tip.TextContent.Should().Contain("Wed, Oct 14").And.Contain("₱25,600.00").And.Contain("256 transactions");
    }

    [Fact]
    public void ReportsOverview_NoSalesToday_ShowsEmptyStateAndSeeYesterday()
    {
        Reports.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<SalesReportDto>.Success(Phase3Data.Report(Today, empty: true)));

        var cut = Render<ReportsOverview>(p => p.Add(x => x.Today, Today));

        cut.WaitForAssertion(() => cut.Find("#h-empty").TextContent.Should().Be("No sales yet today"));
        cut.FindAll("path.bar").Should().BeEmpty();
        cut.FindAll(".kpi").Should().BeEmpty();

        cut.Find("button.see-yesterday").Click();

        Reports.Received().GetSalesAsync(Arg.Is<ReportQuery>(q => q.From == Today.AddDays(-1) && q.To == Today.AddDays(-1)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ReportsOverview_ThinCategory_IsMarkedBelowTenPercent()
    {
        Reports.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<SalesReportDto>.Success(Phase3Data.Report(Today)));

        var cut = Render<ReportsOverview>(p => p.Add(x => x.Today, Today));

        cut.WaitForAssertion(() => cut.FindAll(".margin").Should().HaveCount(2));
        cut.FindAll(".margin.thin").Should().ContainSingle().Which.TextContent.Should().Contain("Beverages").And.Contain("9.1%");
        cut.Markup.Should().Contain("Beverages run below 10% margin.");
        cut.Markup.Should().Contain("204 sales · ₱35.00 short".Replace("₱35.00", "−₱35.00"));
    }

    [Fact]
    public void ReportsOverview_ExportDailySummary_SavesCsv()
    {
        Reports.GetSalesAsync(default!, default).ReturnsForAnyArgs(ApiResult<SalesReportDto>.Success(Phase3Data.Report(Today)));
        var bytes = "date,transactions\n"u8.ToArray();
        Reports.DownloadDailyAsync(default!, default).ReturnsForAnyArgs(ApiResult<FileDownload>.Success(new FileDownload("daily-2026-10-15.csv", "text/csv", bytes)));
        var cut = Render<ReportsOverview>(p => p.Add(x => x.Today, Today));
        cut.WaitForAssertion(() => cut.Find("[data-testid=kpi-sales]"));

        cut.Find("button.export-btn").Click();
        cut.FindAll("[role=menuitem]").Single(b => b.TextContent.Contains("Daily summary")).Click();

        cut.WaitForAssertion(() => Files.Received(1).SaveAsync("daily-2026-10-15.csv", "text/csv", bytes, Arg.Any<CancellationToken>()));
        cut.Find("[role=status]").TextContent.Should().Contain("daily-2026-10-15.csv downloaded.");
    }
}
