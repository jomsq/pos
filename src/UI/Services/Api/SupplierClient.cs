using Contracts.Inventory;

namespace UI.Services.Api;

public interface ISupplierClient
{
    Task<ApiResult<IReadOnlyList<SupplierDto>>> GetSuppliersAsync(bool includeInactive = false, CancellationToken ct = default);

    Task<ApiResult<SupplierDto>> GetSupplierAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<SupplierDto>> CreateSupplierAsync(SaveSupplierRequest request, CancellationToken ct = default);

    Task<ApiResult<SupplierDto>> UpdateSupplierAsync(Guid id, SaveSupplierRequest request, CancellationToken ct = default);
}

public sealed class SupplierClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), ISupplierClient
{
    public Task<ApiResult<IReadOnlyList<SupplierDto>>> GetSuppliersAsync(bool includeInactive = false, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<SupplierDto>>("api/suppliers" + (includeInactive ? "?includeInactive=true" : ""), ct);

    public Task<ApiResult<SupplierDto>> GetSupplierAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<SupplierDto>($"api/suppliers/{id}", ct);

    public Task<ApiResult<SupplierDto>> CreateSupplierAsync(SaveSupplierRequest request, CancellationToken ct = default) =>
        PostAsync<SupplierDto>("api/suppliers", request, ct);

    public Task<ApiResult<SupplierDto>> UpdateSupplierAsync(Guid id, SaveSupplierRequest request, CancellationToken ct = default) =>
        PutAsync<SupplierDto>($"api/suppliers/{id}", request, ct);
}
