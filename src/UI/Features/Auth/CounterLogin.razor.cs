using Contracts.Auth;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using UI.Components;
using UI.Platform;
using UI.Services.Api;

namespace UI.Features.Auth;

/// <summary>Counter sign-in: pick your tile, enter your 4-digit PIN.</summary>
public partial class CounterLogin
{
    private static readonly string[] Chords = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "Backspace", "Enter", "Escape"];
    private readonly CancellationTokenSource _cts = new();
    private IReadOnlyList<CounterUserDto> _users = [];
    private IReadOnlyList<HardwareItem> _hardware = [];
    private TerminalDto? _terminal;
    private CounterUserDto? _selected;
    private string _pin = "";
    private string? _error;
    private bool _busy;
    private LoadState _state = LoadState.Loading;
    private DateTime _now = DateTime.Now;
    private IAsyncDisposable? _hotkeys;
    private PeriodicTimer? _timer;

    private enum LoadState
    {
        Loading,
        Ready,
        NotRegistered,
        Offline,
        Error,
    }

    [Inject] private IOfflineCapability OfflineCapability { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private bool CanSubmit => _selected is not null && _pin.Length == 4 && !_busy;

    private string CounterLine => _terminal is null ? "" : L["CounterLogin.CounterLine", _terminal.Name, _terminal.Code];

    protected override async Task OnInitializedAsync()
    {
        Network.Changed += OnNetworkChanged;
        await Network.InitializeAsync(_cts.Token);
        await LoadAsync();
        _ = RunClockAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _hotkeys = await Hotkeys.RegisterAsync(Chords, OnHotkeyAsync);
        }
    }

    private async Task LoadAsync()
    {
        _state = LoadState.Loading;
        var identity = await TerminalStore.GetAsync(_cts.Token);
        if (identity is null)
        {
            _state = LoadState.NotRegistered;
            await RefreshHardwareAsync();
            return;
        }

        var terminalTask = TerminalApi.GetCurrentAsync(_cts.Token);
        var usersTask = TerminalApi.GetCounterUsersAsync(_cts.Token);
        await Task.WhenAll(terminalTask, usersTask);
        var terminal = terminalTask.Result;
        var users = usersTask.Result;

        if (terminal.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (terminal.Status is ApiStatus.Unauthorized or ApiStatus.Forbidden or ApiStatus.NotFound)
        {
            _state = LoadState.NotRegistered;
        }
        else if (terminal.IsOffline || users.IsOffline)
        {
            _state = LoadState.Offline;
        }
        else if (!terminal.IsOk || !users.IsOk)
        {
            _state = LoadState.Error;
        }
        else
        {
            _terminal = terminal.Value;
            _users = users.Value!;
            _state = LoadState.Ready;
            if (_users.Count == 1)
            {
                _selected = _users[0];
            }
        }

        await RefreshHardwareAsync();
    }

    private async Task RefreshHardwareAsync()
    {
        var settings = _terminal is null
            ? PrinterSettings.Default
            : new PrinterSettings(_terminal.PaperWidth, _terminal.PrinterName, _terminal.AutoCut, _terminal.DrawerViaPrinter);
        _hardware = await Hardware.GetAsync(settings, _cts.Token);
    }

    private void Select(CounterUserDto user)
    {
        _selected = user;
        _pin = "";
        _error = null;
    }

    private async Task OnPinChanged(string value)
    {
        _pin = value;
        _error = null;
        if (_pin.Length == 4)
        {
            await SubmitAsync();
        }
    }

    private async Task OnHotkeyAsync(string chord)
    {
        if (_state != LoadState.Ready)
        {
            return;
        }

        switch (chord)
        {
            case "Enter":
                await SubmitAsync();
                break;
            case "Escape":
                _pin = "";
                _error = null;
                break;
            default:
                if (_selected is not null && !_busy)
                {
                    await OnPinChanged(PinPad.Apply(_pin, chord, 4));
                }

                break;
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task SubmitAsync()
    {
        if (!CanSubmit)
        {
            return;
        }

        _busy = true;
        _error = null;
        StateHasChanged();
        var result = await Auth.PinLoginAsync(new PinLoginRequest(_selected!.Id, _pin), _cts.Token);
        _busy = false;
        _pin = "";

        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (!result.IsOk)
        {
            _error = result.Status switch
            {
                ApiStatus.Locked => result.Problem.Message ?? L["CounterLogin.Locked"],
                ApiStatus.Offline => L["State.OfflineBody"],
                ApiStatus.Unauthorized or ApiStatus.Invalid or ApiStatus.Forbidden => L["CounterLogin.WrongPin"],
                _ => result.Problem.Message ?? L["State.ErrorBody"],
            };
            return;
        }

        await Session.SignInAsync(result.Value!);
        var user = await Session.GetUserAsync();
        if (user is null)
        {
            _error = L["State.ErrorBody"];
            return;
        }

        // Local-first: tell the offline store who is at the counter so local shifts and holds carry the cashier.
        if (OfflineCapability.IsOfflineCapable && Services.GetService<IOfflineSession>() is { } offlineSession)
        {
            await offlineSession.SetCashierAsync(user.Id, user.Name, _cts.Token);
        }

        var status = await Counter.LoadAsync(user, _cts.Token);
        if (status == ApiStatus.Cancelled)
        {
            return;
        }

        Nav.NavigateTo(Counter.Shift is null && status == ApiStatus.Ok ? Routes.ShiftOpen : Routes.Checkout);
    }

    private async Task RunClockAsync()
    {
        _timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        try
        {
            while (await _timer.WaitForNextTickAsync(_cts.Token))
            {
                _now = DateTime.Now;
                await InvokeAsync(StateHasChanged);
            }
        }
        catch (OperationCanceledException)
        {
            // page closed
        }
    }

    private void OnNetworkChanged(bool online) => _ = InvokeAsync(async () =>
    {
        await RefreshHardwareAsync();
        StateHasChanged();
    });

    public async ValueTask DisposeAsync()
    {
        Network.Changed -= OnNetworkChanged;
        await _cts.CancelAsync();
        _timer?.Dispose();
        _cts.Dispose();
        if (_hotkeys is not null)
        {
            await _hotkeys.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}
