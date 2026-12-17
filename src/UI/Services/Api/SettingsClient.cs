using Contracts.Common;
using Contracts.Settings;

namespace UI.Services.Api;

public interface ISettingsClient
{
    /// <summary>GET /api/meta/client-version: the minimum and latest client versions, for the desktop update notice.</summary>
    Task<ApiResult<ClientVersionDto>> GetClientVersionAsync(CancellationToken ct = default);

    Task<ApiResult<StoreSettingsDto>> GetStoreAsync(CancellationToken ct = default);

    /// <summary>GET /api/settings/branding (anonymous): the store name for the sign-in screens and sidebar.</summary>
    Task<ApiResult<StoreBrandingDto>> GetBrandingAsync(CancellationToken ct = default);

    Task<ApiResult<StoreSettingsDto>> SaveStoreAsync(StoreSettingsDto settings, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<PermissionDto>>> GetPermissionsAsync(CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<PermissionDto>>> SavePermissionsAsync(UpdatePermissionsRequest request, CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<UserDto>>> GetUsersAsync(CancellationToken ct = default);

    Task<ApiResult<UserDto>> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default);

    Task<ApiResult<UserDto>> UpdateUserAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default);

    Task<ApiResult> ResetPinAsync(Guid id, ResetPinRequest request, CancellationToken ct = default);
}

public sealed class SettingsClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), ISettingsClient
{
    public Task<ApiResult<ClientVersionDto>> GetClientVersionAsync(CancellationToken ct = default) =>
        GetAsync<ClientVersionDto>("api/meta/client-version", ct);

    public Task<ApiResult<StoreSettingsDto>> GetStoreAsync(CancellationToken ct = default) =>
        GetAsync<StoreSettingsDto>("api/settings/store", ct);

    public Task<ApiResult<StoreBrandingDto>> GetBrandingAsync(CancellationToken ct = default) =>
        GetAsync<StoreBrandingDto>("api/settings/branding", ct);

    public Task<ApiResult<StoreSettingsDto>> SaveStoreAsync(StoreSettingsDto settings, CancellationToken ct = default) =>
        PutAsync<StoreSettingsDto>("api/settings/store", settings, ct);

    public Task<ApiResult<IReadOnlyList<PermissionDto>>> GetPermissionsAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<PermissionDto>>("api/settings/permissions", ct);

    public Task<ApiResult<IReadOnlyList<PermissionDto>>> SavePermissionsAsync(UpdatePermissionsRequest request, CancellationToken ct = default) =>
        PutAsync<IReadOnlyList<PermissionDto>>("api/settings/permissions", request, ct);

    public Task<ApiResult<IReadOnlyList<UserDto>>> GetUsersAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<UserDto>>("api/users", ct);

    public Task<ApiResult<UserDto>> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default) =>
        PostAsync<UserDto>("api/users", request, ct);

    public Task<ApiResult<UserDto>> UpdateUserAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default) =>
        PutAsync<UserDto>($"api/users/{id}", request, ct);

    public Task<ApiResult> ResetPinAsync(Guid id, ResetPinRequest request, CancellationToken ct = default) =>
        SendNoContentAsync(HttpMethod.Post, $"api/users/{id}/reset-pin", request, ct);
}
