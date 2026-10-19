using Bunit;
using Contracts.Auth;
using Contracts.Common;
using Contracts.Sales;
using FluentAssertions;
using NSubstitute;
using UI.Features.Sales;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class RefundDialogTests : PosTestContext
{
    private static readonly Guid ManagerId = Guid.NewGuid();

    public RefundDialogTests()
    {
        SignInAtCounter();
        Approvals.GetApproversAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterUserDto>>.Success(
            [new CounterUserDto(ManagerId, "Liza M.", "LM", UserRole.Manager)]));
        Sales.CreateRefundAsync(default!, default).ReturnsForAnyArgs(ApiResult<RefundDto>.Success(Phase3Data.Refund()));
    }

    [Fact]
    public void RefundDialog_TwoSardinesAtWholesale_ShowsLiveAmount51AndTierNote()
    {
        var cut = RenderDialog(Phase3Data.DesignSale(), PermissionMode.Pin);

        cut.Find("[data-testid=refund-amount]").TextContent.Should().Be("₱0.00");
        Plus(cut, "Sardines in Tomato Sauce 155g").Click();
        Plus(cut, "Sardines in Tomato Sauce 155g").Click();

        cut.Find("[data-testid=refund-amount]").TextContent.Should().Be("₱51.00");
        cut.Markup.Should().Contain("Refund uses the tier price paid (Wholesale 1), not today's retail price. Drawer opens after approval.");
        cut.Markup.Should().Contain("2 of 24 cans · ₱25.50 each (Wholesale 1)");
        cut.Find(".eyebrow").TextContent.Should().Be("Refund · needs manager PIN");
        cut.Find(".title").TextContent.Should().Be("Refund from SI 00000402");
    }

    [Fact]
    public void RefundDialog_QtyStepper_StopsAtWhatIsLeftToRefund()
    {
        // 24 sold, 22 already refunded: only 2 can still go back.
        var cut = RenderDialog(Phase3Data.DesignSale(sardinesRefunded: 22), PermissionMode.Allowed);
        var minus = cut.Find("button[aria-label='Refund fewer Sardines in Tomato Sauce 155g']");
        minus.HasAttribute("disabled").Should().BeTrue();

        for (var i = 0; i < 4; i++)
        {
            Plus(cut, "Sardines in Tomato Sauce 155g").Click();
        }

        Qty(cut, "Sardines in Tomato Sauce 155g").GetAttribute("value").Should().Be("2");
        Plus(cut, "Sardines in Tomato Sauce 155g").HasAttribute("disabled").Should().BeTrue();
        cut.Find("[data-testid=refund-amount]").TextContent.Should().Be("₱51.00");

        Qty(cut, "Sardines in Tomato Sauce 155g").Change("9");
        Qty(cut, "Sardines in Tomato Sauce 155g").GetAttribute("value").Should().Be("2");
    }

    [Fact]
    public void RefundDialog_FullyRefundedLine_HasNoStepper()
    {
        var cut = RenderDialog(Phase3Data.DesignSale(sardinesRefunded: 24), PermissionMode.Allowed);

        cut.FindAll("button[aria-label='Refund more Sardines in Tomato Sauce 155g']").Should().BeEmpty();
        cut.Find(".line.done").TextContent.Should().Contain("Refunded");
    }

    [Fact]
    public void RefundDialog_MethodNotUsedOnSale_IsDisabled()
    {
        var detail = Phase3Data.DesignSale(
        [
            new MethodBalanceDto(PaymentMethod.Cash, 1212m, 0m),
            new MethodBalanceDto(PaymentMethod.GCash, 100m, 60m),
        ]);
        var cut = RenderDialog(detail, PermissionMode.Allowed);

        Plus(cut, "Sardines in Tomato Sauce 155g").Click();
        Method(cut, "Cash").HasAttribute("disabled").Should().BeFalse();
        Method(cut, "Maya").HasAttribute("disabled").Should().BeTrue();
        Method(cut, "Card").HasAttribute("disabled").Should().BeTrue();

        // ₱25.50 fits in the ₱40.00 GCash has left; ₱51.00 doesn't.
        Method(cut, "GCash").HasAttribute("disabled").Should().BeFalse();
        Plus(cut, "Sardines in Tomato Sauce 155g").Click();
        Method(cut, "GCash").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void RefundDialog_GCashRefund_NeedsThirteenDigitReference()
    {
        var detail = Phase3Data.DesignSale([new MethodBalanceDto(PaymentMethod.GCash, 1312m, 0m)]);
        var cut = RenderDialog(detail, PermissionMode.Allowed);
        Plus(cut, "Sardines in Tomato Sauce 155g").Click();
        Method(cut, "GCash").Click();

        cut.Find("button.submit").Click();
        cut.Find(".field-error").TextContent.Should().Be("Enter the 13-digit reference number.");
        Sales.DidNotReceiveWithAnyArgs().CreateRefundAsync(default!, default);

        cut.Find("input[maxlength='40']").Input("1234567890123");
        cut.Find("button.submit").Click();
        Sales.Received(1).CreateRefundAsync(Arg.Is<CreateRefundRequest>(r => r.Method == PaymentMethod.GCash && r.ReferenceNo == "1234567890123"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void RefundDialog_CashierPin_ApprovalBoundToSaleAndAmount()
    {
        Approvals.ApproveAsync(default!, default).ReturnsForAnyArgs(ApiResult<ApprovalResponse>.Success(new ApprovalResponse("tok-r", DateTime.UtcNow.AddMinutes(2), "Liza M.")));
        RefundDto? done = null;
        var cut = RenderDialog(Phase3Data.DesignSale(), PermissionMode.Pin, r => done = r);
        Plus(cut, "Sardines in Tomato Sauce 155g").Click();
        Plus(cut, "Sardines in Tomato Sauce 155g").Click();

        cut.Find("button.submit").TextContent.Should().Contain("Approve refund");
        cut.Find("button.submit").Click();

        cut.WaitForAssertion(() => cut.Find(".pin-dots"));
        foreach (var digit in "2222")
        {
            cut.FindAll(".keypad button").Single(b => b.GetAttribute("aria-label") == digit.ToString()).Click();
        }

        cut.Find("button.approve").Click();

        cut.WaitForAssertion(() => done.Should().NotBeNull());
        Approvals.Received(1).ApproveAsync(Arg.Is<ApprovalRequest>(a =>
            a.Action == ApprovalAction.Refund && a.Amount == 51m && a.Context == Phase3Data.SaleId.ToString() && a.ApproverId == ManagerId), Arg.Any<CancellationToken>());
        Sales.Received(1).CreateRefundAsync(Arg.Is<CreateRefundRequest>(r =>
            r.SaleId == Phase3Data.SaleId && r.ApprovalToken == "tok-r" && r.ExpectedTotal == 51m && r.Method == PaymentMethod.Cash
            && r.Reason == RefundReason.DamagedSpoiled && !r.ReturnToStock
            && r.Lines.Count == 1 && r.Lines[0].SaleLineId == Phase3Data.SardinesLine && r.Lines[0].Qty == 2), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void RefundDialog_ManagerAllowed_RefundsWithoutPinAndRestocksWrongItem()
    {
        RefundDto? done = null;
        var cut = RenderDialog(Phase3Data.DesignSale(), PermissionMode.Allowed, r => done = r);
        cut.Find("input[aria-label='Refund Pancit Canton Original 60g']").Change(true);
        cut.FindAll(".reasons button").Single(b => b.TextContent == "Wrong item").Click();

        cut.Find(".restock input").HasAttribute("checked").Should().BeTrue();
        cut.Find("[data-testid=refund-amount]").TextContent.Should().Be("₱180.00");
        cut.Find("input[aria-label='Refund Pancit Canton Original 60g']").Change(false);
        cut.Find("input[aria-label='Refund Rice, Well-milled']").Change(true);
        cut.Markup.Should().Contain("Refund uses the price the customer paid, not today's retail price.").And.NotContain("(Retail)");
        cut.Find("input[aria-label='Refund Rice, Well-milled']").Change(false);
        cut.Find("input[aria-label='Refund Pancit Canton Original 60g']").Change(true);
        cut.Find("button.submit").TextContent.Should().Contain("Refund ₱180.00");
        cut.Find("button.submit").Click();

        cut.WaitForAssertion(() => done.Should().NotBeNull());
        cut.FindAll(".pin-dots").Should().BeEmpty();
        Approvals.DidNotReceiveWithAnyArgs().ApproveAsync(default!, default);
        Sales.Received(1).CreateRefundAsync(Arg.Is<CreateRefundRequest>(r =>
            r.ApprovalToken == null && r.ExpectedTotal == 180m && r.ReturnToStock && r.Reason == RefundReason.WrongItem
            && r.Lines.Single().Qty == 12), Arg.Any<CancellationToken>());
    }

    private IRenderedComponent<RefundDialog> RenderDialog(SaleDetailDto detail, PermissionMode mode, Action<RefundDto>? onRefunded = null) =>
        Render<RefundDialog>(p => p
            .Add(x => x.Detail, detail)
            .Add(x => x.Mode, mode)
            .Add(x => x.OnRefunded, onRefunded ?? (_ => { })));

    private static AngleSharp.Dom.IElement Plus(IRenderedComponent<RefundDialog> cut, string name) =>
        cut.Find($"button[aria-label='Refund more {name}']");

    private static AngleSharp.Dom.IElement Qty(IRenderedComponent<RefundDialog> cut, string name) =>
        cut.Find($"input[aria-label='Quantity of {name} to refund']");

    private static AngleSharp.Dom.IElement Method(IRenderedComponent<RefundDialog> cut, string name) =>
        cut.FindAll(".methods button").Single(b => b.TextContent == name);
}
