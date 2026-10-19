using System.Globalization;
using Contracts.Common;
using Contracts.Inventory;

namespace UI.Services.Api;

public interface IInventoryClient
{
    Task<ApiResult<InventorySummaryDto>> GetSummaryAsync(CancellationToken ct = default);

    // Stock in
    Task<ApiResult<PagedResult<StockReceiptDto>>> GetReceiptsAsync(ReceiptStatus? status, int page = 1, int pageSize = 20, CancellationToken ct = default);

    Task<ApiResult<StockReceiptDto>> GetReceiptAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<StockReceiptDto>> CreateReceiptAsync(SaveStockReceiptRequest request, CancellationToken ct = default);

    Task<ApiResult<StockReceiptDto>> UpdateReceiptAsync(Guid id, SaveStockReceiptRequest request, CancellationToken ct = default);

    Task<ApiResult<StockReceiptDto>> PostReceiptAsync(Guid id, CancellationToken ct = default);

    // Adjustments
    Task<ApiResult<PagedResult<StockAdjustmentDto>>> GetAdjustmentsAsync(Guid? productId, int page = 1, int pageSize = 20, CancellationToken ct = default);

    Task<ApiResult<StockAdjustmentDto>> GetAdjustmentAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<StockAdjustmentDto>> CreateAdjustmentAsync(CreateAdjustmentRequest request, CancellationToken ct = default);

    // Stock counts
    Task<ApiResult<IReadOnlyList<StockCountListItemDto>>> GetCountsAsync(StockCountStatus? status, CancellationToken ct = default);

    Task<ApiResult<StockCountDto>> GetCountAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<StockCountDto>> StartCountAsync(StartStockCountRequest request, CancellationToken ct = default);

    Task<ApiResult<StockCountLineDto>> RecordCountAsync(Guid countId, Guid productId, RecordCountRequest request, CancellationToken ct = default);

    Task<ApiResult<StockCountDto>> PostCountAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<StockCountDto>> CancelCountAsync(Guid id, CancellationToken ct = default);

    // Movements and lots
    Task<ApiResult<PagedResult<StockMovementDto>>> GetMovementsAsync(StockMovementQuery query, CancellationToken ct = default);

    Task<ApiResult<ExpirySummaryDto>> GetExpiryAsync(CancellationToken ct = default);

    Task<ApiResult<StockAdjustmentDto>> WriteOffLotAsync(Guid lotId, LotWriteOffRequest request, CancellationToken ct = default);

    Task<ApiResult<LotDto>> FlagLotAsync(Guid lotId, LotFlagRequest request, CancellationToken ct = default);
}

public sealed class InventoryClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), IInventoryClient
{
    public Task<ApiResult<InventorySummaryDto>> GetSummaryAsync(CancellationToken ct = default) =>
        GetAsync<InventorySummaryDto>("api/inventory/summary", ct);

    public Task<ApiResult<PagedResult<StockReceiptDto>>> GetReceiptsAsync(ReceiptStatus? status, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        GetAsync<PagedResult<StockReceiptDto>>($"api/stock-receipts?page={page}&pageSize={pageSize}" + (status is null ? "" : "&status=" + status), ct);

    public Task<ApiResult<StockReceiptDto>> GetReceiptAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<StockReceiptDto>($"api/stock-receipts/{id}", ct);

    public Task<ApiResult<StockReceiptDto>> CreateReceiptAsync(SaveStockReceiptRequest request, CancellationToken ct = default) =>
        PostAsync<StockReceiptDto>("api/stock-receipts", request, ct);

    public Task<ApiResult<StockReceiptDto>> UpdateReceiptAsync(Guid id, SaveStockReceiptRequest request, CancellationToken ct = default) =>
        PutAsync<StockReceiptDto>($"api/stock-receipts/{id}", request, ct);

    public Task<ApiResult<StockReceiptDto>> PostReceiptAsync(Guid id, CancellationToken ct = default) =>
        PostAsync<StockReceiptDto>($"api/stock-receipts/{id}/post", null, ct);

    public Task<ApiResult<PagedResult<StockAdjustmentDto>>> GetAdjustmentsAsync(Guid? productId, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        GetAsync<PagedResult<StockAdjustmentDto>>($"api/stock-adjustments?page={page}&pageSize={pageSize}" + (productId is null ? "" : $"&productId={productId}"), ct);

    public Task<ApiResult<StockAdjustmentDto>> GetAdjustmentAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<StockAdjustmentDto>($"api/stock-adjustments/{id}", ct);

    public Task<ApiResult<StockAdjustmentDto>> CreateAdjustmentAsync(CreateAdjustmentRequest request, CancellationToken ct = default) =>
        PostAsync<StockAdjustmentDto>("api/stock-adjustments", request, ct);

    public Task<ApiResult<IReadOnlyList<StockCountListItemDto>>> GetCountsAsync(StockCountStatus? status, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<StockCountListItemDto>>("api/stock-counts" + (status is null ? "" : "?status=" + status), ct);

    public Task<ApiResult<StockCountDto>> GetCountAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<StockCountDto>($"api/stock-counts/{id}", ct);

    public Task<ApiResult<StockCountDto>> StartCountAsync(StartStockCountRequest request, CancellationToken ct = default) =>
        PostAsync<StockCountDto>("api/stock-counts", request, ct);

    public Task<ApiResult<StockCountLineDto>> RecordCountAsync(Guid countId, Guid productId, RecordCountRequest request, CancellationToken ct = default) =>
        PutAsync<StockCountLineDto>($"api/stock-counts/{countId}/lines/{productId}", request, ct);

    public Task<ApiResult<StockCountDto>> PostCountAsync(Guid id, CancellationToken ct = default) =>
        PostAsync<StockCountDto>($"api/stock-counts/{id}/post", null, ct);

    public Task<ApiResult<StockCountDto>> CancelCountAsync(Guid id, CancellationToken ct = default) =>
        PostAsync<StockCountDto>($"api/stock-counts/{id}/cancel", null, ct);

    public Task<ApiResult<PagedResult<StockMovementDto>>> GetMovementsAsync(StockMovementQuery query, CancellationToken ct = default)
    {
        var parts = new List<string> { $"page={query.Page}", $"pageSize={query.PageSize}" };
        if (query.ProductId is { } product)
        {
            parts.Add($"productId={product}");
        }

        if (query.Type is { } type)
        {
            parts.Add("type=" + type);
        }

        if (query.From is { } from)
        {
            parts.Add("from=" + from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        if (query.To is { } to)
        {
            parts.Add("to=" + to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        return GetAsync<PagedResult<StockMovementDto>>("api/stock-movements?" + string.Join('&', parts), ct);
    }

    public Task<ApiResult<ExpirySummaryDto>> GetExpiryAsync(CancellationToken ct = default) =>
        GetAsync<ExpirySummaryDto>("api/lots/expiry", ct);

    public Task<ApiResult<StockAdjustmentDto>> WriteOffLotAsync(Guid lotId, LotWriteOffRequest request, CancellationToken ct = default) =>
        PostAsync<StockAdjustmentDto>($"api/lots/{lotId}/write-off", request, ct);

    public Task<ApiResult<LotDto>> FlagLotAsync(Guid lotId, LotFlagRequest request, CancellationToken ct = default) =>
        PutAsync<LotDto>($"api/lots/{lotId}/flag", request, ct);
}
