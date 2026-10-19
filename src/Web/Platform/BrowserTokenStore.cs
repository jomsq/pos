using UI.Platform;

namespace Web.Platform;

/// <summary>
/// Access token in memory only; the refresh token in localStorage so a reload keeps the session
/// (accepted XSS risk: the app never renders untrusted HTML).
/// </summary>
public sealed class BrowserTokenStore(BrowserStorage storage) : ITokenStore
{
    private const string RefreshKey = "pos.refresh";
    private string? _access;
    private DateTime? _expiresAt;

    public async ValueTask<StoredTokens?> GetAsync(CancellationToken cancellationToken = default)
    {
        var refresh = await storage.GetAsync(RefreshKey);
        return string.IsNullOrEmpty(refresh) ? null : new StoredTokens(_access, refresh, _expiresAt);
    }

    public async ValueTask SaveAsync(StoredTokens tokens, CancellationToken cancellationToken = default)
    {
        _access = tokens.AccessToken;
        _expiresAt = tokens.ExpiresAt;
        await storage.SetAsync(RefreshKey, tokens.RefreshToken);
    }

    public async ValueTask ClearAsync(CancellationToken cancellationToken = default)
    {
        _access = null;
        _expiresAt = null;
        await storage.SetAsync(RefreshKey, null);
    }
}
