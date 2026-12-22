using Api.Hosting;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

/// <summary>
/// DatabaseStartupService.WaitForDatabaseAsync: after a reboot PostgreSQL may still be starting when the API
/// service starts, so connection failures are retried until a deadline instead of ending the process.
/// No database needed.
/// </summary>
public sealed class DatabaseWaitTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(10);

    [Fact]
    public async Task Returns_at_once_when_the_database_answers()
    {
        var calls = 0;

        await Wait(_ => { calls++; return Task.FromResult(true); }, TimeSpan.FromSeconds(5));

        calls.Should().Be(1);
    }

    [Fact]
    public async Task Keeps_retrying_through_refusals_and_errors_until_it_connects()
    {
        var calls = 0;

        await Wait(_ =>
        {
            calls++;
            return calls switch
            {
                1 => throw new InvalidOperationException("connection refused"),
                2 => Task.FromResult(false),
                3 => throw new TimeoutException("the database system is starting up"),
                _ => Task.FromResult(true),
            };
        }, TimeSpan.FromSeconds(5));

        calls.Should().Be(4);
    }

    [Fact]
    public async Task Gives_up_after_the_timeout_with_the_last_error()
    {
        var act = () => Wait(_ => throw new InvalidOperationException("connection refused"), TimeSpan.FromMilliseconds(100));

        var thrown = await act.Should().ThrowAsync<TimeoutException>();
        thrown.Which.InnerException.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("connection refused");
    }

    [Fact]
    public async Task Stops_when_the_host_is_shutting_down()
    {
        using var shutdown = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        var act = () => DatabaseStartupService.WaitForDatabaseAsync(
            _ => Task.FromResult(false), TimeSpan.FromMinutes(5), Fast, NullLogger.Instance, shutdown.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    private static Task Wait(Func<CancellationToken, Task<bool>> canConnect, TimeSpan timeout) =>
        DatabaseStartupService.WaitForDatabaseAsync(canConnect, timeout, Fast, NullLogger.Instance, CancellationToken.None);
}
