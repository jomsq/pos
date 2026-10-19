using Contracts.Common;
using Contracts.Sales;

namespace UI.Services.Api;

public interface ISalesClient
{
    Task<ApiResult<ReceiptDto>> CreateAsync(CreateSaleRequest request, CancellationToken ct = default);

    Task<ApiResult<ReceiptDto>> GetReceiptAsync(Guid saleId, CancellationToken ct = default);

    /// <summary>NoContent when this terminal has no sales yet.</summary>
    Task<ApiResult<ReceiptDto>> GetLastAsync(CancellationToken ct = default);

    Task<ApiResult<ReceiptDto>> ReprintAsync(Guid saleId, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<HeldSaleDto>>> GetHeldAsync(CancellationToken ct = default);

    Task<ApiResult<HeldSaleDto>> HoldAsync(HoldSaleRequest request, CancellationToken ct = default);

    Task<ApiResult> DeleteHeldAsync(Guid id, CancellationToken ct = default);

    /// <summary>At a counter: that counter's sales only. Back office: needs ViewReports.</summary>
    Task<ApiResult<PagedResult<SaleListItemDto>>> GetSalesAsync(SaleQuery query, CancellationToken ct = default);

    Task<ApiResult<SaleDetailDto>> GetSaleAsync(Guid id, CancellationToken ct = default);

    /// <summary>Idempotent on the request Id: a repeat returns the same refund.</summary>
    Task<ApiResult<RefundDto>> CreateRefundAsync(CreateRefundRequest request, CancellationToken ct = default);

    Task<ApiResult<RefundDto>> ReprintRefundAsync(Guid refundId, CancellationToken ct = default);
}

public sealed class SalesClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), ISalesClient
{
    public Task<ApiResult<ReceiptDto>> CreateAsync(CreateSaleRequest request, CancellationToken ct = default) =>
        PostAsync<ReceiptDto>("api/sales", request, ct);

    public Task<ApiResult<ReceiptDto>> GetReceiptAsync(Guid saleId, CancellationToken ct = default) =>
        GetAsync<ReceiptDto>($"api/sales/{saleId}/receipt", ct);

    public Task<ApiResult<ReceiptDto>> GetLastAsync(CancellationToken ct = default) =>
        GetAsync<ReceiptDto>("api/sales/last", ct);

    public Task<ApiResult<ReceiptDto>> ReprintAsync(Guid saleId, CancellationToken ct = default) =>
        PostAsync<ReceiptDto>($"api/sales/{saleId}/reprint", null, ct);

    public Task<ApiResult<IReadOnlyList<HeldSaleDto>>> GetHeldAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<HeldSaleDto>>("api/held-sales", ct);

    public Task<ApiResult<HeldSaleDto>> HoldAsync(HoldSaleRequest request, CancellationToken ct = default) =>
        PostAsync<HeldSaleDto>("api/held-sales", request, ct);

    public Task<ApiResult> DeleteHeldAsync(Guid id, CancellationToken ct = default) =>
        SendNoContentAsync(HttpMethod.Delete, $"api/held-sales/{id}", null, ct);

    public Task<ApiResult<PagedResult<SaleListItemDto>>> GetSalesAsync(SaleQuery query, CancellationToken ct = default) =>
        GetAsync<PagedResult<SaleListItemDto>>(new Query()
            .Add("from", query.From)
            .Add("to", query.To)
            .Add("siNo", query.SiNo)
            .Add("terminalId", query.TerminalId)
            .Add("cashierId", query.CashierId)
            .Add("page", query.Page)
            .Add("pageSize", query.PageSize)
            .ToString("api/sales"), ct);

    public Task<ApiResult<SaleDetailDto>> GetSaleAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<SaleDetailDto>($"api/sales/{id}", ct);

    public Task<ApiResult<RefundDto>> CreateRefundAsync(CreateRefundRequest request, CancellationToken ct = default) =>
        PostAsync<RefundDto>("api/refunds", request, ct);

    public Task<ApiResult<RefundDto>> ReprintRefundAsync(Guid refundId, CancellationToken ct = default) =>
        PostAsync<RefundDto>($"api/refunds/{refundId}/reprint", null, ct);
}
