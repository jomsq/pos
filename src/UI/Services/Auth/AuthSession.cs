using Contracts.Auth;
using Contracts.Common;
using Microsoft.AspNetCore.Components.Authorization;
using UI.Services.Api;
using UI.Services.Counter;

namespace UI.Services.Auth;

public sealed record SessionUser(Guid Id, string Name, string Initials, UserRole Role, Guid? TerminalId)
{
    public bool IsCounterSession => TerminalId is not null;
}

/// <summary>Sign in and out, and who is signed in.</summary>
public sealed class AuthSession(
    TokenService tokens,
    IAuthClient auth,
    AuthenticationStateProvider authState,
    CartState cart,
    CounterSession counter)
{
    public async Task SignInAsync(AuthResponse response, CancellationToken ct = default)
    {
        cart.Clear();
        counter.Reset();
        await tokens.SetAsync(response, ct);
        await RefreshAuthStateAsync();
    }

    public async Task SignOutAsync(CancellationToken ct = default)
    {
        var stored = await tokens.GetAsync(ct);
        if (stored is not null && !string.IsNullOrEmpty(stored.RefreshToken))
        {
            // Best effort: the token is dropped locally even when the API is unreachable.
            await auth.LogoutAsync(new LogoutRequest(stored.RefreshToken), ct);
        }

        cart.Clear();
        counter.Reset();
        await tokens.ClearAsync(ct);
        await RefreshAuthStateAsync();
    }

    /// <summary>Makes sure the router sees the new state before the caller navigates.</summary>
    private Task RefreshAuthStateAsync() => authState is PosAuthStateProvider pos ? pos.RefreshAsync() : Task.CompletedTask;

    public async Task<SessionUser?> GetUserAsync()
    {
        var state = await authState.GetAuthenticationStateAsync();
        var user = state.User;
        if (user.Identity?.IsAuthenticated != true || user.UserId() is not { } id || user.RoleOf() is not { } role)
        {
            return null;
        }

        var name = user.DisplayName();
        return new SessionUser(id, name, JwtClaims.Initials(name), role, user.TerminalIdOf());
    }
}
