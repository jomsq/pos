using System.Net;
using System.Net.Http.Json;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Inventory;
using Contracts.Sales;
using Contracts.Shifts;
using FluentAssertions;

namespace Api.Tests.Infrastructure;

/// <summary>Phase 2 test data. Every test makes its own products and suppliers so tests don't depend on each other.</summary>
public static class InventoryData
{
    public static SaveProductRequest Product(
        decimal stock,
        decimal cost,
        decimal retail = 20m,
        bool trackExpiry = false,
        decimal reorderLevel = 0,
        decimal reorderQty = 0,
        Guid? supplierId = null,
        IReadOnlyList<ProductUnitDto>? units = null) => new()
        {
            Name = "P2 Product " + Guid.NewGuid().ToString("N")[..8],
            Sku = "P2-" + Guid.NewGuid().ToString("N")[..12],
            BaseUnit = "pc",
            CostPrice = cost,
            RetailPrice = retail,
            OpeningStock = stock,
            TrackExpiry = trackExpiry,
            ReorderLevel = reorderLevel,
            ReorderQty = reorderQty,
            PreferredSupplierId = supplierId,
            Units = units ?? [],
            Tiers = [],
        };

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response, HttpStatusCode expected)
    {
        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public static async Task<ProductDto> CreateProductAsync(this HttpClient owner, SaveProductRequest request) =>
        await (await owner.PostAsJsonAsync("/api/products", request)).ReadAsync<ProductDto>(HttpStatusCode.Created);

    public static async Task<ProductDto> GetProductAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<ProductDto>($"/api/products/{id}"))!;

    public static async Task<SupplierDto> CreateSupplierAsync(this HttpClient owner, string? email = null, string? terms = "30-day terms") =>
        await (await owner.PostAsJsonAsync("/api/suppliers", new SaveSupplierRequest
        {
            Name = "P2 Supplier " + Guid.NewGuid().ToString("N")[..8],
            Email = email,
            PaymentTerms = terms,
        })).ReadAsync<SupplierDto>(HttpStatusCode.Created);

    public static async Task<PurchaseOrderDto> CreatePoAsync(this HttpClient owner, Guid supplierId, params SavePurchaseOrderLineRequest[] lines) =>
        await (await owner.PostAsJsonAsync("/api/purchase-orders", new SavePurchaseOrderRequest
        {
            SupplierId = supplierId,
            ExpectedDate = new DateOnly(2026, 10, 20),
            Lines = lines,
        })).ReadAsync<PurchaseOrderDto>(HttpStatusCode.Created);

    public static async Task<StockReceiptDto> ReceiveAsync(
        this HttpClient owner, Guid supplierId, Guid? poId, params SaveStockReceiptLineRequest[] lines) =>
        await (await owner.PostAsJsonAsync("/api/stock-receipts", new SaveStockReceiptRequest
        {
            SupplierId = supplierId,
            PurchaseOrderId = poId,
            ReceivedDate = new DateOnly(2026, 10, 19),
            Lines = lines,
            Post = true,
        })).ReadAsync<StockReceiptDto>(HttpStatusCode.Created);

    public static async Task<List<StockMovementDto>> MovementsAsync(this HttpClient client, Guid productId) =>
        (await client.GetFromJsonAsync<PagedResult<StockMovementDto>>($"/api/stock-movements?productId={productId}&pageSize=100"))!
        .Items.ToList();

    /// <summary>A cashier signed in with a PIN on a new counter with an open shift.</summary>
    public static async Task<(HttpClient Cashier, string TerminalKey)> OpenShiftAsync(this PosApiFactory factory)
    {
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        var response = await cashier.PostAsJsonAsync("/api/shifts", new OpenShiftRequest
        {
            Counts = [new DenominationCountDto(1000m, false, 1)],
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (cashier, key);
    }

    /// <summary>Sells qty of a product with no tiers or discounts: the total is qty × retail.</summary>
    public static async Task<ReceiptDto> SellAsync(this HttpClient cashier, Guid productId, decimal qty, decimal retail)
    {
        var total = qty * retail;
        var response = await cashier.PostAsJsonAsync("/api/sales", new CreateSaleRequest
        {
            Id = Guid.NewGuid(),
            CustomerType = CustomerType.Retail,
            Lines = [new SaleLineRequest(productId, qty, null)],
            Payments = [new PaymentRequest(PaymentMethod.Cash, total, total, null, null, null)],
            ExpectedTotal = total,
        });
        return await response.ReadAsync<ReceiptDto>(HttpStatusCode.Created);
    }

    public static async Task<string> ManagerApprovalAsync(this PosApiFactory factory, HttpClient requester, string terminalKey, ApprovalAction action)
    {
        var managerId = await factory.CounterUserIdAsync(terminalKey, PosApiFactory.ManagerName);
        var response = await requester.PostAsJsonAsync("/api/approvals",
            new ApprovalRequest(action, managerId, PosApiFactory.ManagerPin, "test", null, null));
        return (await response.ReadAsync<ApprovalResponse>(HttpStatusCode.OK)).ApprovalToken;
    }
}
