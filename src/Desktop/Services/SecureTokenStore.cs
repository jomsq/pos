using UI.Platform;

namespace Desktop.Services;

/// <summary>Tokens in MAUI SecureStorage (Windows DPAPI-protected settings, macOS Keychain).</summary>
public sealed class SecureTokenStore : ITokenStore
{
    private const string AccessKey = "pos.access";
    private const string RefreshKey = "pos.refresh";
    private const string ExpiresKey = "pos.expires";

    // If SecureStorage is unavailable (e.g. a misconfigured unpackaged install) the session lives in memory only.
    private StoredTokens? _fallback;

    public async ValueTask<StoredTokens?> GetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var refresh = await SecureStorage.Default.GetAsync(RefreshKey);
            if (string.IsNullOrEmpty(refresh))
            {
                return _fallback;
            }

            var access = await SecureStorage.Default.GetAsync(AccessKey);
            var expires = await SecureStorage.Default.GetAsync(ExpiresKey);
            return new StoredTokens(access, refresh, DateTime.TryParse(expires, null, System.Globalization.DateTimeStyles.RoundtripKind, out var at) ? at : null);
        }
        catch (Exception)
        {
            return _fallback;
        }
    }

    public async ValueTask SaveAsync(StoredTokens tokens, CancellationToken cancellationToken = default)
    {
        _fallback = tokens;
        try
        {
            await SecureStorage.Default.SetAsync(RefreshKey, tokens.RefreshToken);
            if (tokens.AccessToken is null)
            {
                SecureStorage.Default.Remove(AccessKey);
            }
            else
            {
                await SecureStorage.Default.SetAsync(AccessKey, tokens.AccessToken);
            }

            await SecureStorage.Default.SetAsync(ExpiresKey, tokens.ExpiresAt?.ToString("O") ?? "");
        }
        catch (Exception)
        {
            // keep the in-memory copy
        }
    }

    public ValueTask ClearAsync(CancellationToken cancellationToken = default)
    {
        _fallback = null;
        try
        {
            SecureStorage.Default.Remove(AccessKey);
            SecureStorage.Default.Remove(RefreshKey);
            SecureStorage.Default.Remove(ExpiresKey);
        }
        catch (Exception)
        {
            // nothing stored
        }

        return ValueTask.CompletedTask;
    }
}
