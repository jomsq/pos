using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Desktop.Services;

/// <summary>
/// Appends log entries to a daily file under the app's data folder, so an installed counter leaves a trace of
/// what went wrong; the Release build has no other log. Blazor reports a component crash (the "Something went
/// wrong" bar) through ILogger, so its full exception lands here. Writing never throws: logging must not be
/// what takes the till down. Only messages and exceptions are written; nothing here reads tokens or PINs.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private const int KeepDays = 14;

    private readonly string _directory;
    private readonly Lock _lock = new();

    public FileLoggerProvider(string directory)
    {
        _directory = directory;
        try
        {
            Directory.CreateDirectory(directory);
            foreach (var file in Directory.EnumerateFiles(directory, "desktop-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-KeepDays))
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception)
        {
            // An unwritable folder means no log, not a crash.
        }
    }

    public string CurrentFile => Path.Combine(_directory, $"desktop-{DateTime.Now:yyyyMMdd}.log");

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
    }

    internal void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var entry = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(' ').Append(level.ToString().ToUpperInvariant())
            .Append(" [").Append(Environment.CurrentManagedThreadId).Append("] ")
            .Append(category).Append(": ").Append(message)
            .AppendLine();
        if (exception is not null)
        {
            entry.AppendLine(exception.ToString());
        }

        try
        {
            lock (_lock)
            {
                File.AppendAllText(CurrentFile, entry.ToString());
            }
        }
        catch (Exception)
        {
            // Disk full or file locked: drop the entry rather than the app.
        }
    }

    private sealed class FileLogger(FileLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                provider.Write(logLevel, category, formatter(state, exception), exception);
            }
        }
    }
}
