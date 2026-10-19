using Contracts.Common;
using Contracts.Shifts;

namespace UI.Services.Api;

public interface IShiftClient
{
    /// <summary>NoContent when no shift is open on this terminal.</summary>
    Task<ApiResult<ShiftDto>> GetCurrentAsync(CancellationToken ct = default);

    Task<ApiResult<LastCloseDto>> GetLastCloseAsync(CancellationToken ct = default);

    Task<ApiResult<ShiftDto>> OpenAsync(OpenShiftRequest request, CancellationToken ct = default);

    Task<ApiResult<XReadingDto>> GetXReadingAsync(Guid shiftId, CancellationToken ct = default);

    Task<ApiResult<CloseShiftResponse>> CloseAsync(Guid shiftId, CloseShiftRequest request, CancellationToken ct = default);

    /// <summary>Idempotent on the request Id. Needs an open shift on this counter.</summary>
    Task<ApiResult<PaidOutDto>> CreatePaidOutAsync(CreatePaidOutRequest request, CancellationToken ct = default);

    /// <summary>The shift's paid-outs, oldest first; the caller's open shift when <paramref name="shiftId"/> is null.</summary>
    Task<ApiResult<IReadOnlyList<PaidOutDto>>> GetPaidOutsAsync(Guid? shiftId, CancellationToken ct = default);

    /// <summary>Not saved. The counter previews its own terminal; the back office passes <paramref name="terminalId"/>.</summary>
    Task<ApiResult<ZReadingDto>> PreviewZReadingAsync(Guid? terminalId, CancellationToken ct = default);

    Task<ApiResult<ZReadingDto>> RunZReadingAsync(RunZReadingRequest request, CancellationToken ct = default);

    Task<ApiResult<PagedResult<ZReadingListItemDto>>> GetZReadingsAsync(Guid? terminalId, int page = 1, int pageSize = 20, CancellationToken ct = default);

    Task<ApiResult<ZReadingDto>> GetZReadingAsync(Guid id, CancellationToken ct = default);

    Task<ApiResult<ZReadingDto>> ReprintZReadingAsync(Guid id, CancellationToken ct = default);
}

public sealed class ShiftClient(HttpClient http, ApiHealth health) : ApiClientBase(http, health), IShiftClient
{
    public Task<ApiResult<ShiftDto>> GetCurrentAsync(CancellationToken ct = default) =>
        GetAsync<ShiftDto>("api/shifts/current", ct);

    public Task<ApiResult<LastCloseDto>> GetLastCloseAsync(CancellationToken ct = default) =>
        GetAsync<LastCloseDto>("api/shifts/last-close", ct);

    public Task<ApiResult<ShiftDto>> OpenAsync(OpenShiftRequest request, CancellationToken ct = default) =>
        PostAsync<ShiftDto>("api/shifts", request, ct);

    public Task<ApiResult<XReadingDto>> GetXReadingAsync(Guid shiftId, CancellationToken ct = default) =>
        GetAsync<XReadingDto>($"api/shifts/{shiftId}/x-reading", ct);

    public Task<ApiResult<CloseShiftResponse>> CloseAsync(Guid shiftId, CloseShiftRequest request, CancellationToken ct = default) =>
        PostAsync<CloseShiftResponse>($"api/shifts/{shiftId}/close", request, ct);

    public Task<ApiResult<PaidOutDto>> CreatePaidOutAsync(CreatePaidOutRequest request, CancellationToken ct = default) =>
        PostAsync<PaidOutDto>("api/paid-outs", request, ct);

    public Task<ApiResult<IReadOnlyList<PaidOutDto>>> GetPaidOutsAsync(Guid? shiftId, CancellationToken ct = default) =>
        GetAsync<IReadOnlyList<PaidOutDto>>(new Query().Add("shiftId", shiftId).ToString("api/paid-outs"), ct);

    public Task<ApiResult<ZReadingDto>> PreviewZReadingAsync(Guid? terminalId, CancellationToken ct = default) =>
        GetAsync<ZReadingDto>(new Query().Add("terminalId", terminalId).ToString("api/z-readings/preview"), ct);

    public Task<ApiResult<ZReadingDto>> RunZReadingAsync(RunZReadingRequest request, CancellationToken ct = default) =>
        PostAsync<ZReadingDto>("api/z-readings", request, ct);

    public Task<ApiResult<PagedResult<ZReadingListItemDto>>> GetZReadingsAsync(Guid? terminalId, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        GetAsync<PagedResult<ZReadingListItemDto>>(new Query().Add("terminalId", terminalId).Add("page", page).Add("pageSize", pageSize).ToString("api/z-readings"), ct);

    public Task<ApiResult<ZReadingDto>> GetZReadingAsync(Guid id, CancellationToken ct = default) =>
        GetAsync<ZReadingDto>($"api/z-readings/{id}", ct);

    public Task<ApiResult<ZReadingDto>> ReprintZReadingAsync(Guid id, CancellationToken ct = default) =>
        PostAsync<ZReadingDto>($"api/z-readings/{id}/reprint", null, ct);
}
