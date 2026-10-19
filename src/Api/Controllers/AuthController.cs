using Application.Auth;
using Contracts.Auth;
using Contracts.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IAuthService auth) : ControllerBase
{
    [AllowAnonymous]
    [HttpPost("login")]
    public Task<AuthResponse> Login(LoginRequest request, CancellationToken ct) => auth.LoginAsync(request, ct);

    [AllowAnonymous]
    [HttpPost("pin-login")]
    public Task<AuthResponse> PinLogin(
        PinLoginRequest request,
        [FromHeader(Name = PosHeaders.TerminalKey)] string? terminalKey,
        CancellationToken ct) => auth.PinLoginAsync(terminalKey, request, ct);

    [AllowAnonymous]
    [HttpPost("refresh")]
    public Task<AuthResponse> Refresh(RefreshRequest request, CancellationToken ct) => auth.RefreshAsync(request, ct);

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(LogoutRequest request, CancellationToken ct)
    {
        await auth.LogoutAsync(request, ct);
        return NoContent();
    }

    [HttpGet("me")]
    public Task<UserInfo> Me(CancellationToken ct) => auth.MeAsync(ct);
}
