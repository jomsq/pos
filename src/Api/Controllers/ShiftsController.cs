using Application.Shifts;
using Contracts.Shifts;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/shifts")]
public sealed class ShiftsController(IShiftService shifts) : ControllerBase
{
    [HttpGet("current")]
    public async Task<ActionResult<ShiftDto>> Current(CancellationToken ct) =>
        await shifts.GetCurrentAsync(ct) is { } shift ? shift : NoContent();

    [HttpGet("last-close")]
    public async Task<ActionResult<LastCloseDto>> LastClose(CancellationToken ct) =>
        await shifts.GetLastCloseAsync(ct) is { } last ? last : NoContent();

    [HttpPost]
    public async Task<ActionResult<ShiftDto>> Open(OpenShiftRequest request, CancellationToken ct)
    {
        var shift = await shifts.OpenAsync(request, ct);
        return Created($"/api/shifts/{shift.Id}", shift);
    }

    [HttpGet("{id:guid}/x-reading")]
    public Task<XReadingDto> XReading(Guid id, CancellationToken ct) => shifts.GetXReadingAsync(id, ct);

    [HttpPost("{id:guid}/close")]
    public Task<CloseShiftResponse> Close(Guid id, CloseShiftRequest request, CancellationToken ct) => shifts.CloseAsync(id, request, ct);
}
