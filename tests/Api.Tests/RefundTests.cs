using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Contracts.Common;
using Contracts.Inventory;
using Contracts.Sales;
using Contracts.Shifts;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class RefundTests(PosApiFactory factory)
{
    /// <summary>24 cans of sardines at the Wholesale 1 price (25.50): 612.00 in cash.</summary>
    private async Task<(Phase3Data.Counter Counter, Guid ProductId, ReceiptDto Sale, Guid LineId)> SoldSardinesAsync(params PaymentRequest[] otherPayments)
    {
        using var owner = await factory.OwnerClientAsync();
        var product = await owner.CreateSardinesAsync();
        var counter = await factory.OpenCounterAsync();
        var sale = await counter.Cashier.SellAtAsync(product.Id, 24, 25.50m, otherPayments: otherPayments);
        var detail = await counter.Cashier.SaleDetailAsync(sale.Id);
        return (counter, product.Id, sale, detail.Lines.Single().SaleLineId);
    }

    [Fact]
    public async Task CreateRefund_DesignCase_TwoOfTwentyFourSardinesGiveBack51AndReturnToStock()
    {
        var (counter, productId, sale, lineId) = await SoldSardinesAsync();
        var token = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.Refund, 51m, sale.Id.ToString());
        var request = Phase3Data.Refund(sale.Id, lineId, 2, 51m, token);

        var refund = await (await counter.Cashier.PostAsJsonAsync("/api/refunds", request)).ReadAsync<RefundDto>(HttpStatusCode.Created);

        refund.Number.Should().Be("00000001");
        refund.SiNo.Should().Be(sale.SiNo);
        refund.Totals.Total.Should().Be(51.00m);
        refund.Totals.VatableSales.Should().Be(45.54m);
        refund.Totals.VatAmount.Should().Be(5.46m);
        refund.Lines.Should().ContainSingle(l => l.Qty == 2 && l.UnitPrice == 25.50m && l.Amount == 51m && l.TierName == "Wholesale 1");
        refund.ApprovedByName.Should().Be(PosApiFactory.ManagerName);
        refund.Header.PtuNo.Should().Be("PTU-TEST");

        // Repeat with the same id: the same refund, nothing new.
        var repeat = await (await counter.Cashier.PostAsJsonAsync("/api/refunds", request)).ReadAsync<RefundDto>(HttpStatusCode.OK);
        repeat.Number.Should().Be(refund.Number);
        (await factory.WithDbAsync(db => db.Refunds.CountAsync(r => r.SaleId == sale.Id))).Should().Be(1);

        using var owner = await factory.OwnerClientAsync();
        var movements = await owner.MovementsAsync(productId);
        movements.Should().ContainSingle(m => m.Type == MovementType.Return)
            .Which.Should().Match<StockMovementDto>(m => m.RefNo == "RF 00000001" && m.QtyIn == 2);
        (await owner.GetProductAsync(productId)).StockOnHand.Should().Be(500 - 24 + 2);

        var detail = await counter.Cashier.SaleDetailAsync(sale.Id);
        detail.Lines.Single().QtyRefunded.Should().Be(2);
        detail.RefundedSoFar.Total.Should().Be(51m);
        detail.VatRate.Should().Be(0.12m);
        detail.Methods.Should().ContainSingle(m => m.Method == PaymentMethod.Cash && m.Paid == 612m && m.Refunded == 51m);
        detail.Refunds.Should().ContainSingle(r => r.Id == refund.Id);

        var reprint = await (await counter.Cashier.PostAsync($"/api/refunds/{refund.Id}/reprint", null)).ReadAsync<RefundDto>(HttpStatusCode.OK);
        reprint.Id.Should().Be(refund.Id);
        (await factory.WithDbAsync(db => db.Refunds.Where(r => r.Id == refund.Id).Select(r => r.ReprintCount).SingleAsync())).Should().Be(1);
        (await factory.WithDbAsync(db => db.SaleLines.Where(l => l.Id == lineId).Select(l => l.UnitCost).SingleAsync())).Should().Be(22.80m);
    }

    [Fact]
    public async Task CreateRefund_QtyOverRemaining_BadRequest()
    {
        var (counter, _, sale, lineId) = await SoldSardinesAsync();
        var first = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.Refund, 51m, sale.Id.ToString());
        (await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m, first)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var response = await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 23, 561m, null));

        var problem = await response.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest);
        problem.Errors.Should().ContainKey("lines[0].qty");
    }

    [Fact]
    public async Task CreateRefund_UnknownLineOrWrongExpectedTotal_BadRequestOrConflict()
    {
        var (counter, _, sale, lineId) = await SoldSardinesAsync();

        var unknown = await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, Guid.NewGuid(), 1, 25.50m));
        (await unknown.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("lines[0].saleLineId");

        var wrong = await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 54m));
        var problem = await wrong.ReadAsync<ProblemDetails>(HttpStatusCode.Conflict);
        problem.Detail.Should().Contain("51.00");
    }

    [Fact]
    public async Task CreateRefund_TokenForOtherSaleOrLowerAmount_Forbidden()
    {
        var (counter, _, sale, lineId) = await SoldSardinesAsync();

        var none = await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m));
        none.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var otherSale = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.Refund, 51m, Guid.NewGuid().ToString());
        (await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m, otherSale)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var lower = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.Refund, 40m, sale.Id.ToString());
        (await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m, lower)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var right = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.Refund, 51m, sale.Id.ToString());
        (await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m, right)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task CreateRefund_NonCashMethods_CappedByWhatTheyPaidAndNeedReferences()
    {
        var (counter, _, sale, lineId) = await SoldSardinesAsync(
            new PaymentRequest(PaymentMethod.GCash, 100m, null, Phase3Data.WalletReference(), null, null));
        var managerKey = counter.Key;
        var (manager, _) = await factory.PinClientAsync(managerKey, PosApiFactory.ManagerName, PosApiFactory.ManagerPin);

        var noReference = await manager.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m, method: PaymentMethod.GCash));
        (await noReference.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("referenceNo");

        var shortCard = await manager.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m, method: PaymentMethod.Card, reference: "123"));
        (await shortCard.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("referenceNo");

        var maya = await manager.PostAsJsonAsync("/api/refunds",
            Phase3Data.Refund(sale.Id, lineId, 2, 51m, method: PaymentMethod.Maya, reference: Phase3Data.WalletReference()));
        (await maya.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("method");

        var gcash = await manager.PostAsJsonAsync("/api/refunds",
            Phase3Data.Refund(sale.Id, lineId, 2, 51m, method: PaymentMethod.GCash, reference: Phase3Data.WalletReference()));
        var refund = await gcash.ReadAsync<RefundDto>(HttpStatusCode.Created);
        refund.Method.Should().Be(PaymentMethod.GCash);
        refund.ApprovedByName.Should().Be(PosApiFactory.ManagerName);

        // 100 paid by GCash, 51 already back: another 51 doesn't fit.
        var over = await manager.PostAsJsonAsync("/api/refunds",
            Phase3Data.Refund(sale.Id, lineId, 2, 51m, method: PaymentMethod.GCash, reference: Phase3Data.WalletReference()));
        (await over.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("method");

        var detail = await manager.SaleDetailAsync(sale.Id);
        detail.Methods.Should().ContainSingle(m => m.Method == PaymentMethod.GCash && m.Paid == 100m && m.Refunded == 51m);

        var reading = await manager.GetFromJsonAsync<XReadingDto>($"/api/shifts/{counter.Shift.Id}/x-reading");
        reading!.RefundCount.Should().Be(1);
        reading.NonCashRefunds.Should().Be(51m);
        reading.CashRefunds.Should().Be(0m);
    }

    [Fact]
    public async Task CreateRefund_BackOfficeWithoutCounter_BadRequest()
    {
        var (_, _, sale, lineId) = await SoldSardinesAsync();
        using var owner = await factory.OwnerClientAsync();

        var response = await owner.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m));

        (await response.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("terminal");
    }

    [Fact]
    public async Task CashRefundAndPaidOut_ReduceExpectedCash()
    {
        var (counter, _, sale, lineId) = await SoldSardinesAsync();
        var refundToken = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.Refund, 51m, sale.Id.ToString());
        (await counter.Cashier.PostAsJsonAsync("/api/refunds", Phase3Data.Refund(sale.Id, lineId, 2, 51m, refundToken, returnToStock: false)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var paidOut = new CreatePaidOutRequest(Guid.NewGuid(), 100m, "Ice delivery", null);
        (await counter.Cashier.PostAsJsonAsync("/api/paid-outs", paidOut)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var lowToken = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.PaidOut, 50m);
        (await counter.Cashier.PostAsJsonAsync("/api/paid-outs", paidOut with { ApprovalToken = lowToken }))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var token = await factory.ApprovalAsync(counter.Cashier, counter.Key, ApprovalAction.PaidOut, 100m);
        var created = await (await counter.Cashier.PostAsJsonAsync("/api/paid-outs", paidOut with { ApprovalToken = token }))
            .ReadAsync<PaidOutDto>(HttpStatusCode.Created);
        created.ApprovedByName.Should().Be(PosApiFactory.ManagerName);
        created.ShiftId.Should().Be(counter.Shift.Id);

        // Idempotent: the same id again is the same paid-out.
        (await (await counter.Cashier.PostAsJsonAsync("/api/paid-outs", paidOut)).ReadAsync<PaidOutDto>(HttpStatusCode.OK)).Id.Should().Be(created.Id);
        var list = await counter.Cashier.GetFromJsonAsync<List<PaidOutDto>>("/api/paid-outs");
        list.Should().ContainSingle(p => p.Id == created.Id && p.Description == "Ice delivery");

        var reading = await counter.Cashier.GetFromJsonAsync<XReadingDto>($"/api/shifts/{counter.Shift.Id}/x-reading");
        reading!.CashSales.Should().Be(612m);
        reading.CashRefunds.Should().Be(51m);
        reading.PaidOuts.Should().Be(100m);
        reading.RefundCount.Should().Be(1);
        reading.RefundTotal.Should().Be(51m);
        reading.NonCashRefunds.Should().Be(0m);
        reading.ExpectedCash.Should().Be(1000m + 612m - 51m - 100m);
    }

    [Fact]
    public async Task CreatePaidOut_MoreThanTheDrawer_BadRequest()
    {
        var counter = await factory.OpenCounterAsync(openingFloat: 1000m);
        var (manager, _) = await factory.PinClientAsync(counter.Key, PosApiFactory.ManagerName, PosApiFactory.ManagerPin);

        var response = await manager.PostAsJsonAsync("/api/paid-outs", new CreatePaidOutRequest(Guid.NewGuid(), 1000.01m, "Too much", null));

        (await response.ReadAsync<ValidationProblemDetails>(HttpStatusCode.BadRequest)).Errors.Should().ContainKey("amount");
        (await manager.PostAsJsonAsync("/api/paid-outs", new CreatePaidOutRequest(Guid.NewGuid(), 1000m, "All of it", null)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task SalesHistory_CounterSeesOwnSales_SiSearchAcceptsEveryFormat()
    {
        var (counter, _, sale, _) = await SoldSardinesAsync();
        var other = await factory.OpenCounterAsync();
        await other.Cashier.SellAtAsync((await counter.Cashier.SaleDetailAsync(sale.Id)).Lines[0].ProductId, 1, 27m);

        foreach (var siNo in new[] { "1", "00000001", "SI 00000001", "SI-00000001" })
        {
            var page = await counter.Cashier.GetFromJsonAsync<PagedResult<SaleListItemDto>>($"/api/sales?siNo={Uri.EscapeDataString(siNo)}");
            page!.Items.Should().ContainSingle().Which.Id.Should().Be(sale.Id, siNo);
        }

        var mine = await counter.Cashier.GetFromJsonAsync<PagedResult<SaleListItemDto>>($"/api/sales?terminalId={other.TerminalId}");
        mine!.Items.Should().OnlyContain(s => s.TerminalId == counter.TerminalId);
        mine.Items.Single().Methods.Should().Equal(PaymentMethod.Cash);
        mine.Items.Single().Total.Should().Be(612m);

        var otherSale = (await other.Cashier.GetFromJsonAsync<PagedResult<SaleListItemDto>>("/api/sales"))!.Items.Single();
        (await counter.Cashier.GetAsync($"/api/sales/{otherSale.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var owner = await factory.OwnerClientAsync();
        var backOffice = await owner.GetFromJsonAsync<PagedResult<SaleListItemDto>>($"/api/sales?terminalId={other.TerminalId}");
        backOffice!.Items.Should().ContainSingle(s => s.Id == otherSale.Id);
        (await owner.GetAsync("/api/sales?siNo=SI")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
