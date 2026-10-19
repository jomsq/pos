using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using FluentAssertions;

namespace Api.Tests.Infrastructure;

/// <summary>Phase 3 helpers: counters with shifts, tiered products, refunds, approvals bound to a context and amount.</summary>
public static class Phase3Data
{
    public sealed record Counter(HttpClient Cashier, string Key, Guid TerminalId, ShiftDto Shift);

    /// <summary>A new counter with the cashier signed in and a shift opened with the given float.</summary>
    public static async Task<Counter> OpenCounterAsync(this PosApiFactory factory, decimal openingFloat = 1000m)
    {
        var key = await factory.CreateTerminalAsync();
        var (cashier, _) = await factory.PinClientAsync(key, PosApiFactory.CashierName, PosApiFactory.CashierPin);
        var shift = await cashier.OpenShiftAsync(openingFloat);
        return new Counter(cashier, key, shift.TerminalId, shift);
    }

    public static async Task<ShiftDto> OpenShiftAsync(this HttpClient cashier, decimal openingFloat = 1000m)
    {
        var response = await cashier.PostAsJsonAsync("/api/shifts", new OpenShiftRequest
        {
            Counts = [new DenominationCountDto(1000m, false, (int)(openingFloat / 1000m))],
            LooseCoins = openingFloat % 1000m,
        });
        return await response.ReadAsync<ShiftDto>(HttpStatusCode.Created);
    }

    /// <summary>Closes the shift counting exactly the given cash (no shortage approval needed when it's at least expected).</summary>
    public static async Task<CloseShiftResponse> CloseShiftAsync(this HttpClient cashier, Guid shiftId, decimal counted)
    {
        var response = await cashier.PostAsJsonAsync($"/api/shifts/{shiftId}/close", new CloseShiftRequest
        {
            Counts = [],
            LooseCoins = counted,
            FloatLeft = 0m,
        });
        return await response.ReadAsync<CloseShiftResponse>(HttpStatusCode.OK);
    }

    /// <summary>Sardines from the refund design: retail 27.00, Wholesale 1 at 6+ for 25.50, cost 22.80.</summary>
    public static async Task<ProductDto> CreateSardinesAsync(this HttpClient owner, decimal stock = 500m) =>
        await owner.CreateProductAsync(InventoryData.Product(stock: stock, cost: 22.80m, retail: 27m) with
        {
            Name = "P3 Sardines " + Guid.NewGuid().ToString("N")[..8],
            BaseUnit = "can",
            BasicNecessity = true,
            Tiers = [new PriceTierDto(null, 1, "Wholesale 1", TierMode.MinQty, 6, 25.50m)],
        });

    /// <summary>A cash sale (plus optional other payments) of one product at a known unit price.</summary>
    public static async Task<ReceiptDto> SellAtAsync(
        this HttpClient cashier, Guid productId, decimal qty, decimal unitPrice, DiscountRequest? discount = null,
        decimal? expectedTotal = null, params PaymentRequest[] otherPayments)
    {
        var total = expectedTotal ?? qty * unitPrice;
        var cash = total - otherPayments.Sum(p => p.Amount);
        PaymentRequest[] payments = cash > 0
            ? [.. otherPayments, new PaymentRequest(PaymentMethod.Cash, cash, cash, null, null, null)]
            : otherPayments;
        var response = await cashier.PostAsJsonAsync("/api/sales", new CreateSaleRequest
        {
            Id = Guid.NewGuid(),
            CustomerType = CustomerType.Retail,
            Lines = [new SaleLineRequest(productId, qty, null)],
            Discount = discount,
            Payments = payments,
            ExpectedTotal = total,
        });
        return await response.ReadAsync<ReceiptDto>(HttpStatusCode.Created);
    }

    public static async Task<string> ApprovalAsync(
        this PosApiFactory factory, HttpClient requester, string terminalKey, ApprovalAction action, decimal? amount = null, string? context = null)
    {
        var managerId = await factory.CounterUserIdAsync(terminalKey, PosApiFactory.ManagerName);
        var response = await requester.PostAsJsonAsync("/api/approvals",
            new ApprovalRequest(action, managerId, PosApiFactory.ManagerPin, "test", amount, context));
        return (await response.ReadAsync<ApprovalResponse>(HttpStatusCode.OK)).ApprovalToken;
    }

    public static CreateRefundRequest Refund(
        Guid saleId, Guid saleLineId, decimal qty, decimal expected, string? token = null,
        PaymentMethod method = PaymentMethod.Cash, string? reference = null, bool returnToStock = true) => new()
        {
            Id = Guid.NewGuid(),
            SaleId = saleId,
            Lines = [new RefundLineRequest(saleLineId, qty)],
            Reason = RefundReason.ChangedMind,
            ReturnToStock = returnToStock,
            Method = method,
            ReferenceNo = reference,
            ExpectedTotal = expected,
            ApprovalToken = token,
        };

    public static async Task<SaleDetailDto> SaleDetailAsync(this HttpClient client, Guid saleId) =>
        (await client.GetFromJsonAsync<SaleDetailDto>($"/api/sales/{saleId}"))!;

    /// <summary>A random 13-digit e-wallet reference (each can pay only one sale).</summary>
    public static string WalletReference() => string.Concat(Enumerable.Range(0, 13).Select(_ => Random.Shared.Next(10)));

    public static MultipartFormDataContent CsvUpload(string csv) => CsvUpload(Encoding.UTF8.GetBytes(csv));

    public static MultipartFormDataContent CsvUpload(byte[] bytes)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        return new MultipartFormDataContent { { file, "file", "products.csv" } };
    }
}
