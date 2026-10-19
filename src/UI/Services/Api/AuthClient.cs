using Contracts.Auth;

namespace UI.Services.Api;

public interface IAuthClient
{
    Task<ApiResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default);

    Task<ApiResult<AuthResponse>> PinLoginAsync(PinLoginRequest request, CancellationToken ct = default);

    Task<ApiResult<AuthResponse>> RefreshAsync(RefreshRequest request, CancellationToken ct = default);

    Task<ApiResult> LogoutAsync(LogoutRequest request, CancellationToken ct = default);

    Task<ApiResult<UserInfo>> MeAsync(CancellationToken ct = default);
}

public sealed class AuthClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), IAuthClient
{
    public Task<ApiResult<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken ct = default) =>
        PostAsync<AuthResponse>("api/auth/login", request, ct);

    public Task<ApiResult<AuthResponse>> PinLoginAsync(PinLoginRequest request, CancellationToken ct = default) =>
        PostAsync<AuthResponse>("api/auth/pin-login", request, ct);

    public Task<ApiResult<AuthResponse>> RefreshAsync(RefreshRequest request, CancellationToken ct = default) =>
        PostAsync<AuthResponse>("api/auth/refresh", request, ct);

    public Task<ApiResult> LogoutAsync(LogoutRequest request, CancellationToken ct = default) =>
        SendNoContentAsync(HttpMethod.Post, "api/auth/logout", request, ct);

    public Task<ApiResult<UserInfo>> MeAsync(CancellationToken ct = default) =>
        GetAsync<UserInfo>("api/auth/me", ct);
}
