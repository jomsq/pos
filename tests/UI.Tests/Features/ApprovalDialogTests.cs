using Bunit;
using Contracts.Auth;
using Contracts.Common;
using FluentAssertions;
using NSubstitute;
using UI.Components;
using UI.Platform;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class ApprovalDialogTests : PosTestContext
{
    private static readonly Guid ManagerId = Guid.NewGuid();

    public ApprovalDialogTests() =>
        Approvals.GetApproversAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterUserDto>>.Success(
            [new CounterUserDto(ManagerId, "Liza M.", "LM", UserRole.Manager)]));

    [Fact]
    public void ApprovalDialog_FewerThanFourDigits_ApproveDisabled()
    {
        var cut = RenderDialog(_ => { });

        Press(cut, "1", "2", "3");
        cut.Find("button.approve").HasAttribute("disabled").Should().BeTrue();
        cut.Find(".pin-dots").GetAttribute("aria-label").Should().Be("3 of 4 digits entered");

        Press(cut, "4");
        cut.Find("button.approve").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void ApprovalDialog_CorrectPin_ReturnsToken()
    {
        Approvals.ApproveAsync(Arg.Is<ApprovalRequest>(r => r.Pin == "2222" && r.ApproverId == ManagerId && r.Action == ApprovalAction.NoSaleDrawer), Arg.Any<CancellationToken>())
            .Returns(ApiResult<ApprovalResponse>.Success(new ApprovalResponse("tok-1", DateTime.UtcNow.AddMinutes(2), "Liza M.")));
        ApprovalOutcome? outcome = null;
        var cut = RenderDialog(o => outcome = o);

        Press(cut, "2", "2", "2", "2");
        cut.Find("button.approve").Click();

        cut.WaitForAssertion(() => outcome.Should().NotBeNull());
        outcome!.Token.Should().Be("tok-1");
    }

    [Fact]
    public void ApprovalDialog_OfflineCapable_LoadsApproversLocallyAndReturnsOfflineApproverId()
    {
        MakeOfflineCapable();
        var cashierId = Guid.NewGuid();
        OfflineApprovals.GetApproversAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<ApprovalApprover>>(
        [
            new ApprovalApprover(ManagerId, "Liza M.", UserRole.Manager),
            new ApprovalApprover(cashierId, "Owner O.", UserRole.Owner),
        ]));
        OfflineApprovals.VerifyAsync(Arg.Is<ApprovalRequest>(r => r.ApproverId == ManagerId && r.Pin == "2222"), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<string?>("Liza M."));
        ApprovalOutcome? outcome = null;
        var cut = RenderDialog(o => outcome = o);

        // The tiles come from the local store, not the online client.
        cut.FindAll(".choices .toggle-btn").Select(b => b.TextContent).Should().Contain("Liza M.").And.Contain("Owner O.");

        Press(cut, "2", "2", "2", "2");
        cut.Find("button.approve").Click();

        cut.WaitForAssertion(() =>
        {
            outcome.Should().NotBeNull();
            outcome!.OfflineApproverId.Should().Be(ManagerId);
            outcome.Token.Should().BeEmpty();
        });
        Approvals.DidNotReceiveWithAnyArgs().ApproveAsync(default!, default);
        Approvals.DidNotReceiveWithAnyArgs().GetApproversAsync(default);
    }

    [Fact]
    public void ApprovalDialog_NotOfflineCapable_UsesOnlineApprovalClient()
    {
        var cut = RenderDialog(_ => { });

        cut.WaitForAssertion(() => Approvals.ReceivedWithAnyArgs(1).GetApproversAsync(default));
        OfflineApprovals.DidNotReceiveWithAnyArgs().GetApproversAsync(default);
    }

    [Fact]
    public void ApprovalDialog_WrongPin_ShowsErrorAndClearsPin()
    {
        Approvals.ApproveAsync(default!, default).ReturnsForAnyArgs(ApiResult<ApprovalResponse>.Fail(ApiStatus.Forbidden));
        var cut = RenderDialog(_ => { });

        Press(cut, "9", "9", "9", "9");
        cut.Find("button.approve").Click();

        cut.WaitForAssertion(() => cut.Find("[role=alert]").TextContent.Should().Contain("Wrong PIN"));
        cut.Find(".pin-dots").GetAttribute("aria-label").Should().Be("0 of 4 digits entered");
    }

    private IRenderedComponent<ApprovalDialog> RenderDialog(Action<ApprovalOutcome> onApproved) =>
        Render<ApprovalDialog>(p => p
            .Add(x => x.Action, ApprovalAction.NoSaleDrawer)
            .Add(x => x.Title, "Open cash drawer")
            .Add(x => x.Subject, "No-sale drawer open")
            .Add(x => x.ApproveText, "Open drawer · Enter")
            .Add(x => x.OnApproved, onApproved));

    private static void Press(IRenderedComponent<ApprovalDialog> cut, params string[] digits)
    {
        foreach (var digit in digits)
        {
            cut.FindAll(".keypad button").Single(b => b.GetAttribute("aria-label") == digit).Click();
        }
    }
}
