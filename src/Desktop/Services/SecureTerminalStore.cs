using System.Text.Json;
using UI.Platform;

namespace Desktop.Services;

/// <summary>The counter key in SecureStorage; in Debug falls back to TerminalKey from appsettings.Development.json.</summary>
public sealed class SecureTerminalStore(DesktopOptions options) : ITerminalStore
{
    private const string Key = "pos.terminal";

    public async ValueTask<TerminalIdentity?> GetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(Key);
            if (!string.IsNullOrEmpty(json) && JsonSerializer.Deserialize<TerminalIdentity>(json, JsonSerializerOptions.Web) is { Key.Length: > 0 } stored)
            {
                return stored;
            }
        }
        catch (Exception)
        {
            // unreadable entry: fall back to config
        }

        return string.IsNullOrWhiteSpace(options.TerminalKey) ? null : new TerminalIdentity(options.TerminalKey);
    }

    public async ValueTask SaveAsync(TerminalIdentity identity, CancellationToken cancellationToken = default) =>
        await SecureStorage.Default.SetAsync(Key, JsonSerializer.Serialize(identity, JsonSerializerOptions.Web));

    public ValueTask ClearAsync(CancellationToken cancellationToken = default)
    {
        SecureStorage.Default.Remove(Key);
        return ValueTask.CompletedTask;
    }
}
