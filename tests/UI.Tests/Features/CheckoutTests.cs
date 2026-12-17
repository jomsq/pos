using Bunit;
using Contracts.Catalog;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Web;
using NSubstitute;
using UI.Features.Checkout;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class CheckoutTests : PosTestContext
{
    public CheckoutTests() => SignInAtCounter();

    [Fact]
    public void Checkout_ScanSameBarcodeTwice_AddsOneLineAndMergesQty()
    {
        Catalog.ByBarcodeAsync("4800016644290", Arg.Any<CancellationToken>())
            .Returns(ApiResult<BarcodeLookupDto>.Success(new BarcodeLookupDto(TestData.Pancit, "pc", 1)));
        var cut = Render<Checkout>();

        Scan(cut, "4800016644290");
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Pancit Canton Original 60g"));
        Scan(cut, "4800016644290");

        cut.WaitForAssertion(() =>
        {
            Cart.Lines.Should().ContainSingle();
            Cart.Lines[0].Qty.Should().Be(2);
            cut.FindAll("[role=listitem]").Should().HaveCount(1);
            cut.Find(".qty-num").TextContent.Should().Be("2");
            cut.Markup.Should().Contain("Scanned");
        });
    }

    [Fact]
    public void Checkout_ScanBoxBarcode_AddsPackSizeInBaseUnits()
    {
        Catalog.ByBarcodeAsync("4800016644368", Arg.Any<CancellationToken>())
            .Returns(ApiResult<BarcodeLookupDto>.Success(new BarcodeLookupDto(TestData.Pancit, "box", 72)));
        var cut = Render<Checkout>();

        Scan(cut, "4800016644368");

        cut.WaitForAssertion(() => Cart.Lines.Single().Qty.Should().Be(72));
        cut.Find(".tier-name").TextContent.Should().Be("Per Box (72)");
    }

    [Fact]
    public void Checkout_UnknownBarcode_ShowsNotFoundOverlay()
    {
        Catalog.ByBarcodeAsync("4806502170126", Arg.Any<CancellationToken>())
            .Returns(ApiResult<BarcodeLookupDto>.Fail(ApiStatus.NotFound));
        var cut = Render<Checkout>();

        Scan(cut, "4806502170126");

        cut.WaitForAssertion(() =>
        {
            var alert = cut.Find(".not-found");
            alert.TextContent.Should().Contain("Item not found").And.Contain("4806502170126").And.Contain("Nothing was added");
            alert.TextContent.Should().Contain("Add new product").And.Contain("Search by name").And.Contain("Dismiss");
        });
        Cart.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Checkout_TierChipTapped_CyclesTierAndUpdatesPrice()
    {
        Cart.Add(TestData.Pancit, 12);
        var cut = Render<Checkout>();
        cut.WaitForAssertion(() => cut.Find(".tier-name").TextContent.Should().Be("Wholesale 1"));
        cut.Find(".unit-price").TextContent.Should().Be("₱15.00");
        cut.Find(".retail-price").TextContent.Should().Be("₱16.00");
        cut.Find(".saves").TextContent.Should().Be("Saves ₱12.00");

        cut.Find("button.tier").Click();
        cut.Find(".tier-name").TextContent.Should().Be("Retail");
        cut.Find(".unit-price").TextContent.Should().Be("₱16.00");
        cut.Find(".line-total").TextContent.Should().Be("₱192.00");
        cut.Find(".tier-src").TextContent.Should().Contain("Override");

        cut.Find("button.tier").Click();
        cut.Find(".tier-name").TextContent.Should().Be("Wholesale 1");

        cut.Find("button.tier").Click();
        cut.Find(".tier-name").TextContent.Should().Be("Per Box (72)");
        cut.Find(".unit-price").TextContent.Should().Be("₱14.25");
    }

    [Fact]
    public void Checkout_BelowNextTier_ShowsUpsellHint()
    {
        Cart.Add(TestData.Sardines, 5);
        var cut = Render<Checkout>();

        cut.WaitForAssertion(() => cut.Find(".line-hint").TextContent.Should().Be("Add 1 more for Wholesale 1 at ₱25.50"));
    }

    [Fact]
    public void Checkout_DesignCart_ShowsTotalAndSavings()
    {
        FillDesignCart();
        var cut = Render<Checkout>();

        cut.WaitForAssertion(() => cut.Find("[data-testid=total-due]").TextContent.Should().Be("₱836.00"));
        cut.Markup.Should().Contain("30 units · 6 lines");
        cut.Markup.Should().Contain("₱857.00");
        cut.Markup.Should().Contain("Customer saves ₱21.00 vs retail");
    }

    [Fact]
    public void Checkout_EmptyCart_ShowsReadyToScan()
    {
        var cut = Render<Checkout>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Ready to scan"));
        cut.Markup.Should().Contain("Scan an item or press F3 to find it by name.");
        cut.Find("button.pay").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Checkout_Offline_DisablesPayWithReconnectMessage()
    {
        Network.IsOnline.Returns(false);
        Cart.Add(TestData.Coffee, 1);
        var cut = Render<Checkout>();

        cut.WaitForAssertion(() =>
        {
            cut.Find(".offline").TextContent.Should().Contain("Offline");
            var pay = cut.Find("button.pay");
            pay.HasAttribute("disabled").Should().BeTrue();
            pay.TextContent.Should().Contain("Reconnect to complete sales");
        });
    }

    [Fact]
    public void Checkout_CashierVoidsLine_AsksForManagerPin()
    {
        Approvals.GetApproversAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<Contracts.Auth.CounterUserDto>>.Success(
            [new Contracts.Auth.CounterUserDto(Guid.NewGuid(), "Liza M.", "LM", Contracts.Common.UserRole.Manager)]));
        Cart.Add(TestData.CornedBeef, 2);
        var cut = Render<Checkout>();

        cut.WaitForAssertion(() => cut.Find("button.void").Click());

        cut.WaitForAssertion(() =>
        {
            var dialog = cut.Find("[role=dialog]");
            dialog.GetAttribute("aria-label").Should().Be("Void line · manager approval");
            dialog.TextContent.Should().Contain("Corned Beef 150g × 2").And.Contain("Removes ₱112.00").And.Contain("Manager PIN · Liza M.");
        });
        Cart.Lines.Should().ContainSingle("the line stays until a manager approves");
    }

    [Fact]
    public void Checkout_ScanUpcA_LooksUpEan13WithLeadingZero()
    {
        Catalog.ByBarcodeAsync("0769503412177", Arg.Any<CancellationToken>())
            .Returns(ApiResult<BarcodeLookupDto>.Success(new BarcodeLookupDto(TestData.Pancit, "pc", 1)));
        var cut = Render<Checkout>();

        // Pack shows "0 769503412177"; the scanner sends 12 digits.
        Scan(cut, "769503412177");

        cut.WaitForAssertion(() => Cart.Lines.Should().ContainSingle());
        _ = Catalog.Received().ByBarcodeAsync("0769503412177", Arg.Any<CancellationToken>());
    }

    private static void Scan(IRenderedComponent<Checkout> cut, string code)
    {
        var input = cut.Find("#scan");
        input.Input(code);
        input.KeyDown(new KeyboardEventArgs { Key = "Enter" });
    }
}
