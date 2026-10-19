using Application.Catalog;
using Application.Common;
using Application.HeldSales;
using Application.Sales;
using Application.Settings;
using Application.Shifts;
using Application.Terminals;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Settings;
using Contracts.Sync;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Application.Sync;

public interface ISyncService
{
    /// <summary>
    /// Everything an offline-capable counter needs to sell without the server. A full snapshot when
    /// <paramref name="since"/> is null/0 (or a delta would be as large as a full one); a delta otherwise.
    /// </summary>
    Task<CatalogSnapshotDto> GetCatalogAsync(long? since, CancellationToken ct);

    /// <summary>Applies a terminal's queued operations in Seq order, each idempotent and in its own transaction.</summary>
    Task<SyncBatchResultDto> ApplyOperationsAsync(SyncBatchRequest request, CancellationToken ct);
}

public sealed class SyncService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICatalogVersion catalogVersion,
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<SyncService> logger) : ISyncService
{
    public async Task<CatalogSnapshotDto> GetCatalogAsync(long? since, CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        var version = await catalogVersion.CurrentAsync(ct);
        var serverTime = clock.GetUtcNow().UtcDateTime;

        var full = since is null || since <= 0;
        List<Product> products;
        var removed = new List<Guid>();

        if (!full)
        {
            var sinceVersion = since!.Value;
            var changed = await ProductQuery()
                .Where(p => p.CatalogVersion > sinceVersion)
                .ToListAsync(ct);

            var activeCount = await db.Products.CountAsync(p => p.IsActive, ct);
            if (changed.Count(p => p.IsActive) >= activeCount)
            {
                // A delta as large as a full snapshot: just send the full one.
                full = true;
            }
            else
            {
                products = changed.Where(p => p.IsActive).ToList();
                removed = changed.Where(p => !p.IsActive).Select(p => p.Id).ToList();
                return await BuildAsync(terminal, version, serverTime, full: false, products, removed, ct);
            }
        }

        products = await ProductQuery().Where(p => p.IsActive).ToListAsync(ct);
        return await BuildAsync(terminal, version, serverTime, full: true, products, removed, ct);
    }

    private IQueryable<Product> ProductQuery() =>
        db.Products.AsNoTracking().Include(p => p.Tiers).Include(p => p.Units).AsSplitQuery().OrderBy(p => p.Name);

    private async Task<CatalogSnapshotDto> BuildAsync(
        Terminal terminal, long version, DateTime serverTime, bool full,
        List<Product> products, List<Guid> removed, CancellationToken ct)
    {
        var barcodes = new List<CatalogBarcodeDto>();
        foreach (var p in products)
        {
            if (!string.IsNullOrWhiteSpace(p.Barcode))
            {
                barcodes.Add(new CatalogBarcodeDto(p.Barcode, p.Id, p.BaseUnit, 1m));
            }

            foreach (var u in p.Units.Where(u => u.Sellable && !string.IsNullOrWhiteSpace(u.Barcode)))
            {
                barcodes.Add(new CatalogBarcodeDto(u.Barcode!, p.Id, u.Name, u.QtyInBase));
            }
        }

        var settings = SettingsService.ToDto(await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).FirstAsync(ct));

        var permissions = await db.RolePermissions.AsNoTracking()
            .OrderBy(p => p.Role).ThenBy(p => p.Key)
            .Select(p => new PermissionDto(p.Role, p.Key, p.Mode))
            .ToListAsync(ct);

        var customers = await db.Customers.AsNoTracking().Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => new CustomerDto(c.Id, c.Name, c.Type))
            .ToListAsync(ct);

        // The cached PIN hashes let a registered offline terminal verify an approval PIN without the server.
        var approvers = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.PinHash != null && (u.Role == UserRole.Manager || u.Role == UserRole.Owner))
            .OrderBy(u => u.Role).ThenBy(u => u.DisplayName)
            .Select(u => new ApproverPinDto(u.Id, u.DisplayName, u.Role, u.PinHash!))
            .ToListAsync(ct);

        return new CatalogSnapshotDto(
            version,
            serverTime,
            full,
            TerminalService.ToDto(terminal),
            settings,
            permissions,
            products.Select(ProductService.ToCounterDto).ToList(),
            barcodes,
            customers,
            approvers,
            removed);
    }

    public async Task<SyncBatchResultDto> ApplyOperationsAsync(SyncBatchRequest request, CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        if (!terminal.OwnsSequence)
        {
            throw new BadRequestException("terminal", "This counter does not own its sequence; it cannot post offline operations.");
        }

        var results = new List<SyncOpResultDto>();
        foreach (var op in request.Operations.OrderBy(o => o.Seq))
        {
            results.Add(await ApplyOneAsync(terminal.Id, op, ct));
        }

        return new SyncBatchResultDto(results);
    }

    private async Task<SyncOpResultDto> ApplyOneAsync(Guid terminalId, SyncOperationDto op, CancellationToken ct)
    {
        // Idempotency: a resent op returns its stored outcome and applies nothing.
        var prior = await db.SyncOpLogs.AsNoTracking().FirstOrDefaultAsync(l => l.ClientId == op.ClientId, ct);
        if (prior is not null)
        {
            var priorStatus = prior.Status == nameof(SyncOpStatus.Rejected) ? SyncOpStatus.Rejected : SyncOpStatus.AlreadyApplied;
            return new SyncOpResultDto(op.ClientId, priorStatus, prior.Message, prior.SiNo);
        }

        SyncOpStatus status;
        string? message = null;
        string? siNo = null;

        try
        {
            // A fresh DI scope per op isolates each one's DbContext and transaction, so a failure never pollutes the next.
            await using var scope = scopeFactory.CreateAsyncScope();
            var sp = scope.ServiceProvider;

            switch (op.Kind)
            {
                case SyncOpKind.OpenShift:
                    await sp.GetRequiredService<IShiftService>().OpenAsync(Required(op.OpenShift, "openShift"), ct);
                    status = SyncOpStatus.Accepted;
                    break;
                case SyncOpKind.Sale:
                    var (receipt, created) = await sp.GetRequiredService<ISaleService>().CreateAsync(Required(op.Sale, "sale"), ct);
                    siNo = receipt.SiNo;
                    status = created ? SyncOpStatus.Accepted : SyncOpStatus.AlreadyApplied;
                    break;
                case SyncOpKind.HoldSale:
                    await sp.GetRequiredService<IHeldSaleService>().HoldAsync(Required(op.HoldSale, "holdSale"), ct);
                    status = SyncOpStatus.Accepted;
                    break;
                case SyncOpKind.DeleteHeldSale:
                    status = await DeleteHeldAsync(sp, op, ct);
                    break;
                case SyncOpKind.CloseShift:
                    await sp.GetRequiredService<IShiftService>().CloseCurrentAsync(Required(op.CloseShift, "closeShift"), ct);
                    status = SyncOpStatus.Accepted;
                    break;
                default:
                    throw new BadRequestException("kind", $"Unknown sync operation kind {op.Kind}.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            status = SyncOpStatus.Rejected;
            message = (ex as AppException)?.Detail ?? ex.Message;
            logger.LogWarning(ex, "Sync op {ClientId} ({Kind}) on terminal {TerminalId} rejected: {Message}",
                op.ClientId, op.Kind, terminalId, message);
        }

        await RecordAsync(terminalId, op, status, message, siNo, ct);
        return new SyncOpResultDto(op.ClientId, status, message, siNo);
    }

    private static async Task<SyncOpStatus> DeleteHeldAsync(IServiceProvider sp, SyncOperationDto op, CancellationToken ct)
    {
        var id = op.DeleteHeldSaleId ?? throw new BadRequestException("deleteHeldSaleId", "The op is missing the held-sale id.");
        try
        {
            await sp.GetRequiredService<IHeldSaleService>().DeleteAsync(id, ct);
            return SyncOpStatus.Accepted;
        }
        catch (NotFoundException)
        {
            // The hold was already removed (e.g. by a shift close that drained earlier). Treat as done.
            return SyncOpStatus.AlreadyApplied;
        }
    }

    private async Task RecordAsync(
        Guid terminalId, SyncOperationDto op, SyncOpStatus status, string? message, string? siNo, CancellationToken ct)
    {
        // A dedicated scope keeps the log write clean of any entities left tracked by a failed op.
        await using var scope = scopeFactory.CreateAsyncScope();
        var sdb = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        sdb.SyncOpLogs.Add(new SyncOpLog
        {
            ClientId = op.ClientId,
            TerminalId = terminalId,
            Kind = op.Kind.ToString(),
            Seq = op.Seq,
            Status = status.ToString(),
            Message = message,
            SiNo = siNo,
            CreatedAt = clock.GetUtcNow().UtcDateTime,
        });
        await sdb.SaveChangesAsync(ct);
    }

    private static T Required<T>(T? value, string field) where T : class =>
        value ?? throw new BadRequestException(field, $"The {field} op is missing its payload.");
}
