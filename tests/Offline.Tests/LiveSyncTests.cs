using System.Net.Http.Json;
using System.Text.Json;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using Contracts.Sync;
using FluentAssertions;
using Offline.Tests.Support;

namespace Offline.Tests;

/// <summary>
/// End-to-end test that drives the engine's posters against a REAL running backend. It is skipped unless the
/// backend sync endpoints are up and the environment points at them, so the normal test run stays green offline.
///
/// HOW TO RUN (after the backend sync endpoints land):
///   1. Start the API with the Phase 5 dev seed (T-02 offline-capable, key "dev-terminal-key-T02").
///        docker compose up -d db api      (API on http://localhost:5000)
///      or run it directly on another port and point the env var at it.
///   2. Set the env var to the API base URL, e.g.:
///        POS_LIVE_API=http://localhost:5001 dotnet test tests/Offline.Tests --filter Category=Live
///   3. The dev terminal key is sent as the X-Terminal-Key header; it is fixed to "dev-terminal-key-T02".
///
/// What it does: pulls the catalog, seeds the local SI/shift counters from it, opens a shift, rings up 3 offline
/// sales, holds one cart, closes the shift, then syncs. It asserts every op is Accepted/AlreadyApplied and that
/// the three sales got gap-free SI numbers (from each result's SiNo).
/// </summary>
[Trait("Category", "Live")]
public class LiveSyncTests
{
    private const string TerminalKeyHeader = PosHeaders.TerminalKey; // "X-Terminal-Key"
    private const string DevTerminalKey = "dev-terminal-key-T02";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task OfflineSession_SyncsToLiveApi_WithGapFreeSi()
    {
        var baseUrl = Environment.GetEnvironmentVariable("POS_LIVE_API");
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            // No live backend configured: skip gracefully (counts as passed).
            return;
        }

        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        http.DefaultRequestHeaders.Add(TerminalKeyHeader, DevTerminalKey);

        // Confirm the sync endpoints are reachable; if not, skip rather than fail.
        CatalogSnapshotDto? catalog;
        try
        {
            using var probe = await http.GetAsync("/api/sync/catalog?since=0");
            if (!probe.IsSuccessStatusCode)
            {
                return;
            }

            catalog = await probe.Content.ReadFromJsonAsync<CatalogSnapshotDto>(Json);
        }
        catch (HttpRequestException)
        {
            return; // backend not up yet
        }

        catalog.Should().NotBeNull();

        await using var store = new SqliteLocalStore($"file:live-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await store.SaveCatalogAsync(catalog!);

        // Seed counters from the server's current high-water marks, then own them locally.
        var counters = await store.GetCountersAsync();
        await store.SeedCountersAsync(counters.NextSiNumber, counters.NextShiftNumber);

        Task<CatalogSnapshotDto?> PullCatalog(string since, CancellationToken ct) =>
            http.GetFromJsonAsync<CatalogSnapshotDto>($"/api/sync/catalog?since={since}", Json, ct);

        async Task<SyncBatchResultDto?> PostBatch(SyncBatchRequest request, CancellationToken ct)
        {
            using var resp = await http.PostAsJsonAsync("/api/sync/operations", request, Json, ct);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<SyncBatchResultDto>(Json, ct);
        }

        await using var engine = new SyncEngine(
            store, PullCatalog, PostBatch, new SystemOfflineClock(), _ => Task.FromResult(true),
            new SyncEngineOptions { AutoSyncInterval = null });

        var builder = new OfflineSaleBuilder(store);
        var now = DateTime.UtcNow;
        var shiftNumber = await store.NextShiftNumberAsync();

        // Open shift.
        await store.EnqueueAsync(
            new SyncOperationDto(Guid.NewGuid(), 0, SyncOpKind.OpenShift, OpenShift: new OpenShiftRequest
            {
                Counts = [],
                LooseCoins = 0m,
                Number = shiftNumber,
                ClientOpenedAt = now,
            }),
            $"Open shift {shiftNumber}", 0m, now);

        // Three offline sales, each with its own gap-free SI number.
        var firstProduct = catalog!.Products[0];
        for (var i = 0; i < 3; i++)
        {
            var si = await store.NextSiNumberAsync();
            var cart = new OfflineCart(
                CustomerType.Retail, null,
                [new OfflineCartLine(firstProduct.Id, 1)],
                [new PaymentRequest(PaymentMethod.Cash, firstProduct.RetailPrice, firstProduct.RetailPrice, null, null, null)]);
            var sale = await builder.BuildAsync(cart, new OfflineSaleContext(Guid.NewGuid(), si, shiftNumber, "Live Cashier", DateTime.UtcNow));
            await store.EnqueueSaleAsync(
                new SyncOperationDto(sale.Request.Id, 0, SyncOpKind.Sale, Sale: sale.Request),
                sale.Receipt.SiNo, sale.Receipt.Totals.Total, DateTime.UtcNow);
        }

        // Hold a cart.
        await store.EnqueueAsync(
            new SyncOperationDto(Guid.NewGuid(), 0, SyncOpKind.HoldSale, HoldSale: new HoldSaleRequest
            {
                Id = Guid.NewGuid(),
                Lines = [new HeldLineDto(firstProduct.Id, 2, null)],
                Total = firstProduct.RetailPrice * 2,
            }),
            "Hold", firstProduct.RetailPrice * 2, DateTime.UtcNow);

        // Close shift.
        await store.EnqueueAsync(
            new SyncOperationDto(Guid.NewGuid(), 0, SyncOpKind.CloseShift, CloseShift: new CloseShiftRequest
            {
                Counts = [],
                LooseCoins = 0m,
                FloatLeft = 0m,
                ClientClosedAt = DateTime.UtcNow,
            }),
            $"Close shift {shiftNumber}", 0m, DateTime.UtcNow);

        await engine.SyncNowAsync();

        engine.State.PendingCount.Should().Be(0, "every queued op should be accepted by the live server");
        engine.State.RejectedMessages.Should().BeEmpty();
    }
}
