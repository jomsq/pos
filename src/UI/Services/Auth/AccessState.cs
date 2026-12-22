using Contracts.Common;
using Contracts.Settings;
using Microsoft.Extensions.Localization;
using UI.Resources;
using UI.Services.Api;

namespace UI.Services.Auth;

/// <summary>
/// Who is signed in to the back office and what the permission matrix lets them do, plus the one-off notice shown
/// after a page redirected someone who isn't allowed in. The matrix is cached briefly; on failure the defaults apply
/// (the API enforces the real rules either way).
/// </summary>
public sealed class AccessState(AuthSession session, ISettingsClient settings, IStringLocalizer<Strings> l)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);
    private IReadOnlyList<PermissionDto>? _matrix;
    private Guid? _matrixUserId;
    private DateTime _loadedAt;
    private Task? _loading;

    public SessionUser? User { get; private set; }

    /// <summary>Message for the page the user was sent to; cleared once they move on.</summary>
    public string? Notice { get; private set; }

    /// <summary>Path (without query) the notice belongs to.</summary>
    public string? NoticePath { get; private set; }

    public event Action? Changed;

    public async Task EnsureLoadedAsync(CancellationToken ct = default)
    {
        var user = await session.GetUserAsync();
        User = user;
        if (user is null)
        {
            _matrix = null;
            _matrixUserId = null;
            return;
        }

        if (_matrix is not null && _matrixUserId == user.Id && DateTime.UtcNow - _loadedAt < CacheFor)
        {
            return;
        }

        // One load is shared by every caller, so it runs without any caller's token: a layout torn down mid-load
        // (a redirect on reopen) used to cancel it for the page still on screen. Each caller stops waiting on its
        // own token instead. A finished load is never reused: the cache check above decides whether to load again.
        if (_loading is null || _loading.IsCompleted)
        {
            _loading = LoadMatrixAsync(user.Id);
        }

        await _loading.WaitAsync(ct);
    }

    public async Task<PermissionMode> ModeForAsync(PermissionKey key, CancellationToken ct = default)
    {
        await EnsureLoadedAsync(ct);
        return ModeFor(key);
    }

    /// <summary>From the last load; Denied when nobody is signed in.</summary>
    public PermissionMode ModeFor(PermissionKey key) =>
        User is null ? PermissionMode.Denied : PermissionRules.Resolve(User.Role, _matrix ?? [], key);

    /// <summary>Where to send someone who may not open a page: the counter for PIN sessions, otherwise Products.</summary>
    public string FallbackRoute => User?.IsCounterSession == true || User?.Role == UserRole.Cashier ? Routes.Checkout : Routes.Products;

    /// <summary>Records the "you don't have access" notice for the fallback page.</summary>
    public string Deny(PermissionKey key, string feature)
    {
        var target = FallbackRoute;
        Notice = l["Access.Denied", feature, l["Perm." + key]];
        NoticePath = target;
        Changed?.Invoke();
        return target;
    }

    public void ClearNotice()
    {
        if (Notice is null)
        {
            return;
        }

        Notice = null;
        NoticePath = null;
        Changed?.Invoke();
    }

    private async Task LoadMatrixAsync(Guid userId)
    {
        var result = await settings.GetPermissionsAsync(CancellationToken.None);
        if (result.IsOk)
        {
            _matrix = result.Value!;
            _matrixUserId = userId;
            _loadedAt = DateTime.UtcNow;
        }
        else if (_matrixUserId != userId)
        {
            // Offline or not allowed to read it: use the defaults until the next try.
            _matrix = null;
        }
    }
}
