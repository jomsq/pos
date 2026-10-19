using Bunit;
using Contracts.Auth;
using Contracts.Common;
using Contracts.EServices;
using Contracts.Shifts;
using FluentAssertions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using UI.Features.EServices;
using UI.Platform;
using UI.Printing;
using UI.Resources;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

public sealed class EServicesTests : PosTestContext
{
    private static readonly IStringLocalizer<Strings> L = new StringLocalizer<Strings>(
        new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance));

    public EServicesTests() => SignInAtCounter();

    private IRenderedComponent<EServicesPage> RenderPage()
    {
        var cut = Render<EServicesPage>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=big-value]"));
        return cut;
    }

    private static void Tab(IRenderedComponent<EServicesPage> cut, string label) =>
        cut.FindAll("[role=tab]").Single(t => t.TextContent.Contains(label)).Click();

    private static void Chip(IRenderedComponent<EServicesPage> cut, string label) =>
        cut.FindAll(".amount-chip").Single(c => c.QuerySelector(".chip-label")!.TextContent == label).Click();

    private static string Big(IRenderedComponent<EServicesPage> cut) => cut.Find("[data-testid=big-value]").TextContent;

    private static string Sum(IRenderedComponent<EServicesPage> cut, string key) => cut.Find($"[data-testid=sum-{key}] .sum-value").TextContent;

    [Fact]
    public void EServices_CashIn1000_CollectsWithFee()
    {
        var cut = RenderPage();
        cut.Markup.Should().Contain("Store GCash 0917 *** 4821");
        cut.Find("[data-testid=today]").TextContent.Should().Contain("66").And.Contain("₱534.00");

        Chip(cut, "₱1,000");

        Big(cut).Should().Be("₱1,020.00");
        Sum(cut, "fee").Should().Be("₱20.00");
        Sum(cut, "drawer").Should().Be("₱16,440.00");
        Sum(cut, "wallet").Should().Be("₱17,420.00");
    }

    [Fact]
    public void EServices_CashOut2000_DeductThenOnTop()
    {
        var cut = RenderPage();
        Tab(cut, "GCash Cash Out");
        Chip(cut, "₱2,000");

        Big(cut).Should().Be("₱1,960.00");
        cut.Markup.Should().Contain("Give customer");

        cut.FindAll("button").Single(b => b.TextContent == "Customer pays fee on top").Click();

        Big(cut).Should().Be("₱2,000.00");
        Sum(cut, "feecash").Should().Be("₱40.00");
        Sum(cut, "drawer").Should().Be("₱13,460.00");
    }

    [Fact]
    public void EServices_Load_AutoPicksNetworkAndShowsMargin()
    {
        var cut = RenderPage();
        Tab(cut, "Prepaid Load");

        cut.Find("input[type=tel]").Input("0917 123 4567");
        cut.FindAll(".networks button").Single(b => b.GetAttribute("aria-pressed") == "true").TextContent.Should().Be("Globe / TM");

        cut.FindAll(".networks button").Single(b => b.TextContent == "Smart / TNT").Click();
        cut.Find("input[type=tel]").Input("0917 123 4568");
        cut.FindAll(".networks button").Single(b => b.GetAttribute("aria-pressed") == "true").TextContent.Should().Be("Smart / TNT");

        Chip(cut, "₱100");
        Big(cut).Should().Be("₱100.00");
        Sum(cut, "cost").Should().Be("₱97.00");
        Sum(cut, "margin").Should().Be("₱3.00");
    }

    [Fact]
    public void EServices_BillsMeralco_CollectsAmountPlusFee()
    {
        var cut = RenderPage();
        Tab(cut, "Pay Bills");
        cut.FindAll(".biller").Single(b => b.TextContent == "Meralco").Click();
        cut.Find("input.amount-input").Input("2486.40");

        Big(cut).Should().Be("₱2,501.40");
        cut.Markup.Should().Contain("Customer account no. (CAN)").And.Contain("Payments to a wrong account cannot be reversed here.");
    }

    [Fact]
    public void EServices_CashInAboveGCashBalance_BlocksConfirm()
    {
        var cut = RenderPage();
        cut.Find("input.amount-input").Input("20000");

        var confirm = cut.Find("button.confirm");
        confirm.HasAttribute("disabled").Should().BeTrue();
        confirm.TextContent.Should().Be("Not enough GCash balance");
        cut.Markup.Should().Contain("Store GCash has only ₱18,420.00.");
    }

    [Fact]
    public void EServices_CashInBelowThreshold_Warns()
    {
        var cut = RenderPage();
        cut.Find("input.amount-input").Input("15000");

        cut.FindAll("[role=alert]").Select(a => a.TextContent).Should().Contain("Store GCash will be under ₱5,000. Cash it in at the bank or a partner soon.");
        cut.Find("button.confirm").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void EServices_DuplicateReference_ShowsServerMessage()
    {
        EServices.CreateAsync(default!, default).ReturnsForAnyArgs(ApiResult<EServiceDto>.Fail(ApiStatus.Conflict, new Problem("That reference no. was already used.", null, new Dictionary<string, string[]>())));
        var cut = RenderPage();
        Chip(cut, "₱1,000");
        cut.Find("input[type=tel]").Input("09171234567");
        cut.Find("input[placeholder='13-digit reference']").Input("1234567890123");

        cut.Find("button.confirm").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("That reference no. was already used."));
        EServices.Received(1).CreateAsync(Arg.Is<CreateEServiceRequest>(r => r.Type == EServiceType.CashIn && r.Amount == 1000m
            && r.ExpectedCollect == 1020m && r.ExpectedGive == 0m && r.CustomerNumber == "09171234567" && r.ReferenceNo == "1234567890123"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void EServices_Confirm_PrintsSlipResetsAndRefreshes()
    {
        EServices.CreateAsync(default!, default).ReturnsForAnyArgs(ApiResult<EServiceDto>.Success(Phase4Data.Recorded(EServiceType.CashIn, 1000m, 20m, 1020m, 0m)));
        var cut = RenderPage();
        Chip(cut, "₱1,000");
        cut.Find("input[type=tel]").Input("09171234567");
        cut.Find("input[placeholder='13-digit reference']").Input("1234567890123");

        cut.Find("button.confirm").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Recorded: GCash cash in ₱1,000.00 · ref 1234567890123"));
        Big(cut).Should().Be("₱0.00");
        Printer.Received(1).PrintReceiptAsync(Arg.Is<ReceiptPrintJob>(j => j.Document.ToPlainText().Any(l => l.Contains("NOT A SALES INVOICE"))), Arg.Any<CancellationToken>());
        EServices.Received(2).GetTodayAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public void EServices_MissingFields_ShowsErrorsWithoutPosting()
    {
        var cut = RenderPage();
        cut.Find("button.confirm").Click();

        cut.FindAll(".field-error").Select(e => e.TextContent).Should().Contain(["Enter an amount of at least ₱1.", "Enter the 11-digit number starting with 09.", "Enter the reference no."]);
        EServices.DidNotReceiveWithAnyArgs().CreateAsync(default!, default);
    }

    [Fact]
    public void EServiceSlip_CashOut_ShowsNotInvoiceAndGiven()
    {
        var layout = new ReceiptLayout(L);
        var slip = Phase4Data.Recorded(EServiceType.CashOut, 2000m, 40m, 0m, 1960m);

        var text = string.Join("\n", layout.BuildEServiceSlip(slip, null, PaperWidth.Mm58).ToPlainText());

        text.Should().Contain("GCASH CASH OUT").And.Contain("*** NOT A SALES INVOICE ***").And.Contain("Ref no.").And.Contain("1234567890123");
        text.Should().Contain("Fee deducted from cash given").And.Contain("P1,960.00").And.Contain("THIS IS NOT A SALES INVOICE");
    }

    [Fact]
    public void XReading_WithEServices_ShowsNetCashAndIncome()
    {
        var layout = new ReceiptLayout(L);
        var x = new XReadingDto(TestData.Shift, 2000m, 1000m, 0m, 0m, 4020m, [], 10, 1000m, 0m, 0, 0m, 0, 0m, 0m, 0m, 0m, null, null,
            EServicesDrawerNet: 1020m, EServicesIncome: 20m, EServicesCount: 1);

        var text = layout.BuildXReading(x, null, null, null, PaperWidth.Mm58).ToPlainText();

        text.Should().Contain("E-services cash (net)   1,020.00");
        text.Should().Contain("E-services income          20.00");
    }

    [Fact]
    public void ZReading_WithEServices_ShowsInfoSection()
    {
        var layout = new ReceiptLayout(L);
        var z = Phase3Data.ZReading() with { EServices = [new EServiceSummaryLineDto(EServiceType.CashIn, 3, 3000m, 60m, 0m, 3060m)] };

        var text = layout.BuildZReading(z, PaperWidth.Mm58).ToPlainText();

        text.Should().Contain(l => l.Contains("E-SERVICES (INFO ONLY)"));
        text.Should().Contain(l => l.StartsWith("GCash cash in (3)"));
    }
}

public sealed class WalletsTests : PosTestContext
{
    [Fact]
    public void Wallets_ManagerPin_CorrectionApprovesDeltaThenPosts()
    {
        SignInBackOffice("Manager", "Liza M.");
        SetPermissions(new Contracts.Settings.PermissionDto(UserRole.Manager, PermissionKey.ManageWallets, PermissionMode.Pin));
        Approvals.GetApproversAsync(default).ReturnsForAnyArgs(ApiResult<IReadOnlyList<CounterUserDto>>.Success(
            [new CounterUserDto(Guid.NewGuid(), "Owner", "OW", UserRole.Owner)]));
        Approvals.ApproveAsync(default!, default).ReturnsForAnyArgs(ApiResult<ApprovalResponse>.Success(new ApprovalResponse("tok-w", DateTime.UtcNow.AddMinutes(2), "Owner")));
        EServices.ChangeWalletAsync(default, default!, default).ReturnsForAnyArgs(ApiResult<WalletMovementDto>.Success(
            new WalletMovementDto(Guid.NewGuid(), WalletKind.StoreGCash, WalletMovementType.Correction, -420m, 18_000m, "Matched app", null, DateTime.UtcNow, "Liza M.")));

        var cut = Render<WalletsPage>();
        cut.WaitForAssertion(() => cut.Find("[data-testid=wallet-StoreGCash]"));
        cut.Find("[data-testid=wallet-StoreGCash]").QuerySelectorAll("button").Single(b => b.TextContent == "Correct balance").Click();

        cut.Find("input.wc-amount").Change("18000");
        cut.FindAll("input").Single(i => i.GetAttribute("maxlength") == "200").Change("Matched app");
        cut.Find("[data-testid=wallet-after]").TextContent.Should().Contain("₱18,000.00");
        cut.Find("form").Submit();

        cut.WaitForAssertion(() => cut.Find(".pin-dots"));
        foreach (var digit in "1234")
        {
            cut.FindAll(".keypad button").Single(b => b.GetAttribute("aria-label") == digit.ToString()).Click();
        }

        cut.Find("button.approve").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Correction saved: Store GCash is now ₱18,000.00."));
        Approvals.Received(1).ApproveAsync(Arg.Is<ApprovalRequest>(a => a.Action == ApprovalAction.WalletAdjust && a.Amount == 420m), Arg.Any<CancellationToken>());
        EServices.Received(1).ChangeWalletAsync(WalletKind.StoreGCash,
            Arg.Is<WalletChangeRequest>(r => r.Type == WalletMovementType.Correction && r.Amount == 18_000m && r.Note == "Matched app" && r.ApprovalToken == "tok-w"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Wallets_CashierDenied_RedirectsAway()
    {
        SignInBackOffice("Cashier", "Ana R.");

        Render<WalletsPage>();

        EServices.DidNotReceiveWithAnyArgs().GetWalletsAsync(default);
    }
}
