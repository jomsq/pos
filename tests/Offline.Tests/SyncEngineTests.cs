using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Sync;
using FluentAssertions;
using Offline.Tests.Support;
using UI.Platform;

namespace Offline.Tests;

public class SyncEngineTests
{
    private static readonly SyncEngineOptions NoLoop = new() { AutoSyncInterval = null };

    [Fact]
    public async Task SyncNow_Offline_SetsOfflinePhase_AndMarksNothing()
    {
        await using var store = await SeededStoreAsync();
        await EnqueueSalesAsync(store, 3);
        var server = new FakeServer();
        await using var engine = NewEngine(store, server, online: false);

        await engine.SyncNowAsync();

        engine.State.Phase.Should().Be(SyncPhase.Offline);
        engine.State.PendingCount.Should().Be(3);
        engine.State.LastSyncAt.Should().BeNull();
        server.PostedBatches.Should().BeEmpty();
    }

    [Fact]
    public async Task SyncNow_Online_PostsFifo_AcceptedMarksDone_PendingZero_LastSyncSet()
    {
        await using var store = await SeededStoreAsync();
        var ops = await EnqueueSalesAsync(store, 3);
        var server = new FakeServer(); // accepts everything
        await using var engine = NewEngine(store, server, online: true);

        await engine.SyncNowAsync();

        server.PostedBatches.Should().ContainSingle();
        server.PostedBatches[0].Select(o => o.Seq).Should().BeInAscendingOrder("ops drain FIFO");
        server.PostedBatches[0].Select(o => o.ClientId).Should().Equal(ops);

        engine.State.PendingCount.Should().Be(0);
        engine.State.Phase.Should().Be(SyncPhase.Idle);
        engine.State.LastSyncAt.Should().NotBeNull();
        (await engine.GetPendingAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task SyncNow_RejectedOp_SurfacesMessage_AndStaysOutOfPending()
    {
        await using var store = await SeededStoreAsync();
        var ops = await EnqueueSalesAsync(store, 2);
        var server = new FakeServer { Reject = { [ops[1]] = "SI number out of sequence; expected 420" } };
        await using var engine = NewEngine(store, server, online: true);

        await engine.SyncNowAsync();

        engine.State.PendingCount.Should().Be(0);
        engine.State.RejectedMessages.Should().ContainSingle()
            .Which.Should().Be("SI number out of sequence; expected 420");
    }

    [Fact]
    public async Task SyncNow_CatalogPriceChange_RaisesPriceChange_ThenAcknowledgeClears()
    {
        await using var store = await SeededStoreAsync();
        var newProducts = TestCatalog.AllProducts
            .Select(p => p.Id == TestCatalog.Pancit.Id ? p with { RetailPrice = 17m } : p)
            .ToList();
        var server = new FakeServer { Catalog = TestCatalog.Snapshot(version: 2, products: newProducts) };
        await using var engine = NewEngine(store, server, online: true);

        await engine.SyncNowAsync();

        engine.State.PriceChanges.Should().ContainSingle(c => c.ProductId == TestCatalog.Pancit.Id
            && c.Scope == "Retail" && c.OldPrice == 16m && c.NewPrice == 17m);

        engine.AcknowledgePriceChanges();
        engine.State.PriceChanges.Should().BeEmpty();
    }

    [Fact]
    public async Task SyncNow_ResendAfterPartialSuccess_HandlesAlreadyApplied()
    {
        await using var store = await SeededStoreAsync();
        var ops = await EnqueueSalesAsync(store, 2);

        // First round: only the first op is accepted; the second returns no result (server hiccup) and stays pending.
        var server = new FakeServer { OmitResultFor = { ops[1] } };
        await using var engine = NewEngine(store, server, online: true);
        await engine.SyncNowAsync();
        engine.State.PendingCount.Should().Be(1);

        // Second round: the first op is re-sent and comes back AlreadyApplied; the second now succeeds.
        server.OmitResultFor.Clear();
        server.AlreadyApplied.Add(ops[0]);
        await engine.SyncNowAsync();

        engine.State.PendingCount.Should().Be(0);
        (await engine.GetPendingAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Initialize_WithCachedCatalog_SetsCatalogReady()
    {
        await using var store = await SeededStoreAsync();
        var server = new FakeServer();
        await using var engine = NewEngine(store, server, online: false);

        await engine.InitializeAsync();

        engine.State.CatalogReady.Should().BeTrue();
    }

    // --- helpers ------------------------------------------------------------

    private static async Task<SqliteLocalStore> SeededStoreAsync()
    {
        var store = new SqliteLocalStore($"file:engine-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await store.SaveCatalogAsync(TestCatalog.Snapshot());
        return store;
    }

    private static async Task<List<Guid>> EnqueueSalesAsync(SqliteLocalStore store, int count)
    {
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            var clientId = Guid.NewGuid();
            var op = new SyncOperationDto(clientId, Seq: 0, SyncOpKind.Sale, Sale: new CreateSaleRequest
            {
                Id = clientId,
                Lines = [new SaleLineRequest(TestCatalog.Pancit.Id, 1, null)],
                Payments = [new PaymentRequest(PaymentMethod.Cash, 16m, 20m, null, null, null)],
                SiNumber = 418 + i,
            });
            await store.EnqueueSaleAsync(op, $"SI {418 + i}", 16m, DateTime.UtcNow);
            ids.Add(clientId);
        }

        return ids;
    }

    private static SyncEngine NewEngine(ILocalStore store, FakeServer server, bool online) =>
        new(store, server.PullCatalogAsync, server.PostBatchAsync, new FixedClock(), _ => Task.FromResult(online), NoLoop);

    private sealed class FixedClock : IOfflineClock
    {
        public DateTime UtcNow { get; } = new(2026, 10, 19, 8, 0, 0, DateTimeKind.Utc);
    }

    private sealed class FakeServer
    {
        public CatalogSnapshotDto? Catalog { get; set; }
        public Dictionary<Guid, string> Reject { get; } = new();
        public HashSet<Guid> AlreadyApplied { get; } = new();
        public HashSet<Guid> OmitResultFor { get; } = new();
        public List<IReadOnlyList<SyncOperationDto>> PostedBatches { get; } = new();

        public Task<CatalogSnapshotDto?> PullCatalogAsync(string since, CancellationToken ct) =>
            Task.FromResult(Catalog);

        public Task<SyncBatchResultDto?> PostBatchAsync(SyncBatchRequest request, CancellationToken ct)
        {
            PostedBatches.Add(request.Operations);
            var results = new List<SyncOpResultDto>();
            foreach (var op in request.Operations)
            {
                if (OmitResultFor.Contains(op.ClientId))
                {
                    continue;
                }

                if (Reject.TryGetValue(op.ClientId, out var msg))
                {
                    results.Add(new SyncOpResultDto(op.ClientId, SyncOpStatus.Rejected, msg, null));
                }
                else if (AlreadyApplied.Contains(op.ClientId))
                {
                    results.Add(new SyncOpResultDto(op.ClientId, SyncOpStatus.AlreadyApplied, null, "00000418"));
                }
                else
                {
                    results.Add(new SyncOpResultDto(op.ClientId, SyncOpStatus.Accepted, null, "00000418"));
                }
            }

            return Task.FromResult<SyncBatchResultDto?>(new SyncBatchResultDto(results));
        }
    }
}
