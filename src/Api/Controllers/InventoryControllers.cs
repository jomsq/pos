using Application.Inventory;
using Contracts.Common;
using Contracts.Inventory;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/stock-receipts")]
public sealed class StockReceiptsController(IStockReceiptService receipts) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<StockReceiptDto>> List(
        [FromQuery] ReceiptStatus? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        receipts.ListAsync(status, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<StockReceiptDto> Get(Guid id, CancellationToken ct) => receipts.GetAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<StockReceiptDto>> Create(SaveStockReceiptRequest request, CancellationToken ct)
    {
        var receipt = await receipts.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = receipt.Id }, receipt);
    }

    [HttpPut("{id:guid}")]
    public Task<StockReceiptDto> Update(Guid id, SaveStockReceiptRequest request, CancellationToken ct) => receipts.UpdateAsync(id, request, ct);

    [HttpPost("{id:guid}/post")]
    public Task<StockReceiptDto> Post(Guid id, CancellationToken ct) => receipts.PostAsync(id, ct);
}

[ApiController]
[Route("api/stock-adjustments")]
public sealed class StockAdjustmentsController(IStockAdjustmentService adjustments) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<StockAdjustmentDto>> List(
        [FromQuery] Guid? productId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        adjustments.ListAsync(productId, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<StockAdjustmentDto> Get(Guid id, CancellationToken ct) => adjustments.GetAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<StockAdjustmentDto>> Create(CreateAdjustmentRequest request, CancellationToken ct)
    {
        var adjustment = await adjustments.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = adjustment.Id }, adjustment);
    }
}

[ApiController]
[Route("api/stock-counts")]
public sealed class StockCountsController(IStockCountService counts) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<StockCountListItemDto>> List([FromQuery] StockCountStatus? status, CancellationToken ct) =>
        counts.ListAsync(status, ct);

    [HttpGet("{id:guid}")]
    public Task<StockCountDto> Get(Guid id, CancellationToken ct) => counts.GetAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<StockCountDto>> Start(StartStockCountRequest request, CancellationToken ct)
    {
        var count = await counts.StartAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = count.Id }, count);
    }

    [HttpPut("{id:guid}/lines/{productId:guid}")]
    public Task<StockCountLineDto> Record(Guid id, Guid productId, RecordCountRequest request, CancellationToken ct) =>
        counts.RecordAsync(id, productId, request, ct);

    [HttpPost("{id:guid}/post")]
    public Task<StockCountDto> Post(Guid id, CancellationToken ct) => counts.PostAsync(id, ct);

    [HttpPost("{id:guid}/cancel")]
    public Task<StockCountDto> Cancel(Guid id, CancellationToken ct) => counts.CancelAsync(id, ct);
}

[ApiController]
[Route("api/stock-movements")]
public sealed class StockMovementsController(IStockMovementService movements) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<StockMovementDto>> List(
        [FromQuery] Guid? productId,
        [FromQuery] MovementType? type,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        movements.ListAsync(new StockMovementQuery(productId, type, from, to, page, pageSize), ct);
}

[ApiController]
[Route("api/lots")]
public sealed class LotsController(ILotService lots, IStockAdjustmentService adjustments) : ControllerBase
{
    [HttpGet("expiry")]
    public Task<ExpirySummaryDto> Expiry(CancellationToken ct) => lots.GetExpiryAsync(ct);

    [HttpPost("{id:guid}/write-off")]
    public Task<StockAdjustmentDto> WriteOff(Guid id, LotWriteOffRequest request, CancellationToken ct) =>
        adjustments.WriteOffLotAsync(id, request, ct);

    [HttpPut("{id:guid}/flag")]
    public Task<LotDto> Flag(Guid id, LotFlagRequest request, CancellationToken ct) => lots.FlagAsync(id, request, ct);
}

[ApiController]
[Route("api/inventory")]
public sealed class InventoryController(IInventorySummaryService summary) : ControllerBase
{
    [HttpGet("summary")]
    public Task<InventorySummaryDto> Summary(CancellationToken ct) => summary.GetAsync(ct);
}
