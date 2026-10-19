using Application.HeldSales;
using Application.Sales;
using Contracts.Common;
using Contracts.Sales;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/sales")]
public sealed class SalesController(ISaleService sales, ISaleHistoryService history) : ControllerBase
{
    /// <summary>Sales history, newest first. A counter sees only its own sales.</summary>
    [HttpGet]
    public Task<PagedResult<SaleListItemDto>> List(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? siNo,
        [FromQuery] Guid? terminalId,
        [FromQuery] Guid? cashierId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default) =>
        history.ListAsync(new SaleQuery(from, to, siNo, terminalId, cashierId, page, pageSize), ct);

    [HttpGet("{id:guid}")]
    public Task<SaleDetailDto> Get(Guid id, CancellationToken ct) => history.GetAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<ReceiptDto>> Create(CreateSaleRequest request, CancellationToken ct)
    {
        var (receipt, created) = await sales.CreateAsync(request, ct);
        return created ? CreatedAtAction(nameof(Receipt), new { id = receipt.Id }, receipt) : Ok(receipt);
    }

    [HttpGet("{id:guid}/receipt")]
    public Task<ReceiptDto> Receipt(Guid id, CancellationToken ct) => sales.GetReceiptAsync(id, ct);

    [HttpGet("last")]
    public async Task<ActionResult<ReceiptDto>> Last(CancellationToken ct) =>
        await sales.GetLastAsync(ct) is { } receipt ? receipt : NoContent();

    [HttpPost("{id:guid}/reprint")]
    public Task<ReceiptDto> Reprint(Guid id, CancellationToken ct) => sales.ReprintAsync(id, ct);
}

[ApiController]
[Route("api/held-sales")]
public sealed class HeldSalesController(IHeldSaleService held) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<HeldSaleDto>> List(CancellationToken ct) => held.ListAsync(ct);

    [HttpPost]
    public async Task<ActionResult<HeldSaleDto>> Hold(HoldSaleRequest request, CancellationToken ct)
    {
        var sale = await held.HoldAsync(request, ct);
        return Created($"/api/held-sales/{sale.Id}", sale);
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await held.DeleteAsync(id, ct);
        return NoContent();
    }
}
