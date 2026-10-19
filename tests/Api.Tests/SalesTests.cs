using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class SalesTests(PosApiFactory factory)
{
    private static readonly (string Sku, decimal Qty)[] DesignCart =
    [
        ("NDL-0060", 12), ("BEV-0220", 4), ("CAN-0155", 6), ("CAN-0150", 2), ("RCE-0001", 5), ("BEV-1500", 1),
    ];

    private async Task<(HttpClient Cashier, string Key, ShiftDto Shift)> OpenShiftAsync(decimal openingFloat = 1000m)
    {
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        var response = await cashier.PostAsJsonAsync("/api/shifts", new OpenShiftRequest
        {
            Counts = [new DenominationCountDto(1000m, false, (int)(openingFloat / 1000m))],
            LooseCoins = openingFloat % 1000m,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (cashier, key, (await response.Content.ReadFromJsonAsync<ShiftDto>())!);
    }

    private async Task<List<SaleLineRequest>> DesignLinesAsync(HttpClient client)
    {
        var lines = new List<SaleLineRequest>();
        foreach (var (sku, qty) in DesignCart)
        {
            var page = await client.GetFromJsonAsync<PagedResult<ProductListItemDto>>($"/api/products?search={sku}");
            lines.Add(new SaleLineRequest(page!.Items.Single(p => p.Sku == sku).Id, qty, null));
        }

        return lines;
    }

    private static CreateSaleRequest Sale(List<SaleLineRequest> lines, decimal expected, decimal cash, IReadOnlyList<VoidedLineRequest>? voids = null) => new()
    {
        Id = Guid.NewGuid(),
        CustomerType = CustomerType.Retail,
        Lines = lines,
        Payments = [new PaymentRequest(PaymentMethod.Cash, cash, cash, null, null, null)],
        ExpectedTotal = expected,
        VoidedLines = voids,
    };

    private async Task<string> ApprovalAsync(HttpClient cashier, string key, ApprovalAction action, decimal? amount = null)
    {
        var managerId = await factory.CounterUserIdAsync(key, PosApiFactory.ManagerName);
        var response = await cashier.PostAsJsonAsync("/api/approvals",
            new ApprovalRequest(action, managerId, PosApiFactory.ManagerPin, "test", amount, null));
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ApprovalResponse>())!.ApprovalToken;
    }

    [Fact]
    public async Task CreateSale_DesignCart_ReturnsReceiptWithChangeAndFirstSi()
    {
        var (cashier, _, _) = await OpenShiftAsync();
        var request = Sale(await DesignLinesAsync(cashier), 836.00m, 1000m);

        var response = await cashier.PostAsJsonAsync("/api/sales", request);

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var receipt = await response.Content.ReadFromJsonAsync<ReceiptDto>();
        receipt!.Totals.Total.Should().Be(836m);
        receipt.Totals.TierSavings.Should().Be(21m);
        receipt.Change.Should().Be(164m);
        receipt.SiNo.Should().Be("00000001");
        receipt.Lines.Should().HaveCount(6);
        receipt.Lines[0].TierName.Should().Be("Wholesale 1");
        receipt.Payments.Should().ContainSingle(p => p.Method == PaymentMethod.Cash && p.Amount == 836m && p.Tendered == 1000m);
        receipt.Header.StoreName.Should().Be("Mini Grocery");
        receipt.Header.PtuNo.Should().Be("PTU-TEST");
        receipt.CashierName.Should().Be(PosApiFactory.CashierName);
    }

    [Fact]
    public async Task CreateSale_SameIdTwice_ReturnsSameReceiptAndOneSale()
    {
        var (cashier, _, _) = await OpenShiftAsync();
        var request = Sale(await DesignLinesAsync(cashier), 836m, 1000m);

        var first = await cashier.PostAsJsonAsync("/api/sales", request);
        var second = await cashier.PostAsJsonAsync("/api/sales", request);

        first.StatusCode.Should().Be(HttpStatusCode.Created);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        var a = await first.Content.ReadFromJsonAsync<ReceiptDto>();
        var b = await second.Content.ReadFromJsonAsync<ReceiptDto>();
        b!.SiNo.Should().Be(a!.SiNo);
        (await factory.WithDbAsync(db => db.Sales.CountAsync(s => s.Id == request.Id))).Should().Be(1);
        (await factory.WithDbAsync(db => db.StockMovements.CountAsync(m => m.RefId == request.Id))).Should().Be(6);
    }

    [Fact]
    public async Task CreateSale_ConsecutiveSales_SiNumbersAreGapFree()
    {
        var (cashier, _, _) = await OpenShiftAsync();
        var lines = await DesignLinesAsync(cashier);

        var bad = await cashier.PostAsJsonAsync("/api/sales", Sale(lines, 1m, 1000m));
        var first = await (await cashier.PostAsJsonAsync("/api/sales", Sale(lines, 836m, 836m))).Content.ReadFromJsonAsync<ReceiptDto>();
        var second = await (await cashier.PostAsJsonAsync("/api/sales", Sale(lines, 836m, 900m))).Content.ReadFromJsonAsync<ReceiptDto>();

        bad.StatusCode.Should().Be(HttpStatusCode.Conflict);
        first!.SiNo.Should().Be("00000001");
        second!.SiNo.Should().Be("00000002");
        var last = await cashier.GetFromJsonAsync<ReceiptDto>("/api/sales/last");
        last!.Id.Should().Be(second.Id);
    }

    [Fact]
    public async Task CreateSale_WrongExpectedTotal_Conflict()
    {
        var (cashier, _, _) = await OpenShiftAsync();

        var response = await cashier.PostAsJsonAsync("/api/sales", Sale(await DesignLinesAsync(cashier), 857m, 1000m));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateSale_CashBelowTotal_BadRequest()
    {
        var (cashier, _, _) = await OpenShiftAsync();

        var response = await cashier.PostAsJsonAsync("/api/sales", Sale(await DesignLinesAsync(cashier), 836m, 500m));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CreateSale_WithoutOpenShift_Conflict()
    {
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);

        var response = await cashier.PostAsJsonAsync("/api/sales", Sale(await DesignLinesAsync(cashier), 836m, 1000m));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CreateSale_CashierManualDiscountWithoutApproval_Forbidden()
    {
        var (cashier, _, _) = await OpenShiftAsync();
        var request = Sale(await DesignLinesAsync(cashier), 752.40m, 1000m) with
        {
            Discount = new DiscountRequest(DiscountKind.Manual, 0.10m, null, null, null),
        };

        var response = await cashier.PostAsJsonAsync("/api/sales", request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ApprovalToken_UsedTwice_SecondUseForbidden()
    {
        var (cashier, key, _) = await OpenShiftAsync();
        var lines = await DesignLinesAsync(cashier);
        var token = await ApprovalAsync(cashier, key, ApprovalAction.VoidLine, 16m);
        VoidedLineRequest[] voids = [new(lines[0].ProductId, 1, 16m, "Customer changed mind", token)];

        var first = await cashier.PostAsJsonAsync("/api/sales", Sale(lines, 836m, 1000m, voids));
        var second = await cashier.PostAsJsonAsync("/api/sales", Sale(lines, 836m, 1000m, voids));

        first.StatusCode.Should().Be(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        second.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var shiftId = (await cashier.GetFromJsonAsync<ShiftDto>("/api/shifts/current"))!.Id;
        var reading = await cashier.GetFromJsonAsync<XReadingDto>($"/api/shifts/{shiftId}/x-reading");
        reading!.VoidedLineCount.Should().Be(1);
        reading.TransactionCount.Should().Be(1);
    }

    [Fact]
    public async Task Approval_WrongPin_Forbidden()
    {
        var (cashier, key, _) = await OpenShiftAsync();
        var managerId = await factory.CounterUserIdAsync(key, PosApiFactory.ManagerName);

        var response = await cashier.PostAsJsonAsync("/api/approvals",
            new ApprovalRequest(ApprovalAction.VoidLine, managerId, "0000", null, null, null));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        // Reset the failure count so other tests keep a clean manager.
        await ApprovalAsync(cashier, key, ApprovalAction.Reprint);
    }

    [Fact]
    public async Task OpenShift_AlreadyOpen_Conflict()
    {
        var (cashier, _, _) = await OpenShiftAsync();

        var response = await cashier.PostAsJsonAsync("/api/shifts", new OpenShiftRequest { Counts = [] });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task CloseShift_ShortageAboveThreshold_NeedsApproval()
    {
        var (cashier, key, shift) = await OpenShiftAsync(1000m);
        var lines = await DesignLinesAsync(cashier);
        (await cashier.PostAsJsonAsync("/api/sales", Sale(lines, 836m, 1000m))).EnsureSuccessStatusCode();
        (await cashier.PostAsJsonAsync("/api/held-sales", new HoldSaleRequest
        {
            Id = Guid.NewGuid(),
            Lines = [new HeldLineDto(lines[0].ProductId, 1, null)],
            Total = 16m,
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        // Expected 1000 + 836 = 1836; counting 1800 is 36 short (threshold 20).
        var close = new CloseShiftRequest
        {
            Counts = [new DenominationCountDto(1000m, false, 1), new DenominationCountDto(100m, false, 8)],
            FloatLeft = 1000m,
        };

        var withoutToken = await cashier.PostAsJsonAsync($"/api/shifts/{shift.Id}/close", close);
        withoutToken.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var token = await ApprovalAsync(cashier, key, ApprovalAction.ShiftCloseShortage, 36m);
        var withToken = await cashier.PostAsJsonAsync($"/api/shifts/{shift.Id}/close", close with { ApprovalToken = token });

        withToken.StatusCode.Should().Be(HttpStatusCode.OK, await withToken.Content.ReadAsStringAsync());
        var result = await withToken.Content.ReadFromJsonAsync<CloseShiftResponse>();
        result!.CountedCash.Should().Be(1800m);
        result.Variance.Should().Be(-36m);
        result.Reading.ExpectedCash.Should().Be(1836m);
        result.Reading.CashSales.Should().Be(836m);
        result.Reading.FirstSiNo.Should().Be("00000001");
        result.Reading.Shift.Status.Should().Be(ShiftStatus.Closed);

        (await cashier.GetAsync("/api/shifts/current")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var lastClose = await cashier.GetFromJsonAsync<LastCloseDto>("/api/shifts/last-close");
        lastClose!.FloatLeft.Should().Be(1000m);
        (await factory.WithDbAsync(db => db.HeldSales.CountAsync(h => h.ShiftId == shift.Id))).Should().Be(0);
    }

    [Fact]
    public async Task CloseShift_SmallShortage_ClosesWithoutApproval()
    {
        var (cashier, _, shift) = await OpenShiftAsync(1000m);
        var close = new CloseShiftRequest
        {
            Counts = [new DenominationCountDto(100m, false, 9), new DenominationCountDto(20m, false, 4)],
            LooseCoins = 5m,
            FloatLeft = 985m,
        };

        var response = await cashier.PostAsJsonAsync($"/api/shifts/{shift.Id}/close", close);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadFromJsonAsync<CloseShiftResponse>())!.Variance.Should().Be(-15m);
    }
}
