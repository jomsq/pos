namespace Offline.Tests.Support;

/// <summary>A throwaway on-disk SQLite database path that is deleted when the test disposes it.</summary>
internal sealed class TempDb : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), $"offline-test-{Guid.NewGuid():N}.db");

    public SqliteLocalStore Open() => new(Path);

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try
            {
                var file = Path + suffix;
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
            catch
            {
                // best effort cleanup
            }
        }
    }
}
