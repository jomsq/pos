using System.Text.Json;
using UI.Platform;

namespace Web.Platform;

/// <summary>
/// The counter key registered in this browser (localStorage), or the TerminalKey from configuration
/// (only set in appsettings.Development.json).
/// </summary>
public sealed class BrowserTerminalStore(BrowserStorage storage, WebHostOptions options) : ITerminalStore
{
    private const string Key = "pos.terminal";

    public async ValueTask<TerminalIdentity?> GetAsync(CancellationToken cancellationToken = default)
    {
        var json = await storage.GetAsync(Key);
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                var stored = JsonSerializer.Deserialize<TerminalIdentity>(json, JsonSerializerOptions.Web);
                if (!string.IsNullOrEmpty(stored?.Key))
                {
                    return stored;
                }
            }
            catch (JsonException)
            {
                // corrupt entry: fall through to the configured key
            }
        }

        return string.IsNullOrWhiteSpace(options.TerminalKey) ? null : new TerminalIdentity(options.TerminalKey);
    }

    public ValueTask SaveAsync(TerminalIdentity identity, CancellationToken cancellationToken = default) =>
        storage.SetAsync(Key, JsonSerializer.Serialize(identity, JsonSerializerOptions.Web));

    public ValueTask ClearAsync(CancellationToken cancellationToken = default) => storage.SetAsync(Key, null);
}

public sealed record WebHostOptions(string? TerminalKey);
