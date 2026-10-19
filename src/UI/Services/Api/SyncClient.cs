using System.Globalization;
using Contracts.Sync;

namespace UI.Services.Api;

/// <summary>
/// Talks to the Phase 5 sync endpoints. Goes through the authenticated <see cref="ApiClients.Default"/> client so
/// both the counter Bearer token and the <c>X-Terminal-Key</c> header are sent: the catalog pull works with the key
/// alone (before login), while draining operations needs the cashier's token (the server takes each op's cashier
/// from the authenticated user). The desktop <c>SyncEngine</c> resolves this through a scope per call.
/// </summary>
public interface ISyncClient
{
    /// <summary>GET /api/sync/catalog?since={version}. Pass 0 (or omit) for a full snapshot, else a delta.</summary>
    Task<ApiResult<CatalogSnapshotDto>> GetCatalogAsync(long sinceVersion = 0, CancellationToken ct = default);

    /// <summary>POST /api/sync/operations. Needs an owned-sequence terminal and a signed-in cashier.</summary>
    Task<ApiResult<SyncBatchResultDto>> PostOperationsAsync(SyncBatchRequest request, CancellationToken ct = default);
}

public sealed class SyncClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), ISyncClient
{
    public Task<ApiResult<CatalogSnapshotDto>> GetCatalogAsync(long sinceVersion = 0, CancellationToken ct = default) =>
        GetAsync<CatalogSnapshotDto>(
            sinceVersion > 0
                ? "api/sync/catalog?since=" + sinceVersion.ToString(CultureInfo.InvariantCulture)
                : "api/sync/catalog",
            ct);

    public Task<ApiResult<SyncBatchResultDto>> PostOperationsAsync(SyncBatchRequest request, CancellationToken ct = default) =>
        PostAsync<SyncBatchResultDto>("api/sync/operations", request, ct);
}
