using Contracts.Auth;

namespace UI.Services.Api;

public interface ITerminalClient
{
    /// <summary>Needs the X-Terminal-Key header (added by TerminalKeyHandler).</summary>
    Task<ApiResult<TerminalDto>> GetCurrentAsync(CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<CounterUserDto>>> GetCounterUsersAsync(CancellationToken ct = default);

    Task<ApiResult<IReadOnlyList<TerminalDto>>> ListAsync(CancellationToken ct = default);

    Task<ApiResult<RegisterTerminalResponse>> RegisterAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<TerminalDto>> UpdateAsync(Guid id, UpdateTerminalRequest request, CancellationToken ct = default);
}

public sealed class TerminalClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), ITerminalClient
{
    public Task<ApiResult<TerminalDto>> GetCurrentAsync(CancellationToken ct = default) =>
        GetAsync<TerminalDto>("api/terminals/current", ct);

    public Task<ApiResult<IReadOnlyList<CounterUserDto>>> GetCounterUsersAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<CounterUserDto>>("api/terminals/current/users", ct);

    public Task<ApiResult<IReadOnlyList<TerminalDto>>> ListAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<TerminalDto>>("api/terminals", ct);

    public Task<ApiResult<RegisterTerminalResponse>> RegisterAsync(Guid id, CancellationToken ct = default) =>
        PostAsync<RegisterTerminalResponse>($"api/terminals/{id}/register", null, ct);

    public Task<ApiResult<TerminalDto>> UpdateAsync(Guid id, UpdateTerminalRequest request, CancellationToken ct = default) =>
        PutAsync<TerminalDto>($"api/terminals/{id}", request, ct);
}
