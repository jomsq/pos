using Contracts.Auth;

namespace UI.Services.Api;

public interface IApprovalClient
{
    Task<ApiResult<IReadOnlyList<CounterUserDto>>> GetApproversAsync(CancellationToken ct = default);

    Task<ApiResult<ApprovalResponse>> ApproveAsync(ApprovalRequest request, CancellationToken ct = default);
}

public sealed class ApprovalClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), IApprovalClient
{
    public Task<ApiResult<IReadOnlyList<CounterUserDto>>> GetApproversAsync(CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<CounterUserDto>>("api/approvals/approvers", ct);

    public Task<ApiResult<ApprovalResponse>> ApproveAsync(ApprovalRequest request, CancellationToken ct = default) =>
        PostAsync<ApprovalResponse>("api/approvals", request, ct);
}
