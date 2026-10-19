using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using FluentAssertions;
using Pricing;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class ZReadingTests(PosApiFactory factory)
{
    [Fact]
    public async Task RunZ_WithOpenShift_Conflict()
    {
        var counter = await factory.OpenCounterAsync();
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PostAsJsonAsync("/api/z-readings", new RunZReadingRequest(counter.TerminalId, null));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var preview = await owner.GetFromJsonAsync<ZReadingDto>($"/api/z-readings/preview?terminalId={counter.TerminalId}");
        preview!.IsPreview.Should().BeTrue();
        preview.ZCounter.Should().Be(1);
    }

    [Fact]
    public async Task RunZ_TwoReadings_CountersAccumulatedSalesAndDocumentRanges()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 100, cost: 10m, retail: 20m));
        var counter = await factory.OpenCounterAsync();
        await counter.Cashier.SellAtAsync(product.Id, 3, 20m); // SI 1: 60
        await counter.Cashier.SellAtAsync(product.Id, 2, 20m); // SI 2: 40
        await counter.Cashier.CloseShiftAsync(counter.Shift.Id, 1100m);

        // The cashier's EndOfDay is Pin: no token is 403, a manager's PIN runs it.
        (await counter.Cashier.PostAsJsonAsync("/api/z-readings", new RunZReadingRequest(null, null)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var token = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.EndOfDay);
        var first = await (await counter.Cashier.PostAsJsonAsync("/api/z-readings", new RunZReadingRequest(null, token)))
            .ReadAsync<ZReadingDto>(HttpStatusCode.Created);

        first.IsPreview.Should().BeFalse();
        first.ZCounter.Should().Be(1);
        first.ResetCounter.Should().Be(0);
        first.BeginSiNo.Should().Be("00000001");
        first.EndSiNo.Should().Be("00000002");
        first.BeginReturnNo.Should().BeNull();
        first.TransactionCount.Should().Be(2);
        first.ShiftCount.Should().Be(1);
        first.GrossAmount.Should().Be(100m);
        first.NetAmount.Should().Be(100m);
        first.PreviousAccumulatedSales.Should().Be(0m);
        first.PresentAccumulatedSales.Should().Be(100m);
        first.OpeningFund.Should().Be(1000m);
        first.CashInDrawer.Should().Be(1100m);
        first.ShortOver.Should().Be(0m);
        first.Payments.Should().HaveCount(4).And.ContainSingle(p => p.Method == PaymentMethod.Cash && p.Count == 2 && p.Amount == 100m);
        first.Refunds.Should().HaveCount(4).And.OnlyContain(p => p.Count == 0);
        first.ApprovedByName.Should().Be(PosApiFactory.ManagerName);
        first.Header.PtuNo.Should().Be("PTU-TEST");
        first.StartAt.Should().Be(counter.Shift.OpenedAt);

        // Nothing has happened since: a second reading today is refused.
        var again = await owner.PostAsJsonAsync("/api/z-readings", new RunZReadingRequest(counter.TerminalId, null));
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var shift = await counter.Cashier.OpenShiftAsync(500m);
        var third = await counter.Cashier.SellAtAsync(product.Id, 10, 20m); // SI 3: 200
        var lineId = (await counter.Cashier.SaleDetailAsync(third.Id)).Lines.Single().SaleLineId;
        var (manager, _) = await factory.PinClientAsync(counter.Key, PosApiFactory.ManagerName, PosApiFactory.ManagerPin);
        (await manager.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(third.Id, lineId, 1, 20m))).StatusCode.Should().Be(HttpStatusCode.Created);
        (await manager.PostAsJsonAsync("/api/paid-outs", new CreatePaidOutRequest(Guid.NewGuid(), 30m, "Ice delivery", null)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await counter.Cashier.CloseShiftAsync(shift.Id, 500m + 200m - 20m - 30m);

        var second = await (await owner.PostAsJsonAsync("/api/z-readings", new RunZReadingRequest(counter.TerminalId, null)))
            .ReadAsync<ZReadingDto>(HttpStatusCode.Created);

        second.ZCounter.Should().Be(2);
        second.BeginSiNo.Should().Be("00000003");
        second.EndSiNo.Should().Be("00000003");
        second.BeginReturnNo.Should().Be("00000001");
        second.EndReturnNo.Should().Be("00000001");
        second.ReturnCount.Should().Be(1);
        second.LessReturn.Should().Be(20m);
        second.NetAmount.Should().Be(180m);
        second.PreviousAccumulatedSales.Should().Be(100m);
        second.PresentAccumulatedSales.Should().Be(280m);
        second.PaidOuts.Should().Be(30m);
        second.OpeningFund.Should().Be(500m);
        second.Refunds.Should().ContainSingle(r => r.Method == PaymentMethod.Cash && r.Count == 1 && r.Amount == 20m);
        second.CreatedByName.Should().Be("Owner");

        var list = await owner.GetFromJsonAsync<PagedResult<ZReadingListItemDto>>($"/api/z-readings?terminalId={counter.TerminalId}");
        list!.Items.Select(z => z.ZCounter).Should().Equal(2, 1);

        var reprint = await (await owner.PostAsync($"/api/z-readings/{first.Id}/reprint", null)).ReadAsync<ZReadingDto>(HttpStatusCode.OK);
        reprint.ReprintCount.Should().Be(1);
        reprint.NetAmount.Should().Be(first.NetAmount);
        var stored = await owner.GetFromJsonAsync<ZReadingDto>($"/api/z-readings/{second.Id}");
        stored!.PresentAccumulatedSales.Should().Be(280m);
    }

    [Fact]
    public async Task PreviewZ_SeniorAndPwdSales_AreSplitByIdType()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 100, cost: 50m, retail: 100m));
        var counter = await factory.OpenCounterAsync();

        var cart = CartCalculator.Calculate([new CartLineInput(1, 100m, 100m, true, false, false)],
            new DiscountInput(DiscountKind.ScPwd), PricingRates.Default);
        var senior = await counter.Cashier.SellAtAsync(product.Id, 1, 100m,
            new DiscountRequest(DiscountKind.ScPwd, null, "SC-1", "Lola Nena", null, ScPwdType.Senior), cart.Total);
        await counter.Cashier.SellAtAsync(product.Id, 1, 100m,
            new DiscountRequest(DiscountKind.ScPwd, null, "PWD-1", "Juan", null, ScPwdType.Pwd), cart.Total);
        await counter.Cashier.SellAtAsync(product.Id, 1, 100m,
            new DiscountRequest(DiscountKind.ScPwd, null, "OLD-1", "Old app", null), cart.Total);

        senior.DiscountIdType.Should().Be(ScPwdType.Senior);
        var preview = await counter.Cashier.GetFromJsonAsync<ZReadingDto>("/api/z-readings/preview");

        preview!.IsPreview.Should().BeTrue();
        preview.SeniorCount.Should().Be(1);
        preview.PwdCount.Should().Be(1);
        preview.SeniorDiscount.Should().Be(cart.DiscountAmount);
        preview.PwdDiscount.Should().Be(cart.DiscountAmount);
        preview.ScPwdUnspecifiedDiscount.Should().Be(cart.DiscountAmount);
        preview.SeniorVatExemption.Should().Be(cart.LessVat);
        preview.PwdVatExemption.Should().Be(cart.LessVat);
        preview.ScPwdUnspecifiedVatExemption.Should().Be(cart.LessVat);
        preview.LessVatAdjustment.Should().Be(3 * cart.LessVat);
        preview.GrossAmount.Should().Be(300m);
        preview.NetAmount.Should().Be(3 * cart.Total);
    }

    [Fact]
    public async Task CloseShift_ThenSale_Conflict_AndARacingSaleIsEitherCountedOrRejected()
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateProductAsync(InventoryData.Product(stock: 100, cost: 10m, retail: 20m));

        var counter = await factory.OpenCounterAsync();
        await counter.Cashier.CloseShiftAsync(counter.Shift.Id, 1000m);
        var late = await counter.Cashier.PostAsJsonAsync("/api/sales", new CreateSaleRequest
        {
            Id = Guid.NewGuid(),
            Lines = [new SaleLineRequest(product.Id, 1, null)],
            Payments = [new PaymentRequest(PaymentMethod.Cash, 20m, 20m, null, null, null)],
            ExpectedTotal = 20m,
        });
        late.StatusCode.Should().Be(HttpStatusCode.Conflict);

        for (var i = 0; i < 5; i++)
        {
            var shift = await counter.Cashier.OpenShiftAsync(1000m);
            var sale = counter.Cashier.PostAsJsonAsync("/api/sales", new CreateSaleRequest
            {
                Id = Guid.NewGuid(),
                Lines = [new SaleLineRequest(product.Id, 1, null)],
                Payments = [new PaymentRequest(PaymentMethod.Cash, 20m, 20m, null, null, null)],
                ExpectedTotal = 20m,
            });
            // Counting the float plus the sale: never short, whichever lands first.
            var close = counter.Cashier.PostAsJsonAsync($"/api/shifts/{shift.Id}/close", new CloseShiftRequest { Counts = [], LooseCoins = 1020m });
            await Task.WhenAll(sale, close);
            var saleResponse = await sale;

            var closed = await (await close).ReadAsync<CloseShiftResponse>(HttpStatusCode.OK);
            if (saleResponse.StatusCode == HttpStatusCode.Created)
            {
                closed.Reading.TransactionCount.Should().Be(1);
                closed.Reading.ExpectedCash.Should().Be(1020m);
            }
            else
            {
                saleResponse.StatusCode.Should().Be(HttpStatusCode.Conflict);
                closed.Reading.TransactionCount.Should().Be(0);
            }
        }
    }

    [Fact]
    public async Task XReading_OtherCounter_ForbiddenButBackOfficeAllowed()
    {
        var counter = await factory.OpenCounterAsync();
        var other = await factory.OpenCounterAsync();
        using var owner = await factory.OwnerClientAsync();

        (await other.Cashier.GetAsync($"/api/shifts/{counter.Shift.Id}/x-reading")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await counter.Cashier.GetAsync($"/api/shifts/{counter.Shift.Id}/x-reading")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await owner.GetAsync($"/api/shifts/{counter.Shift.Id}/x-reading")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await other.Cashier.GetAsync($"/api/paid-outs?shiftId={counter.Shift.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
