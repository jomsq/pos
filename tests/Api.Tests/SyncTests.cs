using System.Net;
using System.Net.Http.Json;
using Api.Tests.Infrastructure;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using Contracts.Sync;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace Api.Tests;

[Collection(ApiCollection.Name)]
public sealed class SyncTests(PosApiFactory factory)
{
    private static readonly DateTime Day = new(2026, 10, 19, 1, 0, 0, DateTimeKind.Utc);

    private async Task<Guid> ProductIdAsync(HttpClient client, string sku)
    {
        var products = await client.GetFromJsonAsync<List<CounterProductDto>>($"/api/products/lookup?q={sku}");
        return products!.Single(p => p.Sku == sku).Id;
    }

    private static CreateSaleRequest OwnedSale(Guid productId, long si, int shiftNo, decimal unit = 16m, IReadOnlyList<VoidedLineRequest>? voids = null) => new()
    {
        Id = Guid.NewGuid(),
        CustomerType = CustomerType.Retail,
        Lines = [new SaleLineRequest(productId, 1, null)],
        Payments = [new PaymentRequest(PaymentMethod.Cash, unit, unit, null, null, null)],
        ExpectedTotal = unit,
        SiNumber = si,
        ShiftNumber = shiftNo,
        ClientCreatedAt = Day.AddMinutes(si),
        VoidedLines = voids,
    };

    private static OpenShiftRequest OwnedOpen(int number) => new()
    {
        Counts = [],
        Number = number,
        ClientOpenedAt = Day,
    };

    [Fact]
    public async Task OwnedSale_ClientSiNumberHonored_ReceiptMatches()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        (await cashier.PostAsJsonAsync("/api/shifts", OwnedOpen(1))).StatusCode.Should().Be(HttpStatusCode.Created);
        var productId = await ProductIdAsync(cashier, "NDL-0060");

        // The terminal owns the sequence: its counter starts at 0, so the first client SI must be 1 and is recorded as-is.
        var response = await cashier.PostAsJsonAsync("/api/sales", OwnedSale(productId, 1, 1));

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var receipt = (await response.Content.ReadFromJsonAsync<ReceiptDto>())!;
        receipt.SiNo.Should().Be("00000001");
    }

    [Fact]
    public async Task OwnedSale_SameId_IsIdempotent()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        (await cashier.PostAsJsonAsync("/api/shifts", OwnedOpen(1))).EnsureSuccessStatusCode();
        var productId = await ProductIdAsync(cashier, "NDL-0060");
        var sale = OwnedSale(productId, 1, 1);

        var first = await cashier.PostAsJsonAsync("/api/sales", sale);
        var second = await cashier.PostAsJsonAsync("/api/sales", sale);

        first.StatusCode.Should().Be(HttpStatusCode.Created);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        var a = (await first.Content.ReadFromJsonAsync<ReceiptDto>())!;
        var b = (await second.Content.ReadFromJsonAsync<ReceiptDto>())!;
        b.SiNo.Should().Be(a.SiNo);
        (await factory.WithDbAsync(db => db.Sales.CountAsync(s => s.Id == sale.Id))).Should().Be(1);
    }

    [Fact]
    public async Task OwnedSale_Gap_IsRejected()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        (await cashier.PostAsJsonAsync("/api/shifts", OwnedOpen(1))).EnsureSuccessStatusCode();
        var productId = await ProductIdAsync(cashier, "NDL-0060");

        // The first SI must be 1; sending 2 is a gap.
        var response = await cashier.PostAsJsonAsync("/api/sales", OwnedSale(productId, 2, 1));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("out of sequence");
    }

    [Fact]
    public async Task OwnedSale_DuplicateSiDifferentId_IsRejected()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        (await cashier.PostAsJsonAsync("/api/shifts", OwnedOpen(1))).EnsureSuccessStatusCode();
        var productId = await ProductIdAsync(cashier, "NDL-0060");
        (await cashier.PostAsJsonAsync("/api/sales", OwnedSale(productId, 1, 1))).EnsureSuccessStatusCode();

        var clash = await cashier.PostAsJsonAsync("/api/sales", OwnedSale(productId, 1, 1));

        clash.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await clash.Content.ReadAsStringAsync()).Should().Contain("already used");
    }

    [Fact]
    public async Task Batch_FullOfflineDay_AppliesGapFreeAndBindsShift()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        var productId = await ProductIdAsync(cashier, "NDL-0060");

        var holdId = Guid.NewGuid();
        var sale1 = OwnedSale(productId, 1, 1);
        var sale2 = OwnedSale(productId, 2, 1);
        var sale3 = OwnedSale(productId, 3, 1);
        var sale4 = OwnedSale(productId, 4, 1);
        var ops = new List<SyncOperationDto>
        {
            new(Guid.NewGuid(), 1, SyncOpKind.OpenShift, OpenShift: OwnedOpen(1)),
            new(sale1.Id, 2, SyncOpKind.Sale, Sale: sale1),
            new(sale2.Id, 3, SyncOpKind.Sale, Sale: sale2),
            new(sale3.Id, 4, SyncOpKind.Sale, Sale: sale3),
            new(holdId, 5, SyncOpKind.HoldSale, HoldSale: new HoldSaleRequest
            {
                Id = holdId,
                Lines = [new HeldLineDto(productId, 1, null)],
                Total = 16m,
            }),
            new(sale4.Id, 6, SyncOpKind.Sale, Sale: sale4),
            new(Guid.NewGuid(), 7, SyncOpKind.CloseShift, CloseShift: new CloseShiftRequest
            {
                Counts = [new DenominationCountDto(20m, false, 3)],
                LooseCoins = 4m,
                FloatLeft = 0m,
                ClientClosedAt = Day.AddHours(8),
            }),
        };

        var response = await cashier.PostAsJsonAsync("/api/sync/operations", new SyncBatchRequest(ops));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<SyncBatchResultDto>())!;
        result.Results.Should().HaveCount(7);
        result.Results.Should().OnlyContain(r => r.Status == SyncOpStatus.Accepted);
        result.Results.Where(r => r.SiNo != null).Select(r => r.SiNo)
            .Should().BeEquivalentTo(["00000001", "00000002", "00000003", "00000004"]);

        var keyHash = Application.Common.SecureTokens.Hash(key);
        var terminalId = await factory.WithDbAsync(db =>
            db.Terminals.Where(t => t.KeyHash == keyHash).Select(t => t.Id).FirstAsync());

        var shift = await factory.WithDbAsync(db => db.Shifts
            .FirstAsync(s => s.TerminalId == terminalId && s.Number == 1 && s.Status == ShiftStatus.Closed));
        var sales = await factory.WithDbAsync(db => db.Sales.AsNoTracking()
            .Where(s => s.ShiftId == shift.Id).OrderBy(s => s.SiNumber).ToListAsync());
        sales.Select(s => s.SiNumber).Should().Equal(1, 2, 3, 4);

        var reading = await cashier.GetFromJsonAsync<XReadingDto>($"/api/shifts/{shift.Id}/x-reading");
        reading!.FirstSiNo.Should().Be("00000001");
        reading.LastSiNo.Should().Be("00000004");
        reading.TransactionCount.Should().Be(4);

        // Resend: nothing applies a second time.
        var resend = await cashier.PostAsJsonAsync("/api/sync/operations", new SyncBatchRequest(ops));
        var resendResult = (await resend.Content.ReadFromJsonAsync<SyncBatchResultDto>())!;
        resendResult.Results.Should().OnlyContain(r => r.Status == SyncOpStatus.AlreadyApplied);
        (await factory.WithDbAsync(db => db.Sales.CountAsync(s => s.ShiftId == shift.Id))).Should().Be(4);
    }

    [Fact]
    public async Task Batch_SaleWithGap_RejectsThatOpOnly()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        var productId = await ProductIdAsync(cashier, "NDL-0060");

        var gapSale = OwnedSale(productId, 2, 1);
        var ops = new List<SyncOperationDto>
        {
            new(Guid.NewGuid(), 1, SyncOpKind.OpenShift, OpenShift: OwnedOpen(1)),
            new(gapSale.Id, 2, SyncOpKind.Sale, Sale: gapSale),
        };

        var response = await cashier.PostAsJsonAsync("/api/sync/operations", new SyncBatchRequest(ops));

        var result = (await response.Content.ReadFromJsonAsync<SyncBatchResultDto>())!;
        result.Results[0].Status.Should().Be(SyncOpStatus.Accepted);
        result.Results[1].Status.Should().Be(SyncOpStatus.Rejected);
        result.Results[1].Message.Should().Contain("out of sequence");
    }

    [Fact]
    public async Task Batch_NonOwningTerminal_BadRequest()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: false);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);

        var response = await cashier.PostAsJsonAsync("/api/sync/operations",
            new SyncBatchRequest([new SyncOperationDto(Guid.NewGuid(), 1, SyncOpKind.OpenShift, OpenShift: OwnedOpen(1))]));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task OwnedSale_OfflineVoidApprover_RecordsOfflineApprovalNoToken()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        (await cashier.PostAsJsonAsync("/api/shifts", OwnedOpen(1))).EnsureSuccessStatusCode();
        var productId = await ProductIdAsync(cashier, "NDL-0060");
        var managerId = await factory.CounterUserIdAsync(key, PosApiFactory.ManagerName);

        var sale = OwnedSale(productId, 1, 1, voids:
            [new VoidedLineRequest(productId, 1, 16m, "Customer changed mind", ApprovalToken: null, OfflineApproverId: managerId)]);

        var response = await cashier.PostAsJsonAsync("/api/sales", sale);

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var offline = await factory.WithDbAsync(db => db.ApprovalEvents.AsNoTracking()
            .CountAsync(e => e.Offline && e.ApproverId == managerId && e.SaleId == sale.Id));
        offline.Should().Be(1);
    }

    [Fact]
    public async Task Catalog_FullThenDelta_ReturnsChangesAndRemovals()
    {
        var key = await factory.CreateTerminalAsync(ownsSequence: true);
        using var terminal = factory.TerminalClient(key);

        var full = await terminal.GetFromJsonAsync<CatalogSnapshotDto>("/api/sync/catalog");
        full!.Full.Should().BeTrue();
        full.Terminal.OwnsSequence.Should().BeTrue();
        full.Products.Should().NotBeEmpty();
        full.Barcodes.Should().NotBeEmpty();
        full.Approvers.Should().OnlyContain(a => !string.IsNullOrEmpty(a.PinHash));
        full.Approvers.Should().NotBeEmpty();
        full.Permissions.Should().NotBeEmpty();
        var baseVersion = full.Version;

        using var owner = await factory.OwnerClientAsync();
        var created = await (await owner.PostAsJsonAsync("/api/products", new SaveProductRequest
        {
            Name = "Offline Test Item",
            Sku = "SYNC-" + Guid.NewGuid().ToString("N")[..8],
            BaseUnit = "pc",
            CostPrice = 5m,
            RetailPrice = 10m,
        })).Content.ReadFromJsonAsync<ProductDto>();

        var delta = await terminal.GetFromJsonAsync<CatalogSnapshotDto>($"/api/sync/catalog?since={baseVersion}");
        delta!.Full.Should().BeFalse();
        delta.Version.Should().BeGreaterThan(baseVersion);
        delta.Products.Should().Contain(p => p.Id == created!.Id);

        var afterCreate = delta.Version;
        (await owner.PutAsJsonAsync($"/api/products/{created!.Id}", new SaveProductRequest
        {
            Name = created.Name,
            Sku = created.Sku,
            BaseUnit = created.BaseUnit,
            CostPrice = created.CostPrice,
            RetailPrice = created.RetailPrice,
            IsActive = false,
        })).EnsureSuccessStatusCode();

        var delta2 = await terminal.GetFromJsonAsync<CatalogSnapshotDto>($"/api/sync/catalog?since={afterCreate}");
        delta2!.RemovedProductIds.Should().Contain(created.Id);
        delta2.Products.Should().NotContain(p => p.Id == created.Id);
    }

    [Fact]
    public async Task ServerAllocatedTerminal_IgnoresClientSiNumber_StillAllocates()
    {
        // Regression: a terminal that does not own its sequence keeps the server-allocated path.
        var key = await factory.CreateTerminalAsync(ownsSequence: false);
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        (await cashier.PostAsJsonAsync("/api/shifts", new OpenShiftRequest { Counts = [] })).EnsureSuccessStatusCode();
        var productId = await ProductIdAsync(cashier, "NDL-0060");

        // A client SI of 999 is ignored; the server allocates 1.
        var response = await cashier.PostAsJsonAsync("/api/sales", OwnedSale(productId, 999, 1) with { ShiftNumber = null });

        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        (await response.Content.ReadFromJsonAsync<ReceiptDto>())!.SiNo.Should().Be("00000001");
    }
}
