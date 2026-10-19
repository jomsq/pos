using Bunit;
using Contracts.Auth;
using Contracts.Common;
using Contracts.Settings;
using Contracts.Shifts;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Features.Shifts;
using UI.Platform;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class PaidOutAndZTests : PosTestContext
{
    private static readonly Guid ManagerId = Guid.NewGuid();

    public PaidOutAndZTests()
    {
        SignInAtCounter();
        Approvals.GetApproversAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterUserDto>>.Success(
            [new CounterUserDto(ManagerId, "Liza M.", "LM", UserRole.Manager)]));
        Approvals.ApproveAsync(default!, default).ReturnsForAnyArgs(ApiResult<ApprovalResponse>.Success(new ApprovalResponse("tok-1", DateTime.UtcNow.AddMinutes(2), "Liza M.")));
    }

    [Fact]
    public void PaidOutDialog_CashierPin_ApprovesAmountThenPostsAndPrintsSlip()
    {
        Shifts.CreatePaidOutAsync(default!, default).ReturnsForAnyArgs(ApiResult<PaidOutDto>.Success(
            new PaidOutDto(Guid.NewGuid(), Guid.NewGuid(), "T-01", 250m, "Ice delivery", DateTime.UtcNow, "Ana R.", "Liza M.")));
        string? done = null;
        var cut = Render<PaidOutDialog>(p => p.Add(x => x.Mode, PermissionMode.Pin).Add(x => x.OnDone, m => done = m));

        cut.Find("button.submit").Click();
        cut.FindAll(".field-error").Select(e => e.TextContent).Should().Contain("Enter an amount above ₱0.00.");

        cut.Find("input.amount").Input("250");
        cut.Find("input[maxlength='120']").Input("Ice delivery");
        cut.Find("button.submit").Click();

        cut.WaitForAssertion(() => cut.Find(".pin-dots"));
        cut.Markup.Should().Contain("Paid out ₱250.00");
        foreach (var digit in "1234")
        {
            cut.FindAll(".keypad button").Single(b => b.GetAttribute("aria-label") == digit.ToString()).Click();
        }

        cut.Find("button.approve").Click();

        cut.WaitForAssertion(() => done.Should().Be("Paid out ₱250.00 · Ice delivery"));
        Approvals.Received(1).ApproveAsync(Arg.Is<ApprovalRequest>(a => a.Action == ApprovalAction.PaidOut && a.Amount == 250m), Arg.Any<CancellationToken>());
        Shifts.Received(1).CreatePaidOutAsync(Arg.Is<CreatePaidOutRequest>(r => r.Amount == 250m && r.Description == "Ice delivery" && r.ApprovalToken == "tok-1"), Arg.Any<CancellationToken>());
        Printer.Received(1).PrintReceiptAsync(Arg.Is<ReceiptPrintJob>(j => j.Document.ToPlainText().Any(l => l.Contains("PAID OUT"))), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void PaidOutDialog_ManagerAllowed_PostsWithoutPin()
    {
        Shifts.CreatePaidOutAsync(default!, default).ReturnsForAnyArgs(ApiResult<PaidOutDto>.Success(
            new PaidOutDto(Guid.NewGuid(), Guid.NewGuid(), "T-01", 80m, "Load for store phone", DateTime.UtcNow, "Liza M.", null)));
        string? done = null;
        var cut = Render<PaidOutDialog>(p => p.Add(x => x.Mode, PermissionMode.Allowed).Add(x => x.OnDone, m => done = m));

        cut.Find("input.amount").Input("80");
        cut.Find("input[maxlength='120']").Input("Load for store phone");
        cut.Find("button.submit").Click();

        cut.WaitForAssertion(() => done.Should().NotBeNull());
        Approvals.DidNotReceiveWithAnyArgs().ApproveAsync(default!, default);
        Shifts.Received(1).CreatePaidOutAsync(Arg.Is<CreatePaidOutRequest>(r => r.ApprovalToken == null && r.Amount == 80m), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ShiftClose_ZTab_PreviewsAfterCountThenClosesRunsZPrintsAndSignsOut()
    {
        // Managers may run end of day without a PIN.
        SetPermissions(new PermissionDto(UserRole.Cashier, PermissionKey.EndOfDay, PermissionMode.Allowed));
        var reading = XReading(TestData.Shift);
        Shifts.GetXReadingAsync(default, default).ReturnsForAnyArgs(ApiResult<XReadingDto>.Success(reading));
        Shifts.GetPaidOutsAsync(default, default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<PaidOutDto>>.Success(
            [new PaidOutDto(Guid.NewGuid(), reading.Shift.Id, "T-01", 250m, "ice delivery", DateTime.UtcNow, "Ana R.", null)]));
        Shifts.PreviewZReadingAsync(default, default).ReturnsForAnyArgs(ApiResult<ZReadingDto>.Success(Phase3Data.ZReading(preview: true)));
        Shifts.CloseAsync(default, default!, default).ReturnsForAnyArgs(ApiResult<CloseShiftResponse>.Success(new CloseShiftResponse(reading, 0m, 0m)));
        Shifts.RunZReadingAsync(default!, default).ReturnsForAnyArgs(ApiResult<ZReadingDto>.Success(Phase3Data.ZReading()));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/counter/shift/close?tab=z");

        var cut = Render<ShiftClose>();

        cut.WaitForAssertion(() => cut.FindAll("[role=tab]").Single(t => t.GetAttribute("aria-selected") == "true").TextContent.Should().Be("Z-reading · end of day"));
        cut.Markup.Should().Contain("The Z-reading preview shows after you count the drawer.");
        Shifts.DidNotReceiveWithAnyArgs().PreviewZReadingAsync(default, default);

        cut.FindAll("button").Single(b => b.TextContent.StartsWith("Done counting")).Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid=z-preview]").TextContent.Should().Contain("PREVIEW · NOT SAVED").And.Contain("Z-READING"));
        cut.Markup.Should().Contain("Paid out · ice delivery");
        cut.Find("button.close-btn").TextContent.Should().Contain("Close shift + run Z-reading");

        cut.Find("button.close-btn").Click();

        cut.WaitForAssertion(() => Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/counter/login"));
        Received.InOrder(() =>
        {
            Shifts.CloseAsync(Arg.Any<Guid>(), Arg.Any<CloseShiftRequest>(), Arg.Any<CancellationToken>());
            Shifts.RunZReadingAsync(Arg.Is<RunZReadingRequest>(r => r.TerminalId == null && r.ApprovalToken == null), Arg.Any<CancellationToken>());
        });
        Printer.Received(1).PrintTextAsync(Arg.Is<UI.Printing.ReceiptDocument>(d => d.ToPlainText().Any(l => l.Contains("X-READING"))), Arg.Any<PrinterSettings>(), Arg.Any<CancellationToken>());
        Printer.Received(1).PrintTextAsync(Arg.Is<UI.Printing.ReceiptDocument>(d => d.ToPlainText().Any(l => l.Contains("Z-READING"))), Arg.Any<PrinterSettings>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ShiftClose_EndOfDayDenied_HasNoZTab()
    {
        SetPermissions(new PermissionDto(UserRole.Cashier, PermissionKey.EndOfDay, PermissionMode.Denied));

        var cut = Render<ShiftClose>();

        cut.WaitForAssertion(() => cut.FindAll("[role=tab]").Should().ContainSingle().Which.TextContent.Should().Be("X-reading · this shift"));
    }

    [Fact]
    public void ShiftOpen_NoShift_RunsEndOfDayZReadingWithPin()
    {
        Shifts.GetCurrentAsync(default).ReturnsForAnyArgs(ApiResult<ShiftDto>.Fail(ApiStatus.NoContent));
        Shifts.GetLastCloseAsync(default).ReturnsForAnyArgs(ApiResult<LastCloseDto>.Fail(ApiStatus.NoContent));
        Shifts.PreviewZReadingAsync(default, default).ReturnsForAnyArgs(ApiResult<ZReadingDto>.Success(Phase3Data.ZReading(preview: true)));
        Shifts.RunZReadingAsync(default!, default).ReturnsForAnyArgs(ApiResult<ZReadingDto>.Success(Phase3Data.ZReading()));

        var cut = Render<ShiftOpen>();
        cut.WaitForAssertion(() => cut.FindAll("button").Single(b => b.TextContent.Contains("Run end-of-day Z-reading")).Click());

        cut.WaitForAssertion(() => cut.Find("[data-testid=z-summary]").TextContent.Should().Contain("204 transactions"));
        cut.Find("button.run").Click();
        cut.WaitForAssertion(() => cut.Find(".pin-dots"));
        foreach (var digit in "1234")
        {
            cut.FindAll(".keypad button").Single(b => b.GetAttribute("aria-label") == digit.ToString()).Click();
        }

        cut.Find("button.approve").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Z-reading 0012 saved and printed."));
        Approvals.Received(1).ApproveAsync(Arg.Is<ApprovalRequest>(a => a.Action == ApprovalAction.EndOfDay), Arg.Any<CancellationToken>());
        Shifts.Received(1).RunZReadingAsync(Arg.Is<RunZReadingRequest>(r => r.ApprovalToken == "tok-1"), Arg.Any<CancellationToken>());
    }

    private static XReadingDto XReading(ShiftDto shift) => new(shift, 0m, 0m, 0m, 0m, 0m, [], 0, 0m, 0m, 0, 0m, 0, 0m, 0m, 0m, 0m, null, null);
}
