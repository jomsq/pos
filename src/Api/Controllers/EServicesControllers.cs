using Application.EServices;
using Contracts.Common;
using Contracts.EServices;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("api/eservices")]
public sealed class EServicesController(IEServiceService eServices, IEServiceCatalogService catalog) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<EServiceDto>> Create(CreateEServiceRequest request, CancellationToken ct)
    {
        var (eService, created) = await eServices.CreateAsync(request, ct);
        return created ? Created($"/api/eservices/{eService.Id}", eService) : Ok(eService);
    }

    [HttpGet]
    public Task<PagedResult<EServiceDto>> List(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] EServiceType? type, [FromQuery] Guid? shiftId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        eServices.ListAsync(new EServiceQuery(from, to, type, shiftId, page, pageSize), ct);

    [HttpGet("today")]
    public Task<EServiceTodayDto> Today(CancellationToken ct) => eServices.TodayAsync(ct);

    [HttpGet("settings")]
    public Task<EServiceSettingsDto> GetSettings(CancellationToken ct) => catalog.GetSettingsAsync(ct);

    [HttpPut("settings")]
    public Task<EServiceSettingsDto> UpdateSettings(EServiceSettingsDto request, CancellationToken ct) => catalog.UpdateSettingsAsync(request, ct);
}

[ApiController]
[Route("api/wallets")]
public sealed class WalletsController(IWalletService wallets) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<WalletDto>> List(CancellationToken ct) => wallets.ListAsync(ct);

    [HttpPost("{kind}/changes")]
    public Task<WalletMovementDto> Change(WalletKind kind, WalletChangeRequest request, CancellationToken ct) =>
        wallets.ChangeAsync(kind, request, ct);

    [HttpGet("{kind}/movements")]
    public Task<PagedResult<WalletMovementDto>> Movements(
        WalletKind kind, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default) =>
        wallets.MovementsAsync(kind, page, pageSize, ct);
}

[ApiController]
[Route("api/billers")]
public sealed class BillersController(IEServiceCatalogService catalog) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<BillerDto>> List([FromQuery] bool includeInactive = false, CancellationToken ct = default) =>
        catalog.ListBillersAsync(includeInactive, ct);

    [HttpGet("{id:guid}")]
    public Task<BillerDto> Get(Guid id, CancellationToken ct) => catalog.GetBillerAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<BillerDto>> Create(SaveBillerRequest request, CancellationToken ct)
    {
        var biller = await catalog.CreateBillerAsync(request, ct);
        return Created($"/api/billers/{biller.Id}", biller);
    }

    [HttpPut("{id:guid}")]
    public Task<BillerDto> Update(Guid id, SaveBillerRequest request, CancellationToken ct) => catalog.UpdateBillerAsync(id, request, ct);
}

[ApiController]
[Route("api/load-promos")]
public sealed class LoadPromosController(IEServiceCatalogService catalog) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<LoadPromoDto>> List([FromQuery] bool includeInactive = false, CancellationToken ct = default) =>
        catalog.ListPromosAsync(includeInactive, ct);

    [HttpGet("{id:guid}")]
    public Task<LoadPromoDto> Get(Guid id, CancellationToken ct) => catalog.GetPromoAsync(id, ct);

    [HttpPost]
    public async Task<ActionResult<LoadPromoDto>> Create(SaveLoadPromoRequest request, CancellationToken ct)
    {
        var promo = await catalog.CreatePromoAsync(request, ct);
        return Created($"/api/load-promos/{promo.Id}", promo);
    }

    [HttpPut("{id:guid}")]
    public Task<LoadPromoDto> Update(Guid id, SaveLoadPromoRequest request, CancellationToken ct) => catalog.UpdatePromoAsync(id, request, ct);
}
