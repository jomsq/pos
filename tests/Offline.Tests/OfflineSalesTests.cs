using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using FluentAssertions;
using Offline.Tests.Support;

namespace Offline.Tests;

public class OfflineSalesTests
{
    private static readonly Guid CashierId = Guid.Parse("55555555-0000-0000-0000-000000000005");

    [Fact]
    public async Task OpenShift_AssignsNumber_AndBecomesCurrent()
    {
        await using var store = await SeededStoreAsync();
        var sales = new OfflineSales(store, new FixedClock());

        var shift = await sales.OpenShiftAsync(OpenFloat(2000m));

        shift.Number.Should().Be(412);
        shift.OpeningFloat.Should().Be(2000m);
        shift.Status.Should().Be(ShiftStatus.Open);
        shift.CashierName.Should().Be("Ana R.");
        (await sales.GetCurrentShiftAsync())!.Id.Should().Be(shift.Id);
    }

    [Fact]
    public async Task RecordSale_IsIdempotentOnId()
    {
        await using var store = await SeededStoreAsync();
        var sales = new OfflineSales(store, new FixedClock());
        await sales.OpenShiftAsync(OpenFloat(2000m));

        var request = SaleOf(TestCatalog.Pancit, cash: 16m, tendered: 20m);
        var first = await sales.RecordSaleAsync(request);
        var second = await sales.RecordSaleAsync(request);

        second.Should().BeEquivalentTo(first);
        second.SiNo.Should().Be(first.SiNo, "a repeat must not burn a new SI number");

        // A genuinely new sale still gets the next gap-free SI.
        var next = await sales.RecordSaleAsync(SaleOf(TestCatalog.Coffee, 14m, 20m));
        next.SiNo.Should().Be("00000419");
        first.SiNo.Should().Be("00000418");
    }

    [Fact]
    public async Task Open_ThenSales_LocalXReading_ExpectedCashAndSiRange()
    {
        await using var store = await SeededStoreAsync();
        var sales = new OfflineSales(store, new FixedClock());
        var shift = await sales.OpenShiftAsync(OpenFloat(1000m));

        await sales.RecordSaleAsync(SaleOf(TestCatalog.Pancit, 16m, 20m));
        await sales.RecordSaleAsync(SaleOf(TestCatalog.Coffee, 14m, 20m));
        await sales.RecordSaleAsync(SaleOf(TestCatalog.Sardines, 27m, 50m));

        var reading = await sales.GetLocalXReadingAsync(shift.Id);

        reading.TransactionCount.Should().Be(3);
        reading.CashSales.Should().Be(57m); // 16 + 14 + 27
        reading.ExpectedCash.Should().Be(1057m); // float 1000 + cash sales 57
        reading.FirstSiNo.Should().Be("00000418");
        reading.LastSiNo.Should().Be("00000420");
        reading.Payments.Should().HaveCount(4); // all methods represented
        reading.Payments.Single(p => p.Method == PaymentMethod.Cash).Count.Should().Be(3);
    }

    [Fact]
    public async Task CloseShift_ComputesVariance_AndClearsShift()
    {
        await using var store = await SeededStoreAsync();
        var sales = new OfflineSales(store, new FixedClock());
        var shift = await sales.OpenShiftAsync(OpenFloat(1000m));
        await sales.RecordSaleAsync(SaleOf(TestCatalog.Pancit, 16m, 20m));

        // Expected cash = 1000 + 16 = 1016; count 1010 → shortage of 6.
        var close = new CloseShiftRequest
        {
            Counts = [new DenominationCountDto(1000m, false, 1), new DenominationCountDto(10m, true, 1)],
            LooseCoins = 0m,
            FloatLeft = 1000m,
        };

        var response = await sales.CloseShiftAsync(shift.Id, close);

        response.CountedCash.Should().Be(1010m);
        response.Variance.Should().Be(-6m);
        (await sales.GetCurrentShiftAsync()).Should().BeNull("closing clears the open local shift");
    }

    [Fact]
    public async Task HoldAndDelete_RoundTrip()
    {
        await using var store = await SeededStoreAsync();
        var sales = new OfflineSales(store, new FixedClock());
        await sales.OpenShiftAsync(OpenFloat(1000m));

        var held1 = await sales.HoldSaleAsync(Hold(TestCatalog.Pancit, 3));
        var held2 = await sales.HoldSaleAsync(Hold(TestCatalog.Coffee, 2));

        held1.Code.Should().Be("H-1");
        held2.Code.Should().Be("H-2");
        held1.HeldByName.Should().Be("Ana R.");
        (await sales.GetHeldSalesAsync()).Should().HaveCount(2);

        await sales.DeleteHeldSaleAsync(held1.Id);
        (await sales.GetHeldSalesAsync()).Select(h => h.Id).Should().Equal(held2.Id);
    }

    [Fact]
    public async Task GetLastReceipt_ReturnsMostRecentSale()
    {
        await using var store = await SeededStoreAsync();
        var sales = new OfflineSales(store, new FixedClock());
        await sales.OpenShiftAsync(OpenFloat(1000m));

        await sales.RecordSaleAsync(SaleOf(TestCatalog.Pancit, 16m, 20m));
        var last = await sales.RecordSaleAsync(SaleOf(TestCatalog.Coffee, 14m, 20m));

        (await sales.GetLastReceiptAsync())!.Id.Should().Be(last.Id);
    }

    [Fact]
    public async Task RecordSale_WithoutOpenShift_Throws()
    {
        await using var store = await SeededStoreAsync();
        var sales = new OfflineSales(store, new FixedClock());

        var act = () => sales.RecordSaleAsync(SaleOf(TestCatalog.Pancit, 16m, 20m));
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // --- helpers ------------------------------------------------------------

    private static async Task<SqliteLocalStore> SeededStoreAsync()
    {
        var store = new SqliteLocalStore($"file:sales-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await store.SaveCatalogAsync(TestCatalog.Snapshot());
        await store.SeedCountersAsync(nextSiNumber: 418, nextShiftNumber: 412);
        await store.SetCashierAsync(CashierId, "Ana R.");
        return store;
    }

    private static OpenShiftRequest OpenFloat(decimal amount) => new()
    {
        Counts = [new DenominationCountDto(amount, false, 1)],
        LooseCoins = 0m,
    };

    private static CreateSaleRequest SaleOf(Contracts.Catalog.CounterProductDto product, decimal cash, decimal tendered) => new()
    {
        Id = Guid.NewGuid(),
        CustomerType = CustomerType.Retail,
        Lines = [new SaleLineRequest(product.Id, 1, null)],
        Payments = [new PaymentRequest(PaymentMethod.Cash, cash, tendered, null, null, null)],
        ExpectedTotal = cash,
    };

    private static HoldSaleRequest Hold(Contracts.Catalog.CounterProductDto product, decimal qty) => new()
    {
        Id = Guid.NewGuid(),
        CustomerType = CustomerType.Retail,
        Lines = [new HeldLineDto(product.Id, qty, null)],
        Total = product.RetailPrice * qty,
    };

    private sealed class FixedClock : IOfflineClock
    {
        public DateTime UtcNow { get; } = new(2026, 10, 19, 8, 0, 0, DateTimeKind.Utc);
    }
}
