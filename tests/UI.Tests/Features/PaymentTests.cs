using Bunit;
using FluentAssertions;
using UI.Features.Payment;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class PaymentTests : PosTestContext
{
    public PaymentTests()
    {
        SignInAtCounter();
        FillDesignCart();
    }

    [Fact]
    public void Payment_Cash1000_ShowsChange164AndCompleteEnabled()
    {
        var cut = Render<Payment>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=pay-total]").TextContent.Should().Be("₱836.00"));

        cut.FindAll("button.quick-btn").Single(b => b.TextContent == "₱1,000").Click();

        cut.Find("[data-testid=tendered]").TextContent.Should().Be("₱1,000.00");
        cut.Find(".change-label").TextContent.Should().Be("Change");
        cut.Find("[data-testid=change]").TextContent.Should().Be("₱164.00");
        var complete = cut.Find("button.complete");
        complete.HasAttribute("disabled").Should().BeFalse();
        complete.TextContent.Should().Contain("Complete sale");
    }

    [Fact]
    public void Payment_CashShort_ShowsStillDueAndDisabledButton()
    {
        var cut = Render<Payment>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=pay-total]"));

        cut.FindAll("button.quick-btn").Single(b => b.TextContent == "₱500").Click();

        cut.Find(".change-label").TextContent.Should().Be("Still due");
        cut.Find("[data-testid=change]").TextContent.Should().Be("₱336.00");
        var complete = cut.Find("button.complete");
        complete.TextContent.Trim().Should().Be("Not enough cash received");
        complete.HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void Payment_KeypadDigits_TypeTheAmount()
    {
        var cut = Render<Payment>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=pay-total]"));

        foreach (var key in new[] { "9", "0", "0" })
        {
            cut.FindAll(".keys button").Single(b => b.TextContent == key).Click();
        }

        cut.Find("[data-testid=tendered]").TextContent.Should().Be("₱900.00");
        cut.Find("[data-testid=change]").TextContent.Should().Be("₱64.00");
    }

    [Fact]
    public void Payment_GCashReference_MustBe13Digits()
    {
        Payment.RefValid("1029 3384 5512 0").Should().BeTrue();
        Payment.RefValid("12345").Should().BeFalse();
        Payment.RefValid("12345678901ab").Should().BeFalse();
    }
}
