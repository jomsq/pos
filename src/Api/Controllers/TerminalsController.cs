using Api.Auth;
using Application.Terminals;
using Contracts.Auth;
using Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/terminals")]
public sealed class TerminalsController(ITerminalService terminals) : ControllerBase
{
    [Authorize(Policy = Policies.Owner)]
    [HttpGet]
    public Task<IReadOnlyList<TerminalDto>> List(CancellationToken ct) => terminals.ListAsync(ct);

    [Authorize(Policy = Policies.Owner)]
    [HttpPost("{id:guid}/register")]
    public Task<RegisterTerminalResponse> Register(Guid id, CancellationToken ct) => terminals.RegisterAsync(id, ct);

    [AllowAnonymous]
    [HttpGet("current")]
    public Task<TerminalDto> Current([FromHeader(Name = PosHeaders.TerminalKey)] string? terminalKey, CancellationToken ct) =>
        terminals.GetCurrentAsync(terminalKey, ct);

    [AllowAnonymous]
    [HttpGet("current/users")]
    public Task<IReadOnlyList<CounterUserDto>> CurrentUsers(
        [FromHeader(Name = PosHeaders.TerminalKey)] string? terminalKey, CancellationToken ct) =>
        terminals.GetCounterUsersAsync(terminalKey, ct);

    [Authorize(Policy = Policies.Owner)]
    [HttpPut("{id:guid}")]
    public Task<TerminalDto> Update(Guid id, UpdateTerminalRequest request, CancellationToken ct) =>
        terminals.UpdateAsync(id, request, ct);
}
