using Microsoft.EntityFrameworkCore;

namespace Application.Common;

/// <summary>
/// A store-wide monotonic version bumped whenever a product, customer, setting, permission or terminal changes.
/// Offline terminals store it and pass it back as <c>since</c> to pull a catalog delta. Backed by the
/// <c>document_sequences</c> row with key "CATALOG".
/// </summary>
public interface ICatalogVersion
{
    /// <summary>The current store-wide catalog version (0 when nothing has ever changed).</summary>
    Task<long> CurrentAsync(CancellationToken ct);

    /// <summary>Advances the store-wide version by one and returns the new value (a single atomic statement).</summary>
    Task<long> BumpAsync(CancellationToken ct);
}

public sealed class CatalogVersion(IAppDbContext db) : ICatalogVersion
{
    public const string Key = "CATALOG";

    public async Task<long> CurrentAsync(CancellationToken ct)
    {
        var values = await db.Database
            .SqlQuery<long>($"SELECT COALESCE((SELECT next FROM document_sequences WHERE key = {Key}), 0) AS \"Value\"")
            .ToListAsync(ct);
        return values.Single();
    }

    public async Task<long> BumpAsync(CancellationToken ct)
    {
        var values = await db.Database.SqlQuery<long>($"""
            INSERT INTO document_sequences (key, next) VALUES ({Key}, 1)
            ON CONFLICT (key) DO UPDATE SET next = document_sequences.next + 1
            RETURNING next AS "Value"
            """).ToListAsync(ct);
        return values.Single();
    }
}
