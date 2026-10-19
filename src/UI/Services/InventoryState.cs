using Contracts.Inventory;
using UI.Services.Api;

namespace UI.Services;

/// <summary>
/// The inventory summary shared by the nav badge (expired lots) and the Inventory header (stock value at cost).
/// Pages refresh it after anything that changes stock so the badge stays current.
/// </summary>
public sealed class InventoryState(IInventoryClient inventory)
{
    private Task<ApiResult<InventorySummaryDto>>? _refreshing;

    public InventorySummaryDto? Summary { get; private set; }

    public event Action? Changed;

    public async Task<ApiResult<InventorySummaryDto>> RefreshAsync(CancellationToken ct = default)
    {
        // The layout and the page often ask at the same moment: share one request.
        _refreshing ??= LoadAsync(ct);
        try
        {
            return await _refreshing;
        }
        finally
        {
            _refreshing = null;
        }
    }

    private async Task<ApiResult<InventorySummaryDto>> LoadAsync(CancellationToken ct)
    {
        var result = await inventory.GetSummaryAsync(ct);
        if (result.IsOk)
        {
            Summary = result.Value;
            Changed?.Invoke();
        }

        return result;
    }
}
