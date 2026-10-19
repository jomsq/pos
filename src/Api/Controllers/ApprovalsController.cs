using Application.Approvals;
using Contracts.Auth;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/approvals")]
public sealed class ApprovalsController(IApprovalService approvals) : ControllerBase
{
    [HttpGet("approvers")]
    public Task<IReadOnlyList<CounterUserDto>> Approvers(CancellationToken ct) => approvals.GetApproversAsync(ct);

    [HttpPost]
    public Task<ApprovalResponse> Create(ApprovalRequest request, CancellationToken ct) => approvals.CreateAsync(request, ct);
}
