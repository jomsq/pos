using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Api.Tests.Infrastructure;
using Contracts.Common;
using Contracts.EServices;
using Contracts.Reports;
using Contracts.Shifts;
using FluentAssertions;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class EServiceTests(PosApiFactory factory)
{
    private const string GlobeNumber = "09171234567";

    private static string Ref() => "R" + Guid.NewGuid().ToString("N")[..12];

    private static CreateEServiceRequest CashIn(decimal amount, decimal collect, string? reference = null) => new()
    {
        Id = Guid.NewGuid(),
        Type = EServiceType.CashIn,
        Amount = amount,
        CustomerNumber = GlobeNumber,
        ReferenceNo = reference ?? Ref(),
        ExpectedCollect = collect,
    };

    private static CreateEServiceRequest CashOut(decimal amount, CashOutFeeMode mode, decimal collect, decimal give) => new()
    {
        Id = Guid.NewGuid(),
        Type = EServiceType.CashOut,
        Amount = amount,
        FeeMode = mode,
        CustomerNumber = GlobeNumber,
        ReferenceNo = Ref(),
        ExpectedCollect = collect,
        ExpectedGive = give,
    };

    private static CreateEServiceRequest Load(decimal amount, string number = GlobeNumber) => new()
    {
        Id = Guid.NewGuid(),
        Type = EServiceType.Load,
        Amount = amount,
        CustomerNumber = number,
        ExpectedCollect = amount,
    };

    private static CreateEServiceRequest Bill(Guid billerId, decimal amount, decimal collect) => new()
    {
        Id = Guid.NewGuid(),
        Type = EServiceType.Bills,
        Amount = amount,
        BillerId = billerId,
        AccountNo = "0123456789",
        AccountName = "Juan Dela Cruz",
        ReferenceNo = Ref(),
        ExpectedCollect = collect,
    };

    private static async Task<EServiceDto> RecordAsync(HttpClient cashier, CreateEServiceRequest request) =>
        await (await cashier.PostAsJsonAsync("/api/eservices", request)).ReadAsync<EServiceDto>(HttpStatusCode.Created);

    private static async Task SetWalletAsync(HttpClient owner, WalletKind kind, decimal balance) =>
        await (await owner.PostAsJsonAsync($"/api/wallets/{kind}/changes",
            new WalletChangeRequest(WalletMovementType.Correction, balance, "Test balance", null))).ReadAsync<WalletMovementDto>(HttpStatusCode.OK);

    private static async Task SetAllWalletsAsync(HttpClient owner, decimal balance = 100_000m)
    {
        foreach (var kind in Enum.GetValues<WalletKind>())
        {
            await SetWalletAsync(owner, kind, balance);
        }
    }

    private static async Task<Guid> MeralcoAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<List<BillerDto>>("/api/billers"))!.Single(b => b.Name == "Meralco").Id;

    private static async Task<decimal> BalanceAsync(HttpClient client, WalletKind kind) =>
        (await client.GetFromJsonAsync<List<WalletDto>>("/api/wallets"))!.Single(w => w.Kind == kind).Balance;

    private static async Task<string?> ErrorKeyAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync());
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("errors").EnumerateObject().First().Name;
    }

    [Fact]
    public async Task Create_DesignCheckNumbers_MatchTheDesign()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync(5000m);

        var cashIn = await RecordAsync(counter.Cashier, CashIn(1000m, 1020m));
        cashIn.Fee.Should().Be(20m);
        cashIn.Collect.Should().Be(1020m);
        cashIn.DrawerDelta.Should().Be(1020m);
        cashIn.WalletDelta.Should().Be(-1000m);
        cashIn.WalletBalanceAfter.Should().Be(99_000m);
        cashIn.TerminalCode.Should().StartWith("X-");
        cashIn.CashierName.Should().Be(PosApiFactory.CashierName);

        var deduct = await RecordAsync(counter.Cashier, CashOut(2000m, CashOutFeeMode.Deduct, 0m, 1960m));
        deduct.Give.Should().Be(1960m);
        deduct.WalletDelta.Should().Be(2000m);

        var onTop = await RecordAsync(counter.Cashier, CashOut(2000m, CashOutFeeMode.OnTop, 40m, 2000m));
        onTop.Give.Should().Be(2000m);
        onTop.Collect.Should().Be(40m);
        onTop.Fee.Should().Be(40m);
        onTop.FeeMode.Should().Be(CashOutFeeMode.OnTop);

        var load = await RecordAsync(counter.Cashier, Load(100m));
        load.WalletDelta.Should().Be(-97m);
        load.Margin.Should().Be(3m);
        load.Collect.Should().Be(100m);

        var bill = await RecordAsync(counter.Cashier, Bill(await MeralcoAsync(counter.Cashier), 2486.40m, 2501.40m));
        bill.Collect.Should().Be(2501.40m);
        bill.Fee.Should().Be(15m);
        bill.BillerName.Should().Be("Meralco");
        bill.WalletDelta.Should().Be(-2486.40m);

        (await BalanceAsync(owner, WalletKind.StoreGCash)).Should().Be(100_000m - 1000m + 2000m + 2000m);

        // The movement for the transaction carries the reference.
        var movements = await owner.GetFromJsonAsync<PagedResult<WalletMovementDto>>("/api/wallets/Bills/movements?page=1&pageSize=5");
        movements!.Items[0].Type.Should().Be(WalletMovementType.Transaction);
        movements.Items[0].RefNo.Should().Be(bill.ReferenceNo);
        movements.Items[0].BalanceAfter.Should().Be(bill.WalletBalanceAfter);

        var list = await counter.Cashier.GetFromJsonAsync<PagedResult<EServiceDto>>("/api/eservices?type=CashOut");
        list!.TotalCount.Should().Be(2);
        list.Items[0].Id.Should().Be(onTop.Id);
    }

    [Fact]
    public async Task Create_SameIdTwice_SecondReturnsOkWithoutRecordingAgain()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync();
        var request = CashIn(500m, 510m);

        var first = await counter.Cashier.PostAsJsonAsync("/api/eservices", request);
        var second = await counter.Cashier.PostAsJsonAsync("/api/eservices", request);

        first.StatusCode.Should().Be(HttpStatusCode.Created);
        (await second.ReadAsync<EServiceDto>(HttpStatusCode.OK)).Id.Should().Be(request.Id);
        (await BalanceAsync(owner, WalletKind.StoreGCash)).Should().Be(99_500m);
    }

    [Fact]
    public async Task Create_DuplicateReference_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync();
        var reference = Ref();
        await RecordAsync(counter.Cashier, CashIn(500m, 510m, reference));

        var again = await counter.Cashier.PostAsJsonAsync("/api/eservices", CashIn(500m, 510m, reference));

        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await again.Content.ReadAsStringAsync()).Should().Contain("already used");

        // The same reference on another type is fine.
        var cashOut = CashOut(500m, CashOutFeeMode.Deduct, 0m, 490m) with { ReferenceNo = reference };
        (await counter.Cashier.PostAsJsonAsync("/api/eservices", cashOut)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Create_WalletWouldGoBelowZero_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync();
        var meralco = await MeralcoAsync(counter.Cashier);
        await SetWalletAsync(owner, WalletKind.StoreGCash, 900m);
        await SetWalletAsync(owner, WalletKind.Load, 50m);
        await SetWalletAsync(owner, WalletKind.Bills, 100m);

        var cashIn = await counter.Cashier.PostAsJsonAsync("/api/eservices", CashIn(1000m, 1020m));
        var load = await counter.Cashier.PostAsJsonAsync("/api/eservices", Load(100m));
        var bill = await counter.Cashier.PostAsJsonAsync("/api/eservices", Bill(meralco, 200m, 215m));

        cashIn.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await cashIn.Content.ReadAsStringAsync()).Should().Contain("Not enough GCash balance (₱900.00)");
        load.StatusCode.Should().Be(HttpStatusCode.Conflict);
        bill.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await BalanceAsync(owner, WalletKind.Load)).Should().Be(50m);

        // Exactly to zero is allowed.
        await RecordAsync(counter.Cashier, CashIn(900m, 920m));
        (await BalanceAsync(owner, WalletKind.StoreGCash)).Should().Be(0m);
    }

    [Fact]
    public async Task Create_CashOutMoreThanDrawer_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync(1000m);

        var response = await counter.Cashier.PostAsJsonAsync("/api/eservices", CashOut(1500m, CashOutFeeMode.Deduct, 0m, 1470m));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("Not enough cash in drawer");

        // A cash in first puts enough in the drawer.
        await RecordAsync(counter.Cashier, CashIn(500m, 510m));
        (await counter.Cashier.PostAsJsonAsync("/api/eservices", CashOut(1500m, CashOutFeeMode.Deduct, 0m, 1470m)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task Create_ExpectedTotalsDiffer_Conflict()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync(5000m);

        (await counter.Cashier.PostAsJsonAsync("/api/eservices", CashIn(1000m, 1010m))).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await counter.Cashier.PostAsJsonAsync("/api/eservices", CashOut(2000m, CashOutFeeMode.Deduct, 0m, 2000m)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Create_NoOpenShift_Conflict()
    {
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);

        (await cashier.PostAsJsonAsync("/api/eservices", CashIn(500m, 510m))).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Create_MissingRequiredFields_BadRequestWithFieldKey()
    {
        var counter = await factory.OpenCounterAsync();
        var meralco = await MeralcoAsync(counter.Cashier);
        async Task<string?> Post(CreateEServiceRequest r) => await ErrorKeyAsync(await counter.Cashier.PostAsJsonAsync("/api/eservices", r));

        (await Post(CashIn(500m, 510m) with { CustomerNumber = null })).Should().Be("customerNumber");
        (await Post(CashIn(500m, 510m) with { CustomerNumber = "0917123456" })).Should().Be("customerNumber");
        (await Post(CashIn(500m, 510m) with { ReferenceNo = " " })).Should().Be("referenceNo");
        (await Post(CashOut(500m, CashOutFeeMode.Deduct, 0m, 490m) with { ReferenceNo = null })).Should().Be("referenceNo");
        (await Post(Load(100m) with { CustomerNumber = null })).Should().Be("customerNumber");
        (await Post(Load(100m, "09001234567"))).Should().Be("network");
        (await Post(Load(70m))).Should().Be("amount");
        (await Post(Load(100m) with { LoadPromoId = Guid.NewGuid() })).Should().Be("loadPromoId");
        (await Post(Bill(meralco, 100m, 115m) with { BillerId = null })).Should().Be("billerId");
        (await Post(Bill(Guid.NewGuid(), 100m, 115m))).Should().Be("billerId");
        (await Post(Bill(meralco, 100m, 115m) with { AccountNo = "" })).Should().Be("accountNo");
        (await Post(Bill(meralco, 100m, 115m) with { AccountName = null })).Should().Be("accountName");
        (await Post(Bill(meralco, 100m, 115m) with { ReferenceNo = null })).Should().Be("referenceNo");
    }

    [Fact]
    public async Task Create_Load_NetworkFromPrefixAndPromoPrice()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync();

        var regular = await RecordAsync(counter.Cashier, Load(50m, "0917 123 4567"));
        regular.Network.Should().Be(MobileNetwork.GlobeTm);
        regular.CustomerNumber.Should().Be("09171234567");
        regular.ReferenceNo.Should().BeNull();

        var smart = await RecordAsync(counter.Cashier, Load(20m, "09181234567"));
        smart.Network.Should().Be(MobileNetwork.SmartTnt);

        // A given network wins over the prefix (ported numbers).
        var ported = await RecordAsync(counter.Cashier, Load(20m) with { Network = MobileNetwork.Dito });
        ported.Network.Should().Be(MobileNetwork.Dito);

        var promo = (await counter.Cashier.GetFromJsonAsync<List<LoadPromoDto>>("/api/load-promos"))!.Single(p => p.Label == "Call + text");
        var promoLoad = await RecordAsync(counter.Cashier, Load(10m) with { LoadPromoId = promo.Id, ExpectedCollect = 99m });
        promoLoad.Amount.Should().Be(99m);
        promoLoad.Collect.Should().Be(99m);
        promoLoad.WalletDelta.Should().Be(-96.03m);
        promoLoad.Margin.Should().Be(2.97m);
        promoLoad.ProductLabel.Should().Contain("Call + text");
    }

    [Fact]
    public async Task XReading_IncludesEServicesInExpectedCash()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync(5000m);
        await RecordAsync(counter.Cashier, CashIn(1000m, 1020m));                                   // +1020, fee 20
        await RecordAsync(counter.Cashier, CashOut(2000m, CashOutFeeMode.Deduct, 0m, 1960m));        // −1960, fee 40
        await RecordAsync(counter.Cashier, Load(100m));                                             // +100, margin 3

        var x = await counter.Cashier.GetFromJsonAsync<XReadingDto>($"/api/shifts/{counter.Shift.Id}/x-reading");

        x!.EServicesDrawerNet.Should().Be(1020m - 1960m + 100m);
        x.EServicesIncome.Should().Be(63m);
        x.EServicesCount.Should().Be(3);
        x.ExpectedCash.Should().Be(5000m - 840m);
        x.GrossSales.Should().Be(0m);

        var today = await counter.Cashier.GetFromJsonAsync<EServiceTodayDto>("/api/eservices/today");
        today!.DrawerCash.Should().Be(4160m);
        today.Count.Should().Be(3);
        today.Income.Should().Be(63m);
        today.Wallets.Should().HaveCount(3);
        today.Lines.Should().HaveCount(4).And.ContainSingle(l => l.Type == EServiceType.CashOut && l.Count == 1 && l.DrawerDelta == -1960m);
    }

    [Fact]
    public async Task ZReading_ListsEServicesPerType_NotInSales()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync(5000m);
        await RecordAsync(counter.Cashier, CashIn(1000m, 1020m));
        await RecordAsync(counter.Cashier, CashIn(500m, 510m));
        await RecordAsync(counter.Cashier, Bill(await MeralcoAsync(counter.Cashier), 2486.40m, 2501.40m));
        await counter.Cashier.CloseShiftAsync(counter.Shift.Id, 5000m + 1020m + 510m + 2501.40m);

        var z = await (await owner.PostAsJsonAsync("/api/z-readings", new RunZReadingRequest(counter.TerminalId, null)))
            .ReadAsync<ZReadingDto>(HttpStatusCode.Created);

        z.GrossAmount.Should().Be(0m);
        z.NetAmount.Should().Be(0m);
        z.ShortOver.Should().Be(0m);
        z.EServices.Should().NotBeNull();
        z.EServices!.Should().ContainSingle(l => l.Type == EServiceType.CashIn && l.Count == 2 && l.Amount == 1500m && l.Fees == 30m);
        z.EServices.Should().ContainSingle(l => l.Type == EServiceType.Bills && l.Count == 1 && l.Fees == 15m && l.DrawerDelta == 2501.40m);

        var stored = await owner.GetFromJsonAsync<ZReadingDto>($"/api/z-readings/{z.Id}");
        stored!.EServices.Should().BeEquivalentTo(z.EServices);
    }

    [Fact]
    public async Task SalesReport_EServicesIncome()
    {
        using var owner = await factory.OwnerClientAsync();
        await SetAllWalletsAsync(owner);
        var counter = await factory.OpenCounterAsync(5000m);
        await RecordAsync(counter.Cashier, CashIn(1000m, 1020m));
        await RecordAsync(counter.Cashier, Load(100m));

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(8)).ToString("yyyy-MM-dd");
        var report = await owner.GetFromJsonAsync<SalesReportDto>($"/api/reports/sales?from={today}&to={today}&terminalId={counter.TerminalId}");

        report!.EServicesIncome.Should().Be(23m);
        report.NetSales.Value.Should().Be(0m);

        var listed = await owner.GetFromJsonAsync<PagedResult<EServiceDto>>($"/api/eservices?from={today}&to={today}&shiftId={counter.Shift.Id}");
        listed!.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task WalletChanges_RolesAndRules()
    {
        using var owner = await factory.OwnerClientAsync();
        using var manager = await factory.ManagerClientAsync();
        var counter = await factory.OpenCounterAsync();
        await SetWalletAsync(owner, WalletKind.Load, 1000m);

        var denied = await counter.Cashier.PostAsJsonAsync("/api/wallets/Load/changes",
            new WalletChangeRequest(WalletMovementType.TopUp, 500m, "Top up", null));
        denied.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await counter.Cashier.GetAsync("/api/wallets/Load/movements")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var topUp = await (await manager.PostAsJsonAsync("/api/wallets/Load/changes",
            new WalletChangeRequest(WalletMovementType.TopUp, 500m, "Bought load credits", null))).ReadAsync<WalletMovementDto>(HttpStatusCode.OK);
        topUp.Delta.Should().Be(500m);
        topUp.BalanceAfter.Should().Be(1500m);
        topUp.ByName.Should().Be(PosApiFactory.ManagerName);

        var withdraw = await (await manager.PostAsJsonAsync("/api/wallets/Load/changes",
            new WalletChangeRequest(WalletMovementType.Withdraw, 200m, "Moved to bank", null))).ReadAsync<WalletMovementDto>(HttpStatusCode.OK);
        withdraw.Delta.Should().Be(-200m);
        withdraw.BalanceAfter.Should().Be(1300m);

        var tooMuch = await manager.PostAsJsonAsync("/api/wallets/Load/changes",
            new WalletChangeRequest(WalletMovementType.Withdraw, 2000m, "Too much", null));
        (await ErrorKeyAsync(tooMuch)).Should().Be("amount");

        var correction = await (await manager.PostAsJsonAsync("/api/wallets/Load/changes",
            new WalletChangeRequest(WalletMovementType.Correction, 1250m, "Matched the app", null))).ReadAsync<WalletMovementDto>(HttpStatusCode.OK);
        correction.Delta.Should().Be(-50m);
        correction.BalanceAfter.Should().Be(1250m);

        var noNote = await manager.PostAsJsonAsync("/api/wallets/Load/changes", new WalletChangeRequest(WalletMovementType.TopUp, 5m, " ", null));
        noNote.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var movements = await manager.GetFromJsonAsync<PagedResult<WalletMovementDto>>("/api/wallets/Load/movements?page=1&pageSize=3");
        movements!.Items.Select(m => m.Type).Should().Equal(WalletMovementType.Correction, WalletMovementType.Withdraw, WalletMovementType.TopUp);
        (await BalanceAsync(counter.Cashier, WalletKind.Load)).Should().Be(1250m);
    }

    [Fact]
    public async Task WalletChange_PinMode_NeedsWalletAdjustTokenForTheDelta()
    {
        using var owner = await factory.OwnerClientAsync();
        var counter = await factory.OpenCounterAsync();
        await SetWalletAsync(owner, WalletKind.Bills, 1000m);
        await SetCashierWalletsModeAsync(owner, PermissionMode.Pin);
        try
        {
            (await counter.Cashier.PostAsJsonAsync("/api/wallets/Bills/changes",
                new WalletChangeRequest(WalletMovementType.TopUp, 300m, "Top up", null))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var small = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.WalletAdjust, 100m);
            (await counter.Cashier.PostAsJsonAsync("/api/wallets/Bills/changes",
                new WalletChangeRequest(WalletMovementType.TopUp, 300m, "Top up", small))).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var token = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.WalletAdjust, 300m);
            var ok = await (await counter.Cashier.PostAsJsonAsync("/api/wallets/Bills/changes",
                new WalletChangeRequest(WalletMovementType.TopUp, 300m, "Top up", token))).ReadAsync<WalletMovementDto>(HttpStatusCode.OK);
            ok.BalanceAfter.Should().Be(1300m);
        }
        finally
        {
            await SetCashierWalletsModeAsync(owner, PermissionMode.Denied);
        }
    }

    private static async Task SetCashierWalletsModeAsync(HttpClient owner, PermissionMode mode)
    {
        var response = await owner.PutAsJsonAsync("/api/settings/permissions",
            new Contracts.Settings.UpdatePermissionsRequest([new Contracts.Settings.PermissionDto(UserRole.Cashier, PermissionKey.ManageWallets, mode)]));
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task BillersAndPromos_WritesOwnerOnly_ReadsForAll()
    {
        using var owner = await factory.OwnerClientAsync();
        using var manager = await factory.ManagerClientAsync();
        var counter = await factory.OpenCounterAsync();
        var name = "Test biller " + Guid.NewGuid().ToString("N")[..6];
        var request = new SaveBillerRequest(name, "Water", "Account no.", 12m);

        (await manager.PostAsJsonAsync("/api/billers", request)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await counter.Cashier.PostAsJsonAsync("/api/billers", request)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var biller = await (await owner.PostAsJsonAsync("/api/billers", request)).ReadAsync<BillerDto>(HttpStatusCode.Created);
        (await owner.PostAsJsonAsync("/api/billers", request)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var inactive = await (await owner.PutAsJsonAsync($"/api/billers/{biller.Id}", request with { IsActive = false }))
            .ReadAsync<BillerDto>(HttpStatusCode.OK);
        inactive.IsActive.Should().BeFalse();
        (await counter.Cashier.GetFromJsonAsync<List<BillerDto>>("/api/billers"))!.Should().NotContain(b => b.Id == biller.Id);
        (await owner.GetFromJsonAsync<List<BillerDto>>("/api/billers?includeInactive=true"))!.Should().Contain(b => b.Id == biller.Id);
        (await counter.Cashier.GetFromJsonAsync<List<BillerDto>>("/api/billers"))!.Should().HaveCountGreaterThanOrEqualTo(7);

        var promoRequest = new SaveLoadPromoRequest("Test promo", "1 day", 25m, MobileNetwork.GlobeTm);
        (await manager.PostAsJsonAsync("/api/load-promos", promoRequest)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var promo = await (await owner.PostAsJsonAsync("/api/load-promos", promoRequest)).ReadAsync<LoadPromoDto>(HttpStatusCode.Created);
        (await manager.PutAsJsonAsync($"/api/load-promos/{promo.Id}", promoRequest)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var updated = await (await owner.PutAsJsonAsync($"/api/load-promos/{promo.Id}", promoRequest with { Price = 30m, IsActive = false }))
            .ReadAsync<LoadPromoDto>(HttpStatusCode.OK);
        updated.Price.Should().Be(30m);
        (await counter.Cashier.GetFromJsonAsync<List<LoadPromoDto>>("/api/load-promos"))!.Should().NotContain(p => p.Id == promo.Id);
    }

    [Fact]
    public async Task Settings_DefaultsSeeded_OwnerOnlyUpdate()
    {
        using var owner = await factory.OwnerClientAsync();
        using var manager = await factory.ManagerClientAsync();

        var settings = await manager.GetFromJsonAsync<EServiceSettingsDto>("/api/eservices/settings");
        settings!.CashInOutFeePer500.Should().Be(10m);
        settings.LoadMargin.Should().Be(0.03m);
        settings.StoreGCashNumber.Should().Be("09170004821");
        var gcash = (await manager.GetFromJsonAsync<List<WalletDto>>("/api/wallets"))!.Single(w => w.Kind == WalletKind.StoreGCash);
        gcash.AccountLabel.Should().Be("0917 *** 4821");
        gcash.LowThreshold.Should().Be(5000m);

        (await manager.PutAsJsonAsync("/api/eservices/settings", settings)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var saved = await (await owner.PutAsJsonAsync("/api/eservices/settings", settings with { GCashLowThreshold = 4000m }))
            .ReadAsync<EServiceSettingsDto>(HttpStatusCode.OK);
        saved.GCashLowThreshold.Should().Be(4000m);
        await (await owner.PutAsJsonAsync("/api/eservices/settings", settings)).ReadAsync<EServiceSettingsDto>(HttpStatusCode.OK);
    }
}
