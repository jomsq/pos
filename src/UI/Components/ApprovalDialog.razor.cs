using Contracts.Auth;
using Contracts.Common;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using UI.Platform;
using UI.Services.Api;

namespace UI.Components;

/// <summary>Manager PIN approval: picks an approver, takes a 4-digit PIN and calls POST /api/approvals.</summary>
public partial class ApprovalDialog
{
    private static readonly string[] Chords = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "Backspace", "Enter", "Escape"];
    private readonly CancellationTokenSource _cts = new();
    private IReadOnlyList<ApprovalApprover> _approvers = [];
    private Guid? _approverId;
    private string _pin = "";
    private string? _reason;
    private string? _error;
    private bool _busy;
    private bool _approversFailed;
    private IAsyncDisposable? _hotkeys;

    [Parameter, EditorRequired] public ApprovalAction Action { get; set; }

    [Parameter, EditorRequired] public string Title { get; set; } = "";

    [Parameter] public string Subject { get; set; } = "";

    [Parameter] public string? Detail { get; set; }

    /// <summary>When set, the manager must pick one (void reasons).</summary>
    [Parameter] public IReadOnlyList<string>? Reasons { get; set; }

    [Parameter] public string? DefaultReason { get; set; }

    [Parameter, EditorRequired] public string ApproveText { get; set; } = "";

    /// <summary>Red approve button (voids).</summary>
    [Parameter] public bool Danger { get; set; }

    [Parameter] public decimal? Amount { get; set; }

    [Parameter] public string? Context { get; set; }

    [Parameter] public EventCallback<ApprovalOutcome> OnApproved { get; set; }

    [Parameter] public EventCallback OnCancel { get; set; }

    [Inject] private IOfflineCapability OfflineCapability { get; set; } = default!;

    [Inject] private IServiceProvider Services { get; set; } = default!;

    private IOfflineApprovals? OfflineApprovals =>
        OfflineCapability.IsOfflineCapable ? Services.GetService<IOfflineApprovals>() : null;

    private bool Ready => _pin.Length == 4 && _approverId is not null && !_busy && (Reasons is not { Count: > 0 } || _reason is not null);

    private string ApproverName => _approvers.FirstOrDefault(a => a.Id == _approverId)?.DisplayName ?? "";

    protected override async Task OnInitializedAsync()
    {
        _reason = DefaultReason ?? Reasons?.FirstOrDefault();
        await LoadApproversAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            _hotkeys = await Hotkeys.RegisterAsync(Chords, OnHotkeyAsync);
        }
    }

    private async Task LoadApproversAsync()
    {
        _error = null;
        _approversFailed = false;

        // Local-first: an offline-capable counter reads the managers/owners from the cached store so the PIN picker
        // works with no network. The web host never registers IOfflineApprovals, so it falls through to the server.
        if (OfflineApprovals is { } offline)
        {
            _approvers = await offline.GetApproversAsync(_cts.Token);
            SelectDefaultApprover();
            return;
        }

        var result = await Approvals.GetApproversAsync(_cts.Token);
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            _approvers = result.Value!.Select(a => new ApprovalApprover(a.Id, a.DisplayName, a.Role)).ToList();
            SelectDefaultApprover();
        }
        else
        {
            _approversFailed = true;
            _error = result.IsOffline ? L["State.OfflineBody"] : L["Approval.ApproversFailed"];
        }
    }

    private void SelectDefaultApprover()
    {
        _approverId = (_approvers.FirstOrDefault(a => a.Role == UserRole.Manager) ?? _approvers.FirstOrDefault())?.Id;
        if (_approvers.Count == 0)
        {
            _error = L["Approval.NoApprovers"];
        }
    }

    private void SelectApprover(Guid id)
    {
        _approverId = id;
        _pin = "";
        _error = null;
    }

    private void OnPinChanged(string value)
    {
        _pin = value;
        if (_pin.Length > 0)
        {
            _error = _approversFailed ? _error : null;
        }
    }

    private async Task OnHotkeyAsync(string chord)
    {
        switch (chord)
        {
            case "Escape":
                await CancelAsync();
                return;
            case "Enter":
                await ApproveAsync();
                return;
            default:
                if (!_busy)
                {
                    OnPinChanged(PinPad.Apply(_pin, chord, 4));
                }

                break;
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task ApproveAsync()
    {
        if (!Ready)
        {
            return;
        }

        _busy = true;
        _error = null;
        var request = new ApprovalRequest(Action, _approverId!.Value, _pin, _reason, Amount, Context);

        // Local-first: offline the PIN is checked against the cached hash and the approver id travels on the
        // request, not a live token. The server trusts an OfflineApproverId from an owned-sequence terminal.
        if (OfflineApprovals is { } offline)
        {
            var name = await offline.VerifyAsync(request, _cts.Token);
            _busy = false;
            if (name is not null)
            {
                await OnApproved.InvokeAsync(new ApprovalOutcome(Token: "", name, _reason, OfflineApproverId: request.ApproverId));
                return;
            }

            _pin = "";
            _error = L["Approval.WrongPin"];
            StateHasChanged();
            return;
        }

        var result = await Approvals.ApproveAsync(request, _cts.Token);
        _busy = false;
        if (result.Status == ApiStatus.Cancelled)
        {
            return;
        }

        if (result.IsOk)
        {
            await OnApproved.InvokeAsync(new ApprovalOutcome(result.Value!.ApprovalToken, result.Value.ApproverName, _reason));
            return;
        }

        _pin = "";
        _error = result.Status switch
        {
            ApiStatus.Offline => L["State.OfflineBody"],
            ApiStatus.Locked => result.Problem.Message ?? L["Approval.Locked"],
            ApiStatus.Forbidden or ApiStatus.Unauthorized => result.Problem.Message ?? L["Approval.WrongPin"],
            _ => result.Problem.Message ?? L["State.ErrorBody"],
        };
        StateHasChanged();
    }

    private Task CancelAsync() => OnCancel.InvokeAsync();

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        _cts.Dispose();
        if (_hotkeys is not null)
        {
            await _hotkeys.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }
}
