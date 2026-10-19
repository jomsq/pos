using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace UI.Services.Auth;

/// <summary>Authentication state built from the access token's claims.</summary>
public sealed class PosAuthStateProvider : AuthenticationStateProvider, IDisposable
{
    private static readonly AuthenticationState Anonymous = new(new ClaimsPrincipal(new ClaimsIdentity()));
    private readonly TokenService _tokens;

    public PosAuthStateProvider(TokenService tokens)
    {
        _tokens = tokens;
        _tokens.Changed += OnTokensChanged;
    }

    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var stored = await _tokens.GetAsync();
        if (stored is null)
        {
            return Anonymous;
        }

        var access = stored.AccessToken;
        var expires = JwtClaims.ExpiresAt(access);
        if (access is null || (expires is not null && expires < DateTimeOffset.UtcNow.AddSeconds(30)))
        {
            access = await _tokens.RefreshAsync(access);
        }

        var principal = JwtClaims.ToPrincipal(access);
        return principal is null ? Anonymous : new AuthenticationState(principal);
    }

    public void Dispose() => _tokens.Changed -= OnTokensChanged;

    /// <summary>
    /// Notifies with an already-completed task: a pending task makes AuthorizeRouteView render its
    /// Authorizing content, which would tear down and recreate the current page mid-action.
    /// </summary>
    public async Task RefreshAsync()
    {
        var state = await GetAuthenticationStateAsync();
        NotifyAuthenticationStateChanged(Task.FromResult(state));
    }

    private async void OnTokensChanged()
    {
        try
        {
            await RefreshAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or OperationCanceledException)
        {
            // The app is shutting down.
        }
    }
}
