using Bunit;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Settings;
using Contracts.Sync;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Components;
using UI.Features.Checkout;
using UI.Features.Payment;
using UI.Platform;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class OfflineSellingTests : PosTestContext
{
    private static SyncState State(int pending = 0, DateTime? lastSync = null,
        IReadOnlyList<PriceChangeDto>? priceChanges = null, SyncPhase phase = SyncPhase.Idle) =>
        new(phase, pending, lastSync, true, [], priceChanges ?? []);

    [Fact]
    public void OfflineStatus_Capable_ShowsKeepSellingBannerWithPendingAndLastSync()
    {
        MakeOfflineCapable(State(pending: 14, lastSync: new DateTime(2026, 10, 19, 1, 12, 0, DateTimeKind.Utc)));
        Network.IsOnline.Returns(false);

        var cut = Render<OfflineStatus>();

        cut.Markup.Should().Contain("14 sales saved on this computer");
        cut.Find(".sync-offline").TextContent.Should().Contain("Last sync");
    }

    [Fact]
    public void OfflineStatus_NotCapable_RendersNothing()
    {
        Network.IsOnline.Returns(false);

        var cut = Render<OfflineStatus>();

        cut.Markup.Trim().Should().BeEmpty();
    }

    [Fact]
    public void OfflineStatus_ViewPending_ListsQueuedOpsFromGetPending()
    {
        MakeOfflineCapable(State(pending: 2));
        Sync.GetPendingAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<PendingOp>>(
        [
            new PendingOp(Guid.NewGuid(), 1, SyncOpKind.Sale, "Sale 00000418", 836m, DateTime.UtcNow),
            new PendingOp(Guid.NewGuid(), 2, SyncOpKind.Sale, "Sale 00000419", 120m, DateTime.UtcNow),
        ]));

        var cut = Render<OfflineStatus>();
        cut.FindAll("button").Single(b => b.TextContent.Contains("View pending")).Click();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[role=listitem]").Should().HaveCount(2);
            cut.Markup.Should().Contain("Sale 00000418");
        });
    }

    [Fact]
    public void OfflineStatus_PriceChanges_RenderNoticeAndAcknowledge()
    {
        var changes = new List<PriceChangeDto>
        {
            new(Guid.NewGuid(), "Softdrink 1.5L", "Retail", 75m, 78m),
            new(Guid.NewGuid(), "Eggs, Large", "Per Tray", 8.50m, 8.75m),
        };
        MakeOfflineCapable(State(priceChanges: changes));

        var cut = Render<OfflineStatus>();

        cut.Find(".sync-prices").TextContent.Should().Contain("2 prices changed while this counter was offline");
        cut.FindAll("button").Single(b => b.TextContent.Contains("print new shelf labels")).Click();

        Sync.Received(1).AcknowledgePriceChanges();
    }

    [Fact]
    public void NetworkChip_OnlineCapable_ShowsSynced()
    {
        MakeOfflineCapable(State());
        Network.IsOnline.Returns(true);
        StubNetworkHardware();

        var cut = Render<StatusFooter>();

        cut.Find("footer").TextContent.Should().Contain("Online").And.Contain("synced");
    }

    [Fact]
    public void NetworkChip_OfflineCapable_ShowsSalesWaitingToSync()
    {
        MakeOfflineCapable(State(pending: 14));
        Network.IsOnline.Returns(false);
        StubNetworkHardware();

        var cut = Render<StatusFooter>();

        cut.Find("footer").TextContent.Should().Contain("Offline").And.Contain("14 sales waiting to sync");
    }

    [Fact]
    public void CounterMenu_Offline_DisablesRefundAndBackOfficeWithNeedsInternet()
    {
        var cut = Render<CounterMenu>(ps => ps
            .Add(p => p.CartIsEmpty, true)
            .Add(p => p.CanViewSales, true)
            .Add(p => p.CanUseBackOffice, true)
            .Add(p => p.Online, false));

        var sales = cut.FindAll("button.item").Single(b => b.TextContent.Contains("Sales"));
        var backOffice = cut.FindAll("button.item").Single(b => b.TextContent.Contains("Back office") || b.TextContent.Contains("Back Office"));

        sales.HasAttribute("disabled").Should().BeTrue();
        sales.TextContent.Should().Contain("Needs the server");
        backOffice.HasAttribute("disabled").Should().BeTrue();
        backOffice.TextContent.Should().Contain("Needs the server");
    }

    [Fact]
    public void Checkout_Offline_DisablesEServicesEntryPoint()
    {
        SignInAtCounter();
        SetPermissions(new PermissionDto(UserRole.Cashier, PermissionKey.EServices, PermissionMode.Allowed));
        Network.IsOnline.Returns(false);

        var cut = Render<Checkout>();

        cut.WaitForAssertion(() =>
        {
            var button = cut.Find("button.eservices-btn");
            button.HasAttribute("disabled").Should().BeTrue();
            button.TextContent.Should().Contain("Needs the server");
        });
    }

    [Fact]
    public void Payment_OfflineCapable_RecordsSaleLocallyAndNavigatesToReceipt()
    {
        SignInAtCounter();
        var receipt = TestData.DesignReceipt();
        MakeOfflineCapable(State());
        OfflineSales.RecordSaleAsync(Arg.Any<CreateSaleRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(receipt));
        FillDesignCart();

        var cut = Render<Payment>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=pay-total]"));
        cut.FindAll("button.quick-btn").Single(b => b.TextContent == "₱1,000").Click();
        cut.Find("button.complete").Click();

        cut.WaitForAssertion(() =>
        {
            OfflineSales.Received(1).RecordSaleAsync(Arg.Any<CreateSaleRequest>(), Arg.Any<CancellationToken>());
            Sales.DidNotReceiveWithAnyArgs().CreateAsync(default!, default);
            Services.GetRequiredService<NavigationManager>().Uri.Should().Contain("/counter/receipt/" + receipt.Id);
        });
    }

    [Fact]
    public void Payment_NotOfflineCapable_UsesOnlineCreateAsync()
    {
        SignInAtCounter();
        FillDesignCart();
        var receipt = TestData.DesignReceipt();
        Sales.CreateAsync(Arg.Any<CreateSaleRequest>(), Arg.Any<CancellationToken>())
            .Returns(ApiResult<ReceiptDto>.Success(receipt));

        var cut = Render<Payment>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=pay-total]"));
        cut.FindAll("button.quick-btn").Single(b => b.TextContent == "₱1,000").Click();
        cut.Find("button.complete").Click();

        cut.WaitForAssertion(() =>
            Sales.Received(1).CreateAsync(Arg.Any<CreateSaleRequest>(), Arg.Any<CancellationToken>()));
    }

    private void StubNetworkHardware()
    {
        var hardware = Substitute.For<IHardwareStatus>();
        hardware.GetAsync(default!, default).ReturnsForAnyArgs(
            Task.FromResult<IReadOnlyList<HardwareItem>>([new HardwareItem(HardwareKind.Network, HardwareState.Online)]));
        Services.AddSingleton(hardware);
    }
}
