using Application.Common;
using Contracts.Auth;
using Contracts.Common;
using Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Application.Auth;

public interface IAccessTokenService
{
    (string Token, DateTime ExpiresAt) Create(AppUser user, Guid? terminalId);
}

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct);
    Task<AuthResponse> PinLoginAsync(string? terminalKey, PinLoginRequest request, CancellationToken ct);
    Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct);
    Task LogoutAsync(LogoutRequest request, CancellationToken ct);
    Task<UserInfo> MeAsync(CancellationToken ct);
}

public sealed class AuthService(
    IAppDbContext db,
    UserManager<AppUser> userManager,
    PinChecker pinChecker,
    ITerminalResolver terminals,
    IAccessTokenService accessTokens,
    ICurrentUser currentUser,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    private const string InvalidCredentials = "Invalid email or password.";

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct)
    {
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
        {
            throw new UnauthorizedException(InvalidCredentials);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            throw new LockedException("Too many failed sign-ins. Try again in 5 minutes.", user.LockoutEnd?.UtcDateTime ?? DateTime.UtcNow);
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user);
            if (await userManager.IsLockedOutAsync(user))
            {
                throw new LockedException("Too many failed sign-ins. Try again in 5 minutes.", user.LockoutEnd?.UtcDateTime ?? DateTime.UtcNow);
            }

            throw new UnauthorizedException(InvalidCredentials);
        }

        if (user.Role == UserRole.Cashier)
        {
            throw new ForbiddenException("Cashiers sign in with their PIN at a counter.");
        }

        await userManager.ResetAccessFailedCountAsync(user);
        return await IssueAsync(user, terminalId: null, ct);
    }

    public async Task<AuthResponse> PinLoginAsync(string? terminalKey, PinLoginRequest request, CancellationToken ct)
    {
        var terminal = await terminals.GetByKeyAsync(terminalKey, ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == request.UserId, ct);
        if (user is null || !user.IsActive || user.PinHash is null)
        {
            throw new UnauthorizedException("Wrong PIN.");
        }

        var result = pinChecker.Check(user, request.Pin);
        if (result != PinCheckResult.Ok)
        {
            await db.SaveChangesAsync(ct);
            if (result == PinCheckResult.Locked)
            {
                logger.LogWarning("PIN locked for user {UserId} on terminal {TerminalCode}", user.Id, terminal.Code);
                throw new LockedException("Too many wrong PINs. Try again in 5 minutes.", user.PinLockedUntil ?? DateTime.UtcNow);
            }

            throw new UnauthorizedException("Wrong PIN.");
        }

        return await IssueAsync(user, terminal.Id, ct);
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = SecureTokens.Hash(request.RefreshToken);
        var token = await db.RefreshTokens.Include(t => t.User).FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
            ?? throw new UnauthorizedException("Invalid refresh token.");

        if (token.RevokedAt is not null)
        {
            // A revoked token was used again: assume it leaked and revoke everything issued from it.
            await RevokeDescendantsAsync(token, now, ct);
            await db.SaveChangesAsync(ct);
            logger.LogWarning("Reuse of a revoked refresh token for user {UserId}; chain revoked", token.UserId);
            throw new UnauthorizedException("Invalid refresh token.");
        }

        if (token.ExpiresAt <= now || token.User is not { IsActive: true })
        {
            throw new UnauthorizedException("Invalid refresh token.");
        }

        var response = await IssueAsync(token.User, token.TerminalId, ct, replaced: token);
        return response;
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken ct)
    {
        var hash = SecureTokens.Hash(request.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is { RevokedAt: null })
        {
            token.RevokedAt = clock.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<UserInfo> MeAsync(CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == currentUser.UserId, ct)
            ?? throw new UnauthorizedException("User not found.");
        return ToInfo(user);
    }

    public static UserInfo ToInfo(AppUser user) => new(user.Id, user.DisplayName, user.Initials, user.Role);

    private async Task RevokeDescendantsAsync(RefreshToken token, DateTime now, CancellationToken ct)
    {
        var nextId = token.ReplacedById;
        var guard = 0;
        while (nextId is { } id && guard++ < 1000)
        {
            var next = await db.RefreshTokens.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (next is null)
            {
                break;
            }

            next.RevokedAt ??= now;
            nextId = next.ReplacedById;
        }
    }

    private async Task<AuthResponse> IssueAsync(AppUser user, Guid? terminalId, CancellationToken ct, RefreshToken? replaced = null)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var (accessToken, expiresAt) = accessTokens.Create(user, terminalId);
        var refreshValue = SecureTokens.Create();
        var refresh = new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            TokenHash = SecureTokens.Hash(refreshValue),
            TerminalId = terminalId,
            CreatedAt = now,
            ExpiresAt = now.AddDays(jwtOptions.Value.RefreshTokenDays),
        };
        db.RefreshTokens.Add(refresh);

        if (replaced is not null)
        {
            replaced.RevokedAt = now;
            replaced.ReplacedById = refresh.Id;
        }
        else
        {
            user.LastLoginAt = now;
        }

        await db.SaveChangesAsync(ct);
        return new AuthResponse(accessToken, refreshValue, expiresAt, ToInfo(user));
    }
}
