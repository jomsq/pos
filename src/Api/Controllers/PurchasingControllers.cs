using Application.Purchasing;
using Application.Suppliers;
using Contracts.Common;
using Contracts.Inventory;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/suppliers")]
public sealed class SuppliersController(ISupplierService suppliers) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<SupplierDto>> List([FromQuery] bool includeInactive = false, CancellationToken ct = default) =>
        suppliers.ListAsync(includeInactive, ct);

    [HttpGet("{id:guid}")]
    public Task<SupplierDto> Get(Guid id, CancellationToken ct) => suppliers.GetAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<SupplierDto>> Create(SaveSupplierRequest request, CancellationToken ct)
    {
        var supplier = await suppliers.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = supplier.Id }, supplier);
    }

    [HttpPut("{id:guid}")]
    public Task<SupplierDto> Update(Guid id, SaveSupplierRequest request, CancellationToken ct) => suppliers.UpdateAsync(id, request, ct);
}

[ApiController]
[Route("api/purchase-orders")]
public sealed class PurchaseOrdersController(IPurchaseOrderService orders) : ControllerBase
{
    [HttpGet("summary")]
    public Task<PurchasingSummaryDto> Summary(CancellationToken ct) => orders.GetSummaryAsync(ct);

    [HttpGet]
    public Task<PagedResult<PurchaseOrderListItemDto>> List(
        [FromQuery] PoStatus? status,
        [FromQuery] Guid? supplierId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default) =>
        orders.ListAsync(status, supplierId, page, pageSize, ct);

    [HttpGet("{id:guid}")]
    public Task<PurchaseOrderDto> Get(Guid id, CancellationToken ct) => orders.GetAsync(id, ct);

    [HttpGet("suggestions")]
    public Task<IReadOnlyList<PoSuggestionDto>> Suggestions([FromQuery] Guid? supplierId, CancellationToken ct) =>
        orders.GetSuggestionsAsync(supplierId, ct);

    [HttpPost]
    public async Task<ActionResult<PurchaseOrderDto>> Create(SavePurchaseOrderRequest request, CancellationToken ct)
    {
        var po = await orders.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = po.Id }, po);
    }

    [HttpPut("{id:guid}")]
    public Task<PurchaseOrderDto> Update(Guid id, SavePurchaseOrderRequest request, CancellationToken ct) => orders.UpdateAsync(id, request, ct);

    [HttpPost("{id:guid}/send")]
    public Task<PurchaseOrderDto> Send(Guid id, SendPurchaseOrderRequest request, CancellationToken ct) => orders.SendAsync(id, request, ct);

    [HttpPost("{id:guid}/cancel")]
    public Task<PurchaseOrderDto> Cancel(Guid id, CancellationToken ct) => orders.CancelAsync(id, ct);
}
