namespace Offline;

/// <summary>The clock the offline engine stamps sales and sync marks with. Injected so tests can control time.</summary>
public interface IOfflineClock
{
    DateTime UtcNow { get; }
}

/// <summary>The real clock.</summary>
public sealed class SystemOfflineClock : IOfflineClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
