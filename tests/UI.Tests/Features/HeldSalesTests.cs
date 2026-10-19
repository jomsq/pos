using Bunit;
using Contracts.Common;
using Contracts.Sales;
using FluentAssertions;
using NSubstitute;
using UI.Features.Checkout;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class HeldSalesTests : PosTestContext
{
    private static readonly HeldSaleDto Held = new(
        Guid.NewGuid(), "H-001", CustomerType.Retail, null, null, "For Nanay", 1, 32m,
        new DateTime(2026, 10, 19, 1, 0, 0, DateTimeKind.Utc), "Ana R.",
        [new HeldLineDto(TestData.Pancit.Id, 2, null)]);

    [Fact]
    public void HeldSalesDialog_OfflineCapable_ListsHeldFromLocalStore()
    {
        MakeOfflineCapable();
        OfflineSales.GetHeldSalesAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<HeldSaleDto>>([Held]));

        var cut = Render<HeldSalesDialog>(p => p.Add(x => x.CartIsEmpty, true));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("H-001").And.Contain("For Nanay"));
        Sales.DidNotReceiveWithAnyArgs().GetHeldAsync(default);
    }

    [Fact]
    public void HeldSalesDialog_NotOfflineCapable_UsesOnlineClient()
    {
        Sales.GetHeldAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<HeldSaleDto>>.Success([Held]));

        var cut = Render<HeldSalesDialog>(p => p.Add(x => x.CartIsEmpty, true));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("H-001"));
        Sales.ReceivedWithAnyArgs(1).GetHeldAsync(default);
        OfflineSales.DidNotReceiveWithAnyArgs().GetHeldSalesAsync(default);
    }

    [Fact]
    public void Checkout_ResumeOffline_RebuildsCartFromCacheAndDeletesHeld()
    {
        SignInAtCounter();
        MakeOfflineCapable();
        OfflineSales.GetHeldSalesAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<HeldSaleDto>>([Held]));
        OfflineCatalog.GetProductAsync(TestData.Pancit.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Contracts.Catalog.CounterProductDto?>(TestData.Pancit));

        var cut = Render<Checkout>();
        cut.WaitForState(() => cut.FindAll("button").Any(b => b.TextContent.Contains("Resume held")));
        cut.FindAll("button").Single(b => b.TextContent.Contains("Resume held")).Click();

        cut.WaitForAssertion(() => cut.Find("button.btn-dark").TextContent.Should().Contain("Resume"));
        cut.FindAll("button.btn-dark").Single(b => b.TextContent.Contains("Resume")).Click();

        cut.WaitForAssertion(() =>
        {
            Cart.Lines.Should().ContainSingle(l => l.Product.Id == TestData.Pancit.Id && l.Qty == 2);
            OfflineSales.Received(1).DeleteHeldSaleAsync(Held.Id, Arg.Any<CancellationToken>());
            Sales.DidNotReceiveWithAnyArgs().DeleteHeldAsync(default, default);
        });
    }
}
