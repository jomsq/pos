using Application.Common;
using Application.Reports;
using Application.Sales;
using Application.Shifts;
using Contracts.Common;
using Contracts.Reports;
using Contracts.Sales;
using Contracts.Shifts;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/refunds")]
public sealed class RefundsController(IRefundService refunds) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<RefundDto>> Create(CreateRefundRequest request, CancellationToken ct)
    {
        var (refund, created) = await refunds.CreateAsync(request, ct);
        return created ? CreatedAtAction(nameof(Get), new { id = refund.Id }, refund) : Ok(refund);
    }

    [HttpGet("{id:guid}")]
    public Task<RefundDto> Get(Guid id, CancellationToken ct) => refunds.GetAsync(id, ct);

    [HttpPost("{id:guid}/reprint")]
    public Task<RefundDto> Reprint(Guid id, CancellationToken ct) => refunds.ReprintAsync(id, ct);
}

[ApiController]
[Route("api/paid-outs")]
public sealed class PaidOutsController(IPaidOutService paidOuts) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<PaidOutDto>> Create(CreatePaidOutRequest request, CancellationToken ct)
    {
        var (paidOut, created) = await paidOuts.CreateAsync(request, ct);
        return created ? Created($"/api/paid-outs/{paidOut.Id}", paidOut) : Ok(paidOut);
    }

    [HttpGet]
    public Task<IReadOnlyList<PaidOutDto>> List([FromQuery] Guid? shiftId, CancellationToken ct) => paidOuts.ListAsync(shiftId, ct);
}

[ApiController]
[Route("api/z-readings")]
public sealed class ZReadingsController(IZReadingService readings) : ControllerBase
{
    [HttpGet("preview")]
    public Task<ZReadingDto> Preview([FromQuery] Guid? terminalId, CancellationToken ct) => readings.PreviewAsync(terminalId, ct);

    [HttpPost]
    public async Task<ActionResult<ZReadingDto>> Run(RunZReadingRequest request, CancellationToken ct)
    {
        var reading = await readings.RunAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = reading.Id }, reading);
    }

    [HttpGet]
    public Task<PagedResult<ZReadingListItemDto>> List(
        [FromQuery] Guid? terminalId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        readings.ListAsync(terminalId, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<ZReadingDto> Get(Guid id, CancellationToken ct) => readings.GetAsync(id, ct);

    [HttpPost("{id:guid}/reprint")]
    public Task<ZReadingDto> Reprint(Guid id, CancellationToken ct) => readings.ReprintAsync(id, ct);
}

[ApiController]
[Route("api/reports")]
public sealed class ReportsController(IReportService reports) : ControllerBase
{
    [HttpGet("sales")]
    public Task<SalesReportDto> Sales([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? terminalId, CancellationToken ct) =>
        reports.SalesAsync(Query(from, to, terminalId), ct);

    [HttpGet("sales-lines.csv")]
    public async Task<IActionResult> SalesLines([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? terminalId, CancellationToken ct) =>
        this.Csv(await reports.SalesLinesCsvAsync(Query(from, to, terminalId), ct));

    [HttpGet("daily.csv")]
    public async Task<IActionResult> Daily([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] Guid? terminalId, CancellationToken ct) =>
        this.Csv(await reports.DailyCsvAsync(Query(from, to, terminalId), ct));

    private static ReportQuery Query(DateOnly? from, DateOnly? to, Guid? terminalId) => new(
        from ?? throw new BadRequestException("from", "Pick the start date."),
        to ?? throw new BadRequestException("to", "Pick the end date."),
        terminalId);
}

public static class CsvResults
{
    /// <summary>A CSV download with Content-Disposition: attachment; filename="…".</summary>
    public static FileContentResult Csv(this ControllerBase controller, CsvFile file) =>
        controller.File(file.Content, CsvFile.ContentType, file.FileName);
}
