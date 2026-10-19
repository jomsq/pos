using Bunit;
using Contracts.Common;
using Contracts.Inventory;
using Contracts.Settings;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using NSubstitute;
using UI.Layout;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class BackOfficeNavTests : PosTestContext
{
    [Fact]
    public void BackOfficeLayout_Owner_ShowsPhase2LinksExpiredBadgeAndReports()
    {
        SignInBackOffice();
        Inventory.GetSummaryAsync(default).ReturnsForAnyArgs(ApiResult<InventorySummaryDto>.Success(new InventorySummaryDto(284610.40m, 412, 5, 1, 2, 7)));

        var cut = RenderLayout();

        cut.WaitForAssertion(() => cut.Find("a[href=inventory]").TextContent.Should().Contain("Inventory").And.Contain("2"));
        cut.Find("a[href=inventory] [aria-label]").GetAttribute("aria-label").Should().Be("2 expired lots");
        cut.Find("a[href=labels]").TextContent.Should().Be("Barcode labels");
        cut.Find("a[href=suppliers]").TextContent.Should().Be("Suppliers + POs");
        cut.Find("a[href=reports]").TextContent.Should().Be("Reports");
    }

    [Fact]
    public void BackOfficeLayout_ManagerWithStockDenied_HidesInventoryAndSuppliers()
    {
        SignInBackOffice("Manager", "Liza M.");
        SetPermissions(new PermissionDto(UserRole.Manager, PermissionKey.ManageStock, PermissionMode.Denied));

        var cut = RenderLayout();

        cut.WaitForAssertion(() => cut.Find("a[href=labels]"));
        cut.FindAll("a[href=inventory]").Should().BeEmpty();
        cut.FindAll("a[href=suppliers]").Should().BeEmpty();
        Inventory.DidNotReceiveWithAnyArgs().GetSummaryAsync(default);
    }

    [Fact]
    public void BackOfficeLayout_ManagerWithReportsDenied_HidesReports()
    {
        SignInBackOffice("Manager", "Liza M.");
        SetPermissions(new PermissionDto(UserRole.Manager, PermissionKey.ViewReports, PermissionMode.Denied));

        var cut = RenderLayout();

        cut.WaitForAssertion(() => cut.Find("a[href=labels]"));
        cut.FindAll("a[href=reports]").Should().BeEmpty();
    }

    [Fact]
    public void BackOfficeLayout_NoExpiredLots_ShowsNoBadge()
    {
        SignInBackOffice();

        var cut = RenderLayout();

        cut.WaitForAssertion(() => cut.Find("a[href=inventory]").TextContent.Trim().Should().Be("Inventory"));
    }

    private IRenderedComponent<BackOfficeLayout> RenderLayout() =>
        Render<BackOfficeLayout>(p => p.Add(x => x.Body, (RenderFragment)(b => b.AddContent(0, "page"))));
}
