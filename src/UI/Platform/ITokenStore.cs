namespace UI.Platform;

/// <summary>
/// Where the signed-in user's tokens live.
/// Desktop: MAUI SecureStorage. Web: access token in memory, refresh token in browser storage.
/// Register as a singleton: the HTTP handlers resolve it outside the component scope.
/// </summary>
public interface ITokenStore
{
    ValueTask<StoredTokens?> GetAsync(CancellationToken cancellationToken = default);

    ValueTask SaveAsync(StoredTokens tokens, CancellationToken cancellationToken = default);

    ValueTask ClearAsync(CancellationToken cancellationToken = default);
}

public sealed record StoredTokens(string? AccessToken, string RefreshToken, DateTime? ExpiresAt);
