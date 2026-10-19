using System.Globalization;
using Application.Common;
using Contracts.Common;
using Contracts.EServices;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Application.EServices;

/// <summary>E-service settings, billers and load promos. Reads for any signed-in user; writes need ManageSettings.</summary>
public interface IEServiceCatalogService
{
    Task<EServiceSettingsDto> GetSettingsAsync(CancellationToken ct);
    Task<EServiceSettingsDto> UpdateSettingsAsync(EServiceSettingsDto request, CancellationToken ct);

    Task<IReadOnlyList<BillerDto>> ListBillersAsync(bool includeInactive, CancellationToken ct);
    Task<BillerDto> GetBillerAsync(Guid id, CancellationToken ct);
    Task<BillerDto> CreateBillerAsync(SaveBillerRequest request, CancellationToken ct);
    Task<BillerDto> UpdateBillerAsync(Guid id, SaveBillerRequest request, CancellationToken ct);

    Task<IReadOnlyList<LoadPromoDto>> ListPromosAsync(bool includeInactive, CancellationToken ct);
    Task<LoadPromoDto> GetPromoAsync(Guid id, CancellationToken ct);
    Task<LoadPromoDto> CreatePromoAsync(SaveLoadPromoRequest request, CancellationToken ct);
    Task<LoadPromoDto> UpdatePromoAsync(Guid id, SaveLoadPromoRequest request, CancellationToken ct);
}

public sealed class EServiceCatalogService(IAppDbContext db, IPermissionService permissions, TimeProvider clock) : IEServiceCatalogService
{
    public async Task<EServiceSettingsDto> GetSettingsAsync(CancellationToken ct) =>
        ToDto(await EServiceSettingsStore.GetAsync(db, ct));

    public async Task<EServiceSettingsDto> UpdateSettingsAsync(EServiceSettingsDto request, CancellationToken ct)
    {
        await RequireOwnerAsync(ct);
        var number = string.IsNullOrWhiteSpace(request.StoreGCashNumber) ? null : request.StoreGCashNumber.Trim();
        if (number is not null && EServiceRules.NormalizeMobile(number) is null)
        {
            throw new BadRequestException("storeGCashNumber", "Enter an 11-digit mobile number starting with 09.");
        }

        var settings = await db.EServiceSettings.OrderBy(s => s.Id).FirstOrDefaultAsync(ct);
        if (settings is null)
        {
            settings = new EServiceSettings { Id = Guid.CreateVersion7() };
            db.EServiceSettings.Add(settings);
        }

        settings.CashInOutFeePer500 = request.CashInOutFeePer500;
        settings.LoadMargin = request.LoadMargin;
        settings.GCashLowThreshold = request.GCashLowThreshold;
        settings.LoadLowThreshold = request.LoadLowThreshold;
        settings.BillsLowThreshold = request.BillsLowThreshold;
        settings.StoreGCashNumber = number is null ? null : EServiceRules.NormalizeMobile(number);
        settings.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return ToDto(settings);
    }

    public async Task<IReadOnlyList<BillerDto>> ListBillersAsync(bool includeInactive, CancellationToken ct)
    {
        var query = db.Billers.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(b => b.IsActive);
        }

        return await query.OrderBy(b => b.Category).ThenBy(b => b.Name)
            .Select(b => new BillerDto(b.Id, b.Name, b.Category, b.AccountLabel, b.Fee, b.IsActive))
            .ToListAsync(ct);
    }

    public async Task<BillerDto> GetBillerAsync(Guid id, CancellationToken ct) =>
        ToDto(await db.Billers.AsNoTracking().FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Biller not found."));

    public async Task<BillerDto> CreateBillerAsync(SaveBillerRequest request, CancellationToken ct)
    {
        await RequireOwnerAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var biller = new Biller { Id = Guid.CreateVersion7(), CreatedAt = now };
        await ApplyAsync(biller, request, now, ct);
        db.Billers.Add(biller);
        await SaveBillerAsync(ct);
        return ToDto(biller);
    }

    public async Task<BillerDto> UpdateBillerAsync(Guid id, SaveBillerRequest request, CancellationToken ct)
    {
        await RequireOwnerAsync(ct);
        var biller = await db.Billers.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Biller not found.");
        await ApplyAsync(biller, request, clock.GetUtcNow().UtcDateTime, ct);
        await SaveBillerAsync(ct);
        return ToDto(biller);
    }

    public async Task<IReadOnlyList<LoadPromoDto>> ListPromosAsync(bool includeInactive, CancellationToken ct)
    {
        var query = db.LoadPromos.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(p => p.IsActive);
        }

        return await query.OrderBy(p => p.Price).ThenBy(p => p.Label)
            .Select(p => new LoadPromoDto(p.Id, p.Label, p.Validity, p.Price, p.Network, p.IsActive))
            .ToListAsync(ct);
    }

    public async Task<LoadPromoDto> GetPromoAsync(Guid id, CancellationToken ct) =>
        ToDto(await db.LoadPromos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Load promo not found."));

    public async Task<LoadPromoDto> CreatePromoAsync(SaveLoadPromoRequest request, CancellationToken ct)
    {
        await RequireOwnerAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var promo = new LoadPromo { Id = Guid.CreateVersion7(), CreatedAt = now };
        Apply(promo, request, now);
        db.LoadPromos.Add(promo);
        await db.SaveChangesAsync(ct);
        return ToDto(promo);
    }

    public async Task<LoadPromoDto> UpdatePromoAsync(Guid id, SaveLoadPromoRequest request, CancellationToken ct)
    {
        await RequireOwnerAsync(ct);
        var promo = await db.LoadPromos.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException("Load promo not found.");
        Apply(promo, request, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return ToDto(promo);
    }

    public static EServiceSettingsDto ToDto(EServiceSettings s) => new()
    {
        CashInOutFeePer500 = s.CashInOutFeePer500,
        LoadMargin = s.LoadMargin,
        GCashLowThreshold = s.GCashLowThreshold,
        LoadLowThreshold = s.LoadLowThreshold,
        BillsLowThreshold = s.BillsLowThreshold,
        StoreGCashNumber = s.StoreGCashNumber,
    };

    private Task RequireOwnerAsync(CancellationToken ct) =>
        permissions.RequireAnyAsync([PermissionKey.ManageSettings], allowPin: false, ct);

    private async Task ApplyAsync(Biller biller, SaveBillerRequest request, DateTime now, CancellationToken ct)
    {
        var name = request.Name.Trim();
        if (name.Length == 0)
        {
            throw new BadRequestException("name", "Enter the biller name.");
        }

        var lower = name.ToLower(CultureInfo.InvariantCulture);
        if (await db.Billers.AnyAsync(b => b.Id != biller.Id && b.Name.ToLower() == lower, ct))
        {
            throw new ConflictException($"A biller named {name} already exists.");
        }

        biller.Name = name;
        biller.Category = request.Category.Trim();
        biller.AccountLabel = request.AccountLabel.Trim();
        biller.Fee = request.Fee;
        biller.IsActive = request.IsActive;
        biller.UpdatedAt = now;
    }

    private async Task SaveBillerAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            throw new ConflictException("A biller with that name already exists.");
        }
    }

    private static void Apply(LoadPromo promo, SaveLoadPromoRequest request, DateTime now)
    {
        var label = request.Label.Trim();
        if (label.Length == 0)
        {
            throw new BadRequestException("label", "Enter the promo label.");
        }

        promo.Label = label;
        promo.Validity = request.Validity?.Trim() ?? "";
        promo.Price = request.Price;
        promo.Network = request.Network;
        promo.IsActive = request.IsActive;
        promo.UpdatedAt = now;
    }

    private static BillerDto ToDto(Biller b) => new(b.Id, b.Name, b.Category, b.AccountLabel, b.Fee, b.IsActive);

    private static LoadPromoDto ToDto(LoadPromo p) => new(p.Id, p.Label, p.Validity, p.Price, p.Network, p.IsActive);
}

/// <summary>The single settings row (defaults when it has not been saved yet).</summary>
public static class EServiceSettingsStore
{
    public static async Task<EServiceSettings> GetAsync(IAppDbContext db, CancellationToken ct) =>
        await db.EServiceSettings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct) ?? new EServiceSettings();
}
