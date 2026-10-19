using Application.Sync;
using Contracts.Sync;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

/// <summary>
/// The offline sync protocol for installed desktop counters. Both endpoints identify the terminal from its
/// registered key (anonymous, via the X-Terminal-Key header) or from a counter token, so they are AllowAnonymous.
/// </summary>
[ApiController]
[Route("api/sync")]
[AllowAnonymous]
public sealed class SyncController(ISyncService sync) : ControllerBase
{
    /// <summary>The catalog a counter needs to sell offline. Pass the last Version back as ?since= for a delta.</summary>
    [HttpGet("catalog")]
    public Task<CatalogSnapshotDto> Catalog([FromQuery] long? since, CancellationToken ct) =>
        sync.GetCatalogAsync(since, ct);

    /// <summary>Drains a terminal's queued operations. Requires a terminal that owns its sequence (400 otherwise).</summary>
    [HttpPost("operations")]
    public Task<SyncBatchResultDto> Operations(SyncBatchRequest request, CancellationToken ct) =>
        sync.ApplyOperationsAsync(request, ct);
}
