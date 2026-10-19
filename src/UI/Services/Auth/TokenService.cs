using Contracts.Auth;
using UI.Platform;
using UI.Services.Api;

namespace UI.Services.Auth;

/// <summary>
/// Owns the token pair and refreshes it. Singleton, because the HTTP handlers run outside the component scope.
/// A lock makes parallel 401s refresh only once.
/// </summary>
public sealed class TokenService(ITokenStore store, IHttpClientFactory httpFactory, ApiHealth health)
{
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    /// <summary>Raised after sign-in, refresh and sign-out.</summary>
    public event Action? Changed;

    public ValueTask<StoredTokens?> GetAsync(CancellationToken ct = default) => store.GetAsync(ct);

    public async Task SetAsync(AuthResponse response, CancellationToken ct = default)
    {
        await store.SaveAsync(new StoredTokens(response.AccessToken, response.RefreshToken, response.ExpiresAt), ct);
        Changed?.Invoke();
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await store.ClearAsync(ct);
        Changed?.Invoke();
    }

    /// <summary>
    /// Gets a new access token. Pass the token that failed: if another request already refreshed it,
    /// the new token is returned without calling the API again. Returns null when signed out.
    /// </summary>
    public async Task<string?> RefreshAsync(string? failedAccessToken, CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            var current = await store.GetAsync(ct);
            if (current is null || string.IsNullOrEmpty(current.RefreshToken))
            {
                return null;
            }

            if (current.AccessToken is not null && current.AccessToken != failedAccessToken)
            {
                return current.AccessToken;
            }

            var client = new AuthClient(httpFactory.CreateClient(ApiClients.Anonymous), health);
            var result = await client.RefreshAsync(new RefreshRequest(current.RefreshToken), ct);
            if (result.IsOk)
            {
                var response = result.Value!;
                await store.SaveAsync(new StoredTokens(response.AccessToken, response.RefreshToken, response.ExpiresAt), ct);
                Changed?.Invoke();
                return response.AccessToken;
            }

            if (result.Status is ApiStatus.Offline or ApiStatus.Cancelled or ApiStatus.Error)
            {
                // Keep the session; the request fails and the page shows offline/error.
                return null;
            }

            await store.ClearAsync(ct);
            Changed?.Invoke();
            return null;
        }
        finally
        {
            _refreshLock.Release();
        }
    }
}
