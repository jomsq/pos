using Contracts.Common;
using Microsoft.AspNetCore.Components;
using UI.Platform;
using UI.Services.Auth;

namespace UI.Features;

/// <summary>
/// Shared plumbing for back office pages gated by the permission matrix: resolves the signed-in role's mode for
/// <see cref="Permission"/>, sends people without access to their start page with a notice, registers page hotkeys
/// and cancels work when the page closes.
/// </summary>
public abstract class BackOfficePageBase : ComponentBase, IAsyncDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private IAsyncDisposable? _hotkeys;
    private bool _disposed;

    [Inject] protected AccessState Access { get; set; } = default!;

    [Inject] protected NavigationManager Nav { get; set; } = default!;

    [Inject] protected IHotkeyService Hotkeys { get; set; } = default!;

    protected CancellationToken Ct => _cts.Token;

    /// <summary>True once access is checked and the page may render its content.</summary>
    protected bool Ready { get; private set; }

    /// <summary>The signed-in role's mode for <see cref="Permission"/> (Allowed or Pin once ready).</summary>
    protected PermissionMode Mode { get; private set; } = PermissionMode.Denied;

    protected SessionUser? User => Access.User;

    protected abstract PermissionKey Permission { get; }

    /// <summary>Page name used in the "you don't have access" notice.</summary>
    protected abstract string FeatureName { get; }

    protected virtual IReadOnlyCollection<string> HotkeyChords => [];

    protected override async Task OnInitializedAsync()
    {
        Mode = await Access.ModeForAsync(Permission, Ct);
        if (_disposed)
        {
            return;
        }

        if (Access.User is null)
        {
            // [Authorize] sends anonymous visitors to the login page.
            return;
        }

        if (Mode == PermissionMode.Denied)
        {
            Nav.NavigateTo(Access.Deny(Permission, FeatureName), replace: true);
            return;
        }

        Ready = true;
        await OnReadyAsync();
    }

    /// <summary>Runs once access is confirmed.</summary>
    protected virtual Task OnReadyAsync() => Task.CompletedTask;

    protected virtual Task OnHotkeyAsync(string chord) => Task.CompletedTask;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (Ready && _hotkeys is null && HotkeyChords.Count > 0 && !_disposed)
        {
            _hotkeys = await Hotkeys.RegisterAsync(HotkeyChords, async chord =>
            {
                await InvokeAsync(async () =>
                {
                    await OnHotkeyAsync(chord);
                    StateHasChanged();
                });
            });
        }
    }

    protected virtual ValueTask DisposeCoreAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _cts.CancelAsync();
        if (_hotkeys is not null)
        {
            await _hotkeys.DisposeAsync();
        }

        await DisposeCoreAsync();

        // Not disposed: late continuations may still read Ct (it is cancelled, which they handle).
        GC.SuppressFinalize(this);
    }
}
