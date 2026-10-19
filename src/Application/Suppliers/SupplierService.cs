using Application.Common;
using Contracts.Common;
using Contracts.Inventory;
using Domain.Entities;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Application.Suppliers;

public interface ISupplierService
{
    Task<IReadOnlyList<SupplierDto>> ListAsync(bool includeInactive, CancellationToken ct);
    Task<SupplierDto> GetAsync(Guid id, CancellationToken ct);
    Task<SupplierDto> CreateAsync(SaveSupplierRequest request, CancellationToken ct);
    Task<SupplierDto> UpdateAsync(Guid id, SaveSupplierRequest request, CancellationToken ct);
}

public sealed class SupplierService(
    IAppDbContext db,
    IPermissionService permissions,
    IValidator<SaveSupplierRequest> validator,
    TimeProvider clock) : ISupplierService
{
    /// <summary>The product form picks a preferred supplier, so EditProducts can read the list too.</summary>
    private static readonly PermissionKey[] ViewKeys = [PermissionKey.ManageStock, PermissionKey.EditProducts];

    public async Task<IReadOnlyList<SupplierDto>> ListAsync(bool includeInactive, CancellationToken ct)
    {
        await permissions.RequireAnyAsync(ViewKeys, allowPin: true, ct);

        var query = db.Suppliers.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(s => s.IsActive);
        }

        var suppliers = await query.OrderBy(s => s.Name).ToListAsync(ct);
        var open = await OpenPoCountsAsync(null, ct);
        return suppliers.Select(s => ToDto(s, open.GetValueOrDefault(s.Id))).ToList();
    }

    public async Task<SupplierDto> GetAsync(Guid id, CancellationToken ct)
    {
        await permissions.RequireAnyAsync(ViewKeys, allowPin: true, ct);
        var supplier = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw new NotFoundException("Supplier not found.");
        var open = await OpenPoCountsAsync(id, ct);
        return ToDto(supplier, open.GetValueOrDefault(id));
    }

    public async Task<SupplierDto> CreateAsync(SaveSupplierRequest request, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: false, ct);
        await validator.ValidateAndThrowAsync(request, ct);
        await EnsureNameUnusedAsync(request.Name, null, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        var supplier = new Supplier { Id = Guid.CreateVersion7(), CreatedAt = now };
        Apply(supplier, request, now);
        db.Suppliers.Add(supplier);
        await SaveAsync(supplier.Name, ct);
        return ToDto(supplier, 0);
    }

    public async Task<SupplierDto> UpdateAsync(Guid id, SaveSupplierRequest request, CancellationToken ct)
    {
        await permissions.RequireAnyAsync([PermissionKey.ManageStock], allowPin: false, ct);
        await validator.ValidateAndThrowAsync(request, ct);

        var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Supplier not found.");
        await EnsureNameUnusedAsync(request.Name, id, ct);
        Apply(supplier, request, clock.GetUtcNow().UtcDateTime);
        await SaveAsync(supplier.Name, ct);

        var open = await OpenPoCountsAsync(id, ct);
        return ToDto(supplier, open.GetValueOrDefault(id));
    }

    public static SupplierDto ToDto(Supplier s, int openPoCount) => new(
        s.Id, s.Name, s.CategoriesNote, s.Phone, s.Email, s.DeliveryDays, s.PaymentTerms, s.Notes, s.IsActive, openPoCount);

    private async Task<Dictionary<Guid, int>> OpenPoCountsAsync(Guid? supplierId, CancellationToken ct)
    {
        var query = db.PurchaseOrders.AsNoTracking()
            .Where(p => p.Status == PoStatus.Draft || p.Status == PoStatus.Sent || p.Status == PoStatus.PartlyReceived);
        if (supplierId is { } id)
        {
            query = query.Where(p => p.SupplierId == id);
        }

        return await query.GroupBy(p => p.SupplierId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
    }

    private async Task EnsureNameUnusedAsync(string name, Guid? supplierId, CancellationToken ct)
    {
        var lower = name.Trim().ToLowerInvariant();
        if (await db.Suppliers.AnyAsync(s => s.Name.ToLower() == lower && s.Id != supplierId, ct))
        {
            throw new ConflictException($"A supplier named \"{name.Trim()}\" already exists.");
        }
    }

    private async Task SaveAsync(string name, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            throw new ConflictException($"A supplier named \"{name}\" already exists.");
        }
    }

    private static void Apply(Supplier s, SaveSupplierRequest r, DateTime now)
    {
        s.Name = r.Name.Trim();
        s.CategoriesNote = Clean(r.CategoriesNote);
        s.Phone = Clean(r.Phone);
        s.Email = Clean(r.Email);
        s.DeliveryDays = Clean(r.DeliveryDays);
        s.PaymentTerms = Clean(r.PaymentTerms);
        s.Notes = Clean(r.Notes);
        s.IsActive = r.IsActive;
        s.UpdatedAt = now;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class SaveSupplierRequestValidator : AbstractValidator<SaveSupplierRequest>
{
    public SaveSupplierRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.CategoriesNote).MaximumLength(200);
        RuleFor(x => x.Phone).MaximumLength(40);
        RuleFor(x => x.Email).MaximumLength(200).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.DeliveryDays).MaximumLength(60);
        RuleFor(x => x.PaymentTerms).MaximumLength(60);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}
