using Microsoft.AspNetCore.Components;
using UI.Platform;
using UI.Services;
using UI.Services.Api;
using UI.Services.Auth;
using UI.Services.Counter;

namespace UI.Features;

/// <summary>
/// Shared plumbing for counter screens: requires a PIN session on this counter, loads the counter session,
/// optionally requires an open shift, registers page hotkeys and cancels work when the page closes.
/// </summary>
public abstract class CounterPageBase : ComponentBase, IAsyncDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private IAsyncDisposable? _hotkeys;
    private bool _disposed;

    [Inject] protected AuthSession Session { get; set; } = default!;

    [Inject] protected CounterSession Counter { get; set; } = default!;

    [Inject] protected CartState Cart { get; set; } = default!;

    [Inject] protected ConnectionState Connection { get; set; } = default!;

    [Inject] protected IHotkeyService Hotkeys { get; set; } = default!;

    [Inject] protected NavigationManager Nav { get; set; } = default!;

    protected CancellationToken Ct => _cts.Token;

    /// <summary>True once the session is loaded and the page may render its content.</summary>
    protected bool Ready { get; private set; }

    /// <summary>Why the session could not load (Offline or Error); null while loading or when ready.</summary>
    protected ApiStatus? LoadFailure { get; private set; }

    /// <summary>Redirect to the shift opening screen when no shift is open.</summary>
    protected virtual bool RequiresShift => true;

    protected virtual IReadOnlyCollection<string> HotkeyChords => [];

    protected override async Task OnInitializedAsync()
    {
        Counter.Changed += OnSessionChanged;
        Connection.Changed += OnSessionChanged;
        await Connection.InitializeAsync(Ct);
        if (!_disposed)
        {
            await LoadSessionAsync();
        }
    }

    /// <summary>
    /// A counter page can be torn down while this runs (a redirect on reopen replaces it). After every await it
    /// stops if that happened, so a page nobody sees never redirects the live one or throws into the renderer.
    /// </summary>
    protected async Task LoadSessionAsync()
    {
        try
        {
            await LoadSessionCoreAsync();
        }
        catch (OperationCanceledException) when (_disposed)
        {
            // Torn down mid-load; nothing to show.
        }
    }

    private async Task LoadSessionCoreAsync()
    {
        LoadFailure = null;
        var user = await Session.GetUserAsync();
        if (_disposed)
        {
            return;
        }

        if (user is null || !user.IsCounterSession)
        {
            Nav.NavigateTo(Routes.CounterLogin, replace: true);
            return;
        }

        if (!Counter.IsLoaded || Counter.User?.Id != user.Id)
        {
            var status = await Counter.LoadAsync(user, Ct);
            if (_disposed || status == ApiStatus.Cancelled)
            {
                return;
            }

            if (status != ApiStatus.Ok)
            {
                LoadFailure = status is ApiStatus.Offline ? ApiStatus.Offline : ApiStatus.Error;
                return;
            }
        }

        if (RequiresShift && Counter.Shift is null)
        {
            Nav.NavigateTo(Routes.ShiftOpen, replace: true);
            return;
        }

        Cart.Rates = Counter.Rates;
        if (await OnCounterReadyAsync() && !_disposed)
        {
            Ready = true;
        }
    }

    /// <summary>Runs once the session is loaded. Return false to keep the page from rendering (e.g. after a redirect).</summary>
    protected virtual Task<bool> OnCounterReadyAsync() => Task.FromResult(true);

    protected virtual Task OnHotkeyAsync(string chord) => Task.CompletedTask;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (Ready && _hotkeys is null && HotkeyChords.Count > 0 && !_disposed)
        {
            _hotkeys = await Hotkeys.RegisterAsync(HotkeyChords, async chord =>
            {
                await OnHotkeyAsync(chord);
                await InvokeAsync(StateHasChanged);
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
        Counter.Changed -= OnSessionChanged;
        Connection.Changed -= OnSessionChanged;
        await _cts.CancelAsync();
        if (_hotkeys is not null)
        {
            await _hotkeys.DisposeAsync();
        }

        await DisposeCoreAsync();
        GC.SuppressFinalize(this);
    }

    private void OnSessionChanged() => _ = InvokeAsync(StateHasChanged);
}
