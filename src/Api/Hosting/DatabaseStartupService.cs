using Infrastructure.Persistence;
using Infrastructure.Seed;
using Microsoft.EntityFrameworkCore;

namespace Api.Hosting;

/// <summary>
/// Brings the database up to date before the API serves anything: waits for PostgreSQL, migrates, seeds the
/// rows production needs, and runs the first-run bootstrap.
/// <para>
/// A hosted service, not code before <c>app.Run</c>: under Windows the service lifetime reports "started" to
/// the service control manager before hosted services run, so this work no longer counts against Windows'
/// start timeout. That timeout (45 s) was exceeded on a cold boot of an HDD-based till, Windows gave up, and a
/// start timeout is not a failure, so the service's recovery actions never restarted it. Hosted services start
/// before the web server (WebApplication adds it last), so no request is ever served against an un-migrated
/// database; and if this throws, the process exits with an error, which the recovery actions do act on.
/// </para>
/// </summary>
public sealed class DatabaseStartupService(
    IServiceScopeFactory scopes,
    IHostEnvironment environment,
    IConfiguration configuration,
    ILogger<DatabaseStartupService> logger) : IHostedService
{
    public static readonly TimeSpan DefaultWait = TimeSpan.FromSeconds(180);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(2);

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PosDbContext>();

        var wait = configuration.GetValue<int?>("Hosting:DatabaseWaitSeconds") is { } seconds
            ? TimeSpan.FromSeconds(seconds)
            : DefaultWait;
        await WaitForDatabaseAsync(db.Database.CanConnectAsync, wait, RetryInterval, logger, cancellationToken);

        // The service owns its schema, so migrate on every start. Sample data (the accounts in
        // docs/dev-accounts.md and the demo catalog) stays behind Development or Seed:Enabled; with it off the
        // seeder still writes store settings, the permission matrix, the catalog version and the e-service
        // wallets at zero, which a production database needs. FirstRunBootstrap then creates the first Owner
        // and counter, which no endpoint can create.
        await db.Database.MigrateAsync(cancellationToken);

        var sampleData = environment.IsDevelopment() || configuration.GetValue<bool>("Seed:Enabled");
        await scope.ServiceProvider.GetRequiredService<DatabaseSeeder>()
            .SeedAsync(sampleData, devTerminalKey: environment.IsDevelopment());

        await scope.ServiceProvider.GetRequiredService<FirstRunBootstrap>().RunAsync(cancellationToken);
        logger.LogInformation("Database is ready");
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Polls <paramref name="canConnect"/> until it returns true. Right after boot PostgreSQL may still be
    /// starting, so a refused or failed connection is retried rather than fatal. Throws a
    /// <see cref="TimeoutException"/> carrying the last error once <paramref name="timeout"/> has passed.
    /// </summary>
    public static async Task WaitForDatabaseAsync(
        Func<CancellationToken, Task<bool>> canConnect,
        TimeSpan timeout,
        TimeSpan interval,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        Exception? lastError = null;
        var announced = false;

        while (true)
        {
            try
            {
                if (await canConnect(cancellationToken))
                {
                    if (announced)
                    {
                        logger.LogInformation("Database is reachable");
                    }

                    return;
                }

                lastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                lastError = ex;
            }

            if (DateTime.UtcNow >= deadline)
            {
                logger.LogWarning(lastError, "Gave up waiting for the database after {Seconds} s", (int)timeout.TotalSeconds);
                throw new TimeoutException($"The database was not reachable within {(int)timeout.TotalSeconds} s.", lastError);
            }

            if (!announced)
            {
                announced = true;
                logger.LogInformation("Waiting for the database to accept connections (up to {Seconds} s)", (int)timeout.TotalSeconds);
            }

            await Task.Delay(interval, cancellationToken);
        }
    }
}
