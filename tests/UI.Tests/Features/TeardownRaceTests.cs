using System.Security.Claims;
using Bunit;
using Contracts.Settings;
using Contracts.Shifts;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Features.Checkout;
using UI.Layout;
using UI.Services.Api;
using UI.Services.Auth;
using UI.Tests.Support;

namespace UI.Tests.Features;

/// <summary>
/// Reopening the installed counter redirects Home → Checkout, so layouts and pages are torn down while their
/// loads are still in flight. These pin the fixes for the "Something went wrong" bar that produced.
/// </summary>
public sealed class TeardownRaceTests : PosTestContext
{
    [Fact]
    public async Task Shared_permission_load_survives_one_caller_giving_up()
    {
        SignInBackOffice();
        var pending = new TaskCompletionSource<ApiResult<IReadOnlyList<PermissionDto>>>();
        Settings.GetPermissionsAsync(default).ReturnsForAnyArgs(pending.Task);
        var access = Services.GetRequiredService<AccessState>();

        using var leaving = new CancellationTokenSource();
        var first = access.EnsureLoadedAsync(leaving.Token);
        var second = access.EnsureLoadedAsync(CancellationToken.None);

        await leaving.CancelAsync();
        pending.SetResult(ApiResult<IReadOnlyList<PermissionDto>>.Success([]));

        await first.Invoking(t => t).Should().ThrowAsync<OperationCanceledException>();
        await second.Invoking(t => t).Should().NotThrowAsync("the page still on screen must get the permissions");
        access.User.Should().NotBeNull();
        await Settings.Received(1).GetPermissionsAsync(Arg.Is<CancellationToken>(t => !t.CanBeCanceled));
    }

    [Fact]
    public async Task A_finished_permission_load_is_not_reused_for_the_next_user()
    {
        // The substitute completes synchronously, so the shared load is already finished when it is stored:
        // it must not be handed to the next user as if it were still in flight.
        var auth = AddAuthorization();
        auth.SetAuthorized("Owner");
        auth.SetClaims(new Claim(JwtClaims.Subject, Guid.NewGuid().ToString()), new Claim(JwtClaims.Name, "Owner"), new Claim(JwtClaims.Role, "Owner"));
        var access = Services.GetRequiredService<AccessState>();
        await access.EnsureLoadedAsync();

        auth.SetClaims(new Claim(JwtClaims.Subject, Guid.NewGuid().ToString()), new Claim(JwtClaims.Name, "Liza M."), new Claim(JwtClaims.Role, "Manager"));
        await access.EnsureLoadedAsync();

        await Settings.Received(2).GetPermissionsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_counter_page_torn_down_mid_load_does_not_redirect_the_live_one()
    {
        SignInAtCounter();
        var shift = new TaskCompletionSource<ApiResult<ShiftDto>>();
        Shifts.GetCurrentAsync(default).ReturnsForAnyArgs(shift.Task);
        var nav = Services.GetRequiredService<NavigationManager>();

        Render<Checkout>();
        var before = nav.Uri;
        await DisposeComponentsAsync();

        // No open shift: a live Checkout would now send the cashier to /counter/shift/open.
        shift.SetResult(ApiResult<ShiftDto>.Fail(ApiStatus.NoContent));
        await Renderer.Dispatcher.InvokeAsync(() => { });

        nav.Uri.Should().Be(before, "a page nobody sees must not move the counter");
    }
}

/// <summary>
/// Watches for unobserved task exceptions, which are process-wide, so it runs alone: no other test's faults
/// can leak into it.
/// </summary>
[CollectionDefinition(nameof(UnobservedExceptions), DisableParallelization = true)]
public sealed class UnobservedExceptions;

[Collection(nameof(UnobservedExceptions))]
public sealed class LayoutTeardownTests : PosTestContext
{
    /// <summary>
    /// The counter log showed this as "ObjectDisposedException: The CancellationTokenSource has been disposed"
    /// from BackOfficeLayout.LoadAccessAsync: the layout read its token after Dispose had disposed the source.
    /// </summary>
    [Fact]
    public async Task Back_office_layout_torn_down_mid_load_throws_nothing()
    {
        var faults = new List<Exception>();
        void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e) => faults.Add(e.Exception);
        TaskScheduler.UnobservedTaskException += OnUnobserved;
        try
        {
            SignInBackOffice();
            var pending = new TaskCompletionSource<ApiResult<IReadOnlyList<PermissionDto>>>();
            Settings.GetPermissionsAsync(default).ReturnsForAnyArgs(pending.Task);

            Render<BackOfficeLayout>(p => p.Add(x => x.Body, (RenderFragment)(b => b.AddContent(0, "page"))));
            await DisposeComponentsAsync();
            pending.SetResult(ApiResult<IReadOnlyList<PermissionDto>>.Success([]));
            await Renderer.Dispatcher.InvokeAsync(() => { });

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            faults.Should().BeEmpty();
            await Inventory.DidNotReceiveWithAnyArgs().GetSummaryAsync(default);
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= OnUnobserved;
        }
    }
}
