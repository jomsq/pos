using Contracts.Common;
using Contracts.Sales;
using Contracts.Sync;
using FluentAssertions;
using Offline.Tests.Support;

namespace Offline.Tests;

public class SqliteLocalStoreTests
{
    [Fact]
    public async Task SaveCatalog_ThenRead_ReturnsCachedPieces()
    {
        using var db = new TempDb();
        await using var store = db.Open();

        await store.SaveCatalogAsync(TestCatalog.Snapshot(version: 7));

        (await store.GetCatalogVersionAsync()).Should().Be(7);
        (await store.GetProductAsync(TestCatalog.Pancit.Id))!.Name.Should().Be("Pancit Canton Original 60g");
        (await store.GetSettingsAsync())!.StoreName.Should().Be("MINI GROCERY");
        (await store.GetTerminalAsync())!.Code.Should().Be("T-02");
        (await store.GetPermissionsAsync()).Should().HaveCount(2);
        (await store.GetCustomersAsync()).Should().ContainSingle(c => c.Name == "Dealer Dan");
        (await store.GetApproverAsync(TestCatalog.ApproverId))!.DisplayName.Should().Be("Maria Manager");

        var scan = await store.GetProductByBarcodeAsync(TestCatalog.Pancit.Barcode!);
        scan!.Product.Id.Should().Be(TestCatalog.Pancit.Id);
        scan.QtyInBase.Should().Be(1m);

        (await store.LookupByNameAsync("coffee")).Should().ContainSingle(p => p.Id == TestCatalog.Coffee.Id);
    }

    [Fact]
    public async Task SaveCatalog_Delta_UpsertsChangedAndRemovesDeactivated()
    {
        using var db = new TempDb();
        await using var store = db.Open();
        await store.SaveCatalogAsync(TestCatalog.Snapshot(version: 1));

        var cheaperPancit = TestCatalog.Pancit with { RetailPrice = 15m };
        var delta = new CatalogSnapshotDto(
            2, DateTime.UtcNow, Full: false, TestCatalog.Terminal, TestCatalog.Settings, TestCatalog.Permissions,
            [cheaperPancit], [], [], [], RemovedProductIds: [TestCatalog.Softdrink.Id]);

        await store.SaveCatalogAsync(delta);

        (await store.GetProductAsync(TestCatalog.Pancit.Id))!.RetailPrice.Should().Be(15m);
        (await store.GetProductAsync(TestCatalog.Softdrink.Id)).Should().BeNull();
        (await store.GetProductAsync(TestCatalog.Coffee.Id)).Should().NotBeNull("a delta leaves untouched products in place");
        (await store.GetCatalogVersionAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Counters_IncrementGapFree_AndSeedIsIdempotent()
    {
        using var db = new TempDb();
        await using var store = db.Open();

        await store.SeedCountersAsync(nextSiNumber: 418, nextShiftNumber: 412);
        await store.SeedCountersAsync(nextSiNumber: 1, nextShiftNumber: 1); // must not move counters back

        (await store.NextSiNumberAsync()).Should().Be(418);
        (await store.NextSiNumberAsync()).Should().Be(419);
        (await store.NextSiNumberAsync()).Should().Be(420);
        (await store.NextShiftNumberAsync()).Should().Be(412);

        (await store.GetCountersAsync()).Should().Be(new CounterState(421, 413));
    }

    [Fact]
    public async Task Counters_AreDurableAcrossReopen()
    {
        using var db = new TempDb();
        await using (var store = db.Open())
        {
            await store.SeedCountersAsync(100, 5);
            (await store.NextSiNumberAsync()).Should().Be(100);
            (await store.NextSiNumberAsync()).Should().Be(101);
        }

        await using var reopened = db.Open();
        (await reopened.NextSiNumberAsync()).Should().Be(102, "the counter continues where it left off after a restart");
    }

    [Fact]
    public async Task Enqueue_ThenGetPending_ReturnsInSeqOrder()
    {
        using var db = new TempDb();
        await using var store = db.Open();

        var a = await store.EnqueueSaleAsync(SaleOp(), "Sale A", 100m, DateTime.UtcNow);
        var b = await store.EnqueueSaleAsync(SaleOp(), "Sale B", 200m, DateTime.UtcNow);
        var c = await store.EnqueueSaleAsync(SaleOp(), "Sale C", 300m, DateTime.UtcNow);

        a.Operation.Seq.Should().BeLessThan(b.Operation.Seq);
        b.Operation.Seq.Should().BeLessThan(c.Operation.Seq);

        var pending = await store.GetPendingAsync();
        pending.Select(p => p.Label).Should().Equal("Sale A", "Sale B", "Sale C");
    }

    [Fact]
    public async Task MarkDone_DropsOpFromPending()
    {
        using var db = new TempDb();
        await using var store = db.Open();
        var a = await store.EnqueueSaleAsync(SaleOp(), "Sale A", 100m, DateTime.UtcNow);
        await store.EnqueueSaleAsync(SaleOp(), "Sale B", 200m, DateTime.UtcNow);

        await store.MarkDoneAsync(a.Operation.ClientId);

        (await store.GetPendingAsync()).Select(p => p.Label).Should().Equal("Sale B");
    }

    [Fact]
    public async Task MarkRejected_SurfacesMessage_AndDropsFromPending()
    {
        using var db = new TempDb();
        await using var store = db.Open();
        var a = await store.EnqueueSaleAsync(SaleOp(), "Sale A", 100m, DateTime.UtcNow);

        await store.MarkRejectedAsync(a.Operation.ClientId, "SI number out of sequence; expected 5");

        (await store.GetPendingAsync()).Should().BeEmpty();
        (await store.GetRejectedMessagesAsync()).Should().ContainSingle()
            .Which.Should().Be("SI number out of sequence; expected 5");
    }

    [Fact]
    public async Task EnqueuedOp_SurvivesCrash_WhenNotMarked()
    {
        using var db = new TempDb();
        Guid clientId;
        await using (var store = db.Open())
        {
            var op = await store.EnqueueSaleAsync(SaleOp(), "Sale A", 100m, DateTime.UtcNow);
            clientId = op.Operation.ClientId;
            // simulate a crash: no MarkDone/MarkRejected, just drop the store
        }

        await using var reopened = db.Open();
        var pending = await reopened.GetPendingAsync();
        pending.Should().ContainSingle().Which.Operation.ClientId.Should().Be(clientId);
    }

    [Fact]
    public async Task PriceChanges_AddGetClear_RoundTrip()
    {
        using var db = new TempDb();
        await using var store = db.Open();

        await store.AddPriceChangesAsync([new PriceChangeDto(TestCatalog.Pancit.Id, "Pancit", "Retail", 16m, 17m)]);
        (await store.GetPriceChangesAsync()).Should().ContainSingle().Which.NewPrice.Should().Be(17m);

        await store.ClearPriceChangesAsync();
        (await store.GetPriceChangesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task GetApprovers_ReturnsIdNameRole_WithoutPinHash()
    {
        using var db = new TempDb();
        await using var store = db.Open();

        var owner = new ApproverPinDto(Guid.NewGuid(), "Olivia Owner", UserRole.Owner, "secret-owner-hash");
        var manager = new ApproverPinDto(Guid.NewGuid(), "Maria Manager", UserRole.Manager, "secret-manager-hash");
        var snapshot = TestCatalog.Snapshot() with { Approvers = [owner, manager] };
        await store.SaveCatalogAsync(snapshot);

        var approvers = await store.GetApproversAsync();

        approvers.Should().HaveCount(2);
        approvers.Should().ContainSingle(a => a.Id == owner.UserId && a.DisplayName == "Olivia Owner" && a.Role == UserRole.Owner);
        approvers.Should().ContainSingle(a => a.Id == manager.UserId && a.DisplayName == "Maria Manager" && a.Role == UserRole.Manager);

        // ApproverInfo has no hash field; the hash stays in the store for OfflinePin only.
        typeof(ApproverInfo).GetProperty("PinHash").Should().BeNull();
    }

    private static SyncOperationDto SaleOp() =>
        new(Guid.NewGuid(), Seq: 0, SyncOpKind.Sale, Sale: new CreateSaleRequest
        {
            Id = Guid.NewGuid(),
            Lines = [new SaleLineRequest(TestCatalog.Pancit.Id, 1, null)],
            Payments = [new PaymentRequest(PaymentMethod.Cash, 16m, 20m, null, null, null)],
        });
}
