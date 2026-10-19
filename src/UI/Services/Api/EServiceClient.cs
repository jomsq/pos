using Contracts.Common;
using Contracts.EServices;

namespace UI.Services.Api;

/// <summary>E-services (GCash cash in/out, load, bills), wallets, and their settings, billers and promos (docs/phase4-api.md).</summary>
public interface IEServiceClient
{
    /// <summary>Idempotent on the request Id (a retry never records twice). Needs an open shift on this counter.</summary>
    Task<ApiResult<EServiceDto>> CreateAsync(CreateEServiceRequest request, CancellationToken ct = default);

    Task<ApiResult<PagedResult<EServiceDto>>> GetAsync(EServiceQuery query, CancellationToken ct = default);

    /// <summary>The counter's current shift: wallets, drawer cash, lines per type, count and income.</summary>
    Task<ApiResult<EServiceTodayDto>> GetTodayAsync(CancellationToken ct = default);

    Task<ApiResult<EServiceSettingsDto>> GetSettingsAsync(CancellationToken ct = default);

    Task<ApiResult<EServiceSettingsDto>> SaveSettingsAsync(EServiceSettingsDto settings, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<WalletDto>>> GetWalletsAsync(CancellationToken ct = default);

    Task<ApiResult<WalletMovementDto>> ChangeWalletAsync(WalletKind kind, WalletChangeRequest request, CancellationToken ct = default);

    /// <summary>Newest first.</summary>
    Task<ApiResult<PagedResult<WalletMovementDto>>> GetMovementsAsync(WalletKind kind, int page = 1, int pageSize = 20, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<BillerDto>>> GetBillersAsync(bool includeInactive = false, CancellationToken ct = default);

    Task<ApiResult<BillerDto>> CreateBillerAsync(SaveBillerRequest request, CancellationToken ct = default);

    Task<ApiResult<BillerDto>> UpdateBillerAsync(Guid id, SaveBillerRequest request, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<LoadPromoDto>>> GetLoadPromosAsync(bool includeInactive = false, CancellationToken ct = default);

    Task<ApiResult<LoadPromoDto>> CreateLoadPromoAsync(SaveLoadPromoRequest request, CancellationToken ct = default);

    Task<ApiResult<LoadPromoDto>> UpdateLoadPromoAsync(Guid id, SaveLoadPromoRequest request, CancellationToken ct = default);
}

public sealed class EServiceClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), IEServiceClient
{
    public Task<ApiResult<EServiceDto>> CreateAsync(CreateEServiceRequest request, CancellationToken ct = default) =>
        PostAsync<EServiceDto>("api/eservices", request, ct);

    public Task<ApiResult<PagedResult<EServiceDto>>> GetAsync(EServiceQuery query, CancellationToken ct = default) =>
        GetAsync<PagedResult<EServiceDto>>(new Query()
            .Add("from", query.From)
            .Add("to", query.To)
            .Add("type", query.Type?.ToString())
            .Add("shiftId", query.ShiftId)
            .Add("page", query.Page)
            .Add("pageSize", query.PageSize)
            .ToString("api/eservices"), ct);

    public Task<ApiResult<EServiceTodayDto>> GetTodayAsync(CancellationToken ct = default) =>
        GetAsync<EServiceTodayDto>("api/eservices/today", ct);

    public Task<ApiResult<EServiceSettingsDto>> GetSettingsAsync(CancellationToken ct = default) =>
        GetAsync<EServiceSettingsDto>("api/eservices/settings", ct);

    public Task<ApiResult<EServiceSettingsDto>> SaveSettingsAsync(EServiceSettingsDto settings, CancellationToken ct = default) =>
        PutAsync<EServiceSettingsDto>("api/eservices/settings", settings, ct);

    public Task<ApiResult<IReadOnlyList<WalletDto>>> GetWalletsAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<WalletDto>>("api/wallets", ct);

    public Task<ApiResult<WalletMovementDto>> ChangeWalletAsync(WalletKind kind, WalletChangeRequest request, CancellationToken ct = default) =>
        PostAsync<WalletMovementDto>($"api/wallets/{kind}/changes", request, ct);

    public Task<ApiResult<PagedResult<WalletMovementDto>>> GetMovementsAsync(WalletKind kind, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        GetAsync<PagedResult<WalletMovementDto>>(new Query().Add("page", page).Add("pageSize", pageSize).ToString($"api/wallets/{kind}/movements"), ct);

    public Task<ApiResult<IReadOnlyList<BillerDto>>> GetBillersAsync(bool includeInactive = false, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<BillerDto>>(new Query().Add("includeInactive", includeInactive ? "true" : null).ToString("api/billers"), ct);

    public Task<ApiResult<BillerDto>> CreateBillerAsync(SaveBillerRequest request, CancellationToken ct = default) =>
        PostAsync<BillerDto>("api/billers", request, ct);

    public Task<ApiResult<BillerDto>> UpdateBillerAsync(Guid id, SaveBillerRequest request, CancellationToken ct = default) =>
        PutAsync<BillerDto>($"api/billers/{id}", request, ct);

    public Task<ApiResult<IReadOnlyList<LoadPromoDto>>> GetLoadPromosAsync(bool includeInactive = false, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<LoadPromoDto>>(new Query().Add("includeInactive", includeInactive ? "true" : null).ToString("api/load-promos"), ct);

    public Task<ApiResult<LoadPromoDto>> CreateLoadPromoAsync(SaveLoadPromoRequest request, CancellationToken ct = default) =>
        PostAsync<LoadPromoDto>("api/load-promos", request, ct);

    public Task<ApiResult<LoadPromoDto>> UpdateLoadPromoAsync(Guid id, SaveLoadPromoRequest request, CancellationToken ct = default) =>
        PutAsync<LoadPromoDto>($"api/load-promos/{id}", request, ct);
}
