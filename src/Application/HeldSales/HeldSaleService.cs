using Application.Common;
using Application.Shifts;
using Contracts.Common;
using Contracts.Sales;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Application.HeldSales;

public interface IHeldSaleService
{
    Task<IReadOnlyList<HeldSaleDto>> ListAsync(CancellationToken ct);
    Task<HeldSaleDto> HoldAsync(HoldSaleRequest request, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
}

public sealed class HeldSaleService(
    IAppDbContext db,
    ITerminalResolver terminals,
    ICurrentUser currentUser,
    TimeProvider clock) : IHeldSaleService
{
    public async Task<IReadOnlyList<HeldSaleDto>> ListAsync(CancellationToken ct)
    {
        var shiftId = await OpenShiftIdAsync(ct);
        if (shiftId is null)
        {
            return [];
        }

        var held = await Query().Where(h => h.ShiftId == shiftId).OrderBy(h => h.HeldAt).ToListAsync(ct);
        return held.Select(ToDto).ToList();
    }

    public async Task<HeldSaleDto> HoldAsync(HoldSaleRequest request, CancellationToken ct)
    {
        var existing = await Query().FirstOrDefaultAsync(h => h.Id == request.Id, ct);
        if (existing is not null)
        {
            return ToDto(existing);
        }

        if (request.Lines.Count == 0)
        {
            throw new BadRequestException("lines", "Nothing to hold.");
        }

        var terminal = await terminals.GetCurrentAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Locks the open shift until commit, so a hold never lands on a shift that is being closed.
        var shift = await db.OpenShiftForUpdateAsync(terminal.Id, ct)
            ?? throw new ConflictException("Open a shift before holding a sale.");
        shift.HeldSaleCounter++;

        var held = new HeldSale
        {
            Id = request.Id,
            Code = $"H-{shift.HeldSaleCounter:D2}",
            ShiftId = shift.Id,
            UserId = currentUser.UserId,
            CustomerType = request.CustomerType,
            CustomerId = request.CustomerId,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            Total = request.Total,
            HeldAt = clock.GetUtcNow().UtcDateTime,
            Lines = request.Lines.Select((l, i) => new HeldSaleLine
            {
                Id = Guid.CreateVersion7(),
                Position = i + 1,
                ProductId = l.ProductId,
                Qty = l.Qty,
                TierOverride = l.TierOverride,
            }).ToList(),
        };
        db.HeldSales.Add(held);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return ToDto(await Query().FirstAsync(h => h.Id == held.Id, ct));
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var deleted = await db.HeldSales.Where(h => h.Id == id).ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            throw new NotFoundException("Held sale not found.");
        }
    }

    private async Task<Guid?> OpenShiftIdAsync(CancellationToken ct)
    {
        var terminal = await terminals.GetCurrentAsync(ct);
        return await db.Shifts.AsNoTracking()
            .Where(s => s.TerminalId == terminal.Id && s.Status == ShiftStatus.Open)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);
    }

    private IQueryable<HeldSale> Query() =>
        db.HeldSales.AsNoTracking().Include(h => h.Lines).Include(h => h.User).Include(h => h.Customer).AsSplitQuery();

    private static HeldSaleDto ToDto(HeldSale h) => new(
        h.Id, h.Code, h.CustomerType, h.CustomerId, h.Customer?.Name, h.Note, h.Lines.Count, h.Total, h.HeldAt,
        h.User?.DisplayName ?? "",
        h.Lines.OrderBy(l => l.Position).Select(l => new HeldLineDto(l.ProductId, l.Qty, l.TierOverride)).ToList());
}
