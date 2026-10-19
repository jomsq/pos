using Application.Common;
using Contracts.Common;

namespace Api.Auth;

public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private HttpContext? Context => accessor.HttpContext;

    public bool IsAuthenticated => Context?.User.Identity?.IsAuthenticated == true;

    public Guid UserId => Guid.TryParse(Context?.User.FindFirst(PosClaims.Subject)?.Value, out var id)
        ? id
        : throw new UnauthorizedException("Not signed in.");

    public UserRole Role => Enum.TryParse<UserRole>(Context?.User.FindFirst(PosClaims.Role)?.Value, out var role)
        ? role
        : throw new UnauthorizedException("Not signed in.");

    public Guid? TokenTerminalId => Guid.TryParse(Context?.User.FindFirst(PosClaims.TerminalId)?.Value, out var id) ? id : null;

    public string? TerminalKey => Context?.Request.Headers[PosHeaders.TerminalKey].FirstOrDefault();
}
