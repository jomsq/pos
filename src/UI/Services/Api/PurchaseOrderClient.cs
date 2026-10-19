using Contracts.Common;
using Contracts.Inventory;

namespace UI.Services.Api;

public sealed record PurchaseOrderQuery(PoStatus? Status = null, Guid? SupplierId = null, int Page = 1, int PageSize = 20);

public interface IPurchaseOrderClient
{
    Task<ApiResult<PurchasingSummaryDto>> GetSummaryAsync(CancellationToken ct = default);

    Task<ApiResult<PagedResult<PurchaseOrderListItemDto>>> GetOrdersAsync(PurchaseOrderQuery query, CancellationToken ct = default);

    Task<ApiResult<PurchaseOrderDto>> GetOrderAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<PoSuggestionDto>>> GetSuggestionsAsync(Guid supplierId, CancellationToken ct = default);

    Task<ApiResult<PurchaseOrderDto>> CreateOrderAsync(SavePurchaseOrderRequest request, CancellationToken ct = default);

    Task<ApiResult<PurchaseOrderDto>> UpdateOrderAsync(Guid id, SavePurchaseOrderRequest request, CancellationToken ct = default);

    Task<ApiResult<PurchaseOrderDto>> SendOrderAsync(Guid id, SendPurchaseOrderRequest request, CancellationToken ct = default);

    Task<ApiResult<PurchaseOrderDto>> CancelOrderAsync(Guid id, CancellationToken ct = default);
}

public sealed class PurchaseOrderClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), IPurchaseOrderClient
{
    public Task<ApiResult<PurchasingSummaryDto>> GetSummaryAsync(CancellationToken ct = default) =>
        GetAsync<PurchasingSummaryDto>("api/purchase-orders/summary", ct);

    public Task<ApiResult<PagedResult<PurchaseOrderListItemDto>>> GetOrdersAsync(PurchaseOrderQuery query, CancellationToken ct = default)
    {
        var parts = new List<string> { $"page={query.Page}", $"pageSize={query.PageSize}" };
        if (query.Status is { } status)
        {
            parts.Add("status=" + status);
        }

        if (query.SupplierId is { } supplier)
        {
            parts.Add($"supplierId={supplier}");
        }

        return GetAsync<PagedResult<PurchaseOrderListItemDto>>("api/purchase-orders?" + string.Join('&', parts), ct);
    }

    public Task<ApiResult<PurchaseOrderDto>> GetOrderAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<PurchaseOrderDto>($"api/purchase-orders/{id}", ct);

    public Task<ApiResult<IReadOnlyList<PoSuggestionDto>>> GetSuggestionsAsync(Guid supplierId, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<PoSuggestionDto>>($"api/purchase-orders/suggestions?supplierId={supplierId}", ct);

    public Task<ApiResult<PurchaseOrderDto>> CreateOrderAsync(SavePurchaseOrderRequest request, CancellationToken ct = default) =>
        PostAsync<PurchaseOrderDto>("api/purchase-orders", request, ct);

    public Task<ApiResult<PurchaseOrderDto>> UpdateOrderAsync(Guid id, SavePurchaseOrderRequest request, CancellationToken ct = default) =>
        PutAsync<PurchaseOrderDto>($"api/purchase-orders/{id}", request, ct);

    public Task<ApiResult<PurchaseOrderDto>> SendOrderAsync(Guid id, SendPurchaseOrderRequest request, CancellationToken ct = default) =>
        PostAsync<PurchaseOrderDto>($"api/purchase-orders/{id}/send", request, ct);

    public Task<ApiResult<PurchaseOrderDto>> CancelOrderAsync(Guid id, CancellationToken ct = default) =>
        PostAsync<PurchaseOrderDto>($"api/purchase-orders/{id}/cancel", null, ct);
}
