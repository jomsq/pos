using System.Runtime.Versioning;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.EventLog;

namespace Api.Tests;

/// <summary>
/// The Windows Event Log is the only log of the API service, and the default host lets only Warning and up
/// into it. "Waiting for the database" and "Database is ready" are Information, so appsettings.json raises
/// that one category for the EventLog provider; without it a slow start after a reboot leaves no trace.
/// </summary>
public sealed class EventLogLevelTests
{
    [Fact]
    public void Startup_progress_reaches_the_event_log_and_other_information_does_not()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // The Event Log provider only exists on Windows hosts.
        }

        using var factory = CreateEventLogOnlyFactory();

        factory.CreateLogger("Api.Hosting.DatabaseStartupService").IsEnabled(LogLevel.Information).Should().BeTrue();
        factory.CreateLogger("Application.Sales.SaleService").IsEnabled(LogLevel.Information).Should().BeFalse();
        factory.CreateLogger("Application.Sales.SaleService").IsEnabled(LogLevel.Warning).Should().BeTrue();
    }

    /// <summary>The API's real appsettings.json and the EventLog setup the default host builder applies on Windows.</summary>
    [SupportedOSPlatform("windows")]
    private static ILoggerFactory CreateEventLogOnlyFactory()
    {
        var settings = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        var configuration = new ConfigurationBuilder().AddJsonFile(settings, optional: false).Build();

        return LoggerFactory.Create(logging =>
        {
            logging.AddConfiguration(configuration.GetSection("Logging"));
            logging.AddEventLog();
            logging.AddFilter<EventLogLoggerProvider>(level => level >= LogLevel.Warning);
        });
    }
}
