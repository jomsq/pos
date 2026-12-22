using Bunit;
using Contracts.Common;
using Contracts.Settings;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using UI.Features.Checkout;
using UI.Platform;
using UI.Services;
using UI.Services.Api;
using UI.Tests.Support;

namespace UI.Tests.Features;

/// <summary>The one-computer install: the API is on localhost, so only whether it answers decides "online".</summary>
public sealed class LocalServerNetworkStatusTests
{
    [Theory]
    [InlineData("http://localhost:5000", true)]
    [InlineData("http://LOCALHOST:5000/", true)]
    [InlineData("http://127.0.0.1:5000", true)]
    [InlineData("http://[::1]:5000", true)]
    [InlineData("http://pos.localhost:5000", true)]
    [InlineData("https://api.minigrocery.example", false)]
    [InlineData("http://192.168.1.10:5000", false)]
    [InlineData("http://localhost.example.com", false)]
    [InlineData("not a url", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsLoopback_RecognisesThisComputer(string? apiUrl, bool expected) =>
        LocalServerNetworkStatus.IsLoopback(apiUrl).Should().Be(expected);

    [Fact]
    public void ConnectionState_FollowsOnlyTheServer()
    {
        var health = new ApiHealth();
        using var reconnector = new ApiReconnector(health, _ => Task.FromResult(false), Timeout.InfiniteTimeSpan);
        using var connection = new ConnectionState(new LocalServerNetworkStatus(), health, reconnector);
        var changes = 0;
        connection.Changed += () => changes++;

        connection.IsOnline.Should().BeTrue();

        health.ReportUnreachable();
        connection.IsOnline.Should().BeFalse();

        health.ReportReachable();
        connection.IsOnline.Should().BeTrue();
        changes.Should().Be(2);
    }
}

public sealed class ApiReconnectorTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Does_not_probe_while_the_server_answers()
    {
        var health = new ApiHealth();
        var probes = 0;
        using var reconnector = new ApiReconnector(health, _ =>
        {
            Interlocked.Increment(ref probes);
            return Task.FromResult(true);
        }, Fast);

        await Task.Delay(100);

        probes.Should().Be(0);
    }

    [Fact]
    public async Task Probes_until_the_server_answers_then_reports_it_reachable()
    {
        var health = new ApiHealth();
        var probes = 0;
        var back = new TaskCompletionSource();
        health.Changed += () =>
        {
            if (health.IsReachable)
            {
                back.TrySetResult();
            }
        };
        using var reconnector = new ApiReconnector(health, _ => Task.FromResult(Interlocked.Increment(ref probes) >= 3), Fast);

        health.ReportUnreachable();
        await back.Task.WaitAsync(Patience);

        health.IsReachable.Should().BeTrue();
        probes.Should().Be(3);

        // The loop ends once the server answers.
        await Task.Delay(100);
        probes.Should().Be(3);
    }

    [Fact]
    public async Task A_probe_that_throws_counts_as_no_answer()
    {
        var health = new ApiHealth();
        var probes = 0;
        var back = new TaskCompletionSource();
        health.Changed += () =>
        {
            if (health.IsReachable)
            {
                back.TrySetResult();
            }
        };
        using var reconnector = new ApiReconnector(
            health,
            _ => Interlocked.Increment(ref probes) == 1 ? throw new HttpRequestException("refused") : Task.FromResult(true),
            Fast);

        health.ReportUnreachable();
        await back.Task.WaitAsync(Patience);

        probes.Should().Be(2);
    }

    [Fact]
    public async Task Starts_probing_at_once_when_created_while_unreachable()
    {
        var health = new ApiHealth();
        health.ReportUnreachable();
        var probed = new TaskCompletionSource();

        using var reconnector = new ApiReconnector(health, _ =>
        {
            probed.TrySetResult();
            return Task.FromResult(true);
        }, Fast);

        await probed.Task.WaitAsync(Patience);
    }

    [Fact]
    public async Task Stops_probing_after_dispose()
    {
        var health = new ApiHealth();
        var probes = 0;
        var reconnector = new ApiReconnector(health, _ =>
        {
            Interlocked.Increment(ref probes);
            return Task.FromResult(false);
        }, Fast);

        health.ReportUnreachable();
        await WaitUntilAsync(() => Volatile.Read(ref probes) > 0);
        reconnector.Dispose();
        await Task.Delay(50);
        var afterDispose = Volatile.Read(ref probes);

        await Task.Delay(150);

        Volatile.Read(ref probes).Should().Be(afterDispose);
    }

    [Fact]
    public async Task Repeated_failures_run_only_one_loop()
    {
        var health = new ApiHealth();
        var running = 0;
        var maxRunning = 0;
        var probes = 0;
        using var reconnector = new ApiReconnector(health, async ct =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref maxRunning, now);
            await Task.Delay(5, ct);
            Interlocked.Decrement(ref running);
            Interlocked.Increment(ref probes);
            return false;
        }, TimeSpan.FromMilliseconds(1));

        for (var i = 0; i < 20; i++)
        {
            // Each flip back to unreachable would start a loop if one were not already running.
            health.ReportReachable();
            health.ReportUnreachable();
            await Task.Delay(2);
        }

        await WaitUntilAsync(() => Volatile.Read(ref probes) >= 5);

        maxRunning.Should().Be(1);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            DateTime.UtcNow.Should().BeBefore(deadline, "the condition should have been met by now");
            await Task.Delay(5);
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}

/// <summary>The counter with the API on this PC and no network: everything works while the server answers.</summary>
public sealed class LocalServerCheckoutTests : PosTestContext
{
    public LocalServerCheckoutTests()
    {
        Services.AddSingleton<INetworkStatus>(new LocalServerNetworkStatus());
        SignInAtCounter();
        SetPermissions(new PermissionDto(UserRole.Cashier, PermissionKey.EServices, PermissionMode.Allowed));
    }

    [Fact]
    public void Server_answering_with_no_network_allows_paying_and_eservices()
    {
        Network.IsOnline.Returns(false); // The machine's own network state, which must no longer matter.
        Cart.Add(TestData.Coffee, 1);

        var cut = Render<Checkout>();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll(".offline").Should().BeEmpty();
            cut.Find("button.pay").HasAttribute("disabled").Should().BeFalse();
            cut.Find("button.eservices-btn").HasAttribute("disabled").Should().BeFalse();
        });
    }

    [Fact]
    public void Server_down_still_blocks_paying_and_eservices()
    {
        Services.GetRequiredService<ApiHealth>().ReportUnreachable();
        Cart.Add(TestData.Coffee, 1);

        var cut = Render<Checkout>();

        cut.WaitForAssertion(() =>
        {
            cut.Find(".offline").TextContent.Should().Contain("Offline");
            cut.Find("button.pay").HasAttribute("disabled").Should().BeTrue();
            var eservices = cut.Find("button.eservices-btn");
            eservices.HasAttribute("disabled").Should().BeTrue();
            eservices.TextContent.Should().Contain("Needs the server");
        });
    }
}
