using Application.Common;
using Contracts.Common;
using Contracts.Settings;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Application.Settings;

public interface ISettingsService
{
    Task<StoreSettingsDto> GetStoreAsync(CancellationToken ct);
    Task<StoreBrandingDto> GetBrandingAsync(CancellationToken ct);
    Task<StoreSettingsDto> UpdateStoreAsync(StoreSettingsDto request, CancellationToken ct);
    Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken ct);
    Task<IReadOnlyList<PermissionDto>> UpdatePermissionsAsync(UpdatePermissionsRequest request, CancellationToken ct);
}

public sealed class SettingsService(IAppDbContext db, ICatalogVersion catalogVersion, TimeProvider clock) : ISettingsService
{
    public async Task<StoreSettingsDto> GetStoreAsync(CancellationToken ct) =>
        ToDto(await db.StoreSettings.AsNoTracking().OrderBy(s => s.Id).FirstAsync(ct));

    public async Task<StoreBrandingDto> GetBrandingAsync(CancellationToken ct) =>
        await db.StoreSettings.AsNoTracking()
            .OrderBy(s => s.Id)
            .Select(s => new StoreBrandingDto(s.StoreName))
            .FirstAsync(ct);

    public async Task<StoreSettingsDto> UpdateStoreAsync(StoreSettingsDto r, CancellationToken ct)
    {
        var s = await db.StoreSettings.OrderBy(x => x.Id).FirstAsync(ct);
        s.StoreName = r.StoreName.Trim();
        s.OperatorName = r.OperatorName.Trim();
        s.Address = r.Address.Trim();
        s.VatRegTin = r.VatRegTin.Trim();
        s.PosProviderName = r.PosProviderName.Trim();
        s.AccreditationNo = r.AccreditationNo.Trim();
        s.ReceiptFooter = r.ReceiptFooter.Trim();
        s.VatRegistered = r.VatRegistered;
        s.PricesIncludeVat = r.PricesIncludeVat;
        s.VatRate = r.VatRate;
        s.ScPwdRate = r.ScPwdRate;
        s.BnpcRate = r.BnpcRate;
        s.ManagerManualDiscountMax = r.ManagerManualDiscountMax;
        s.MarginWarnFloor = r.MarginWarnFloor;
        s.ShortageApprovalThreshold = r.ShortageApprovalThreshold;
        s.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await catalogVersion.BumpAsync(ct);
        await db.SaveChangesAsync(ct);
        return ToDto(s);
    }

    public async Task<IReadOnlyList<PermissionDto>> GetPermissionsAsync(CancellationToken ct) =>
        await db.RolePermissions.AsNoTracking()
            .OrderBy(p => p.Role).ThenBy(p => p.Key)
            .Select(p => new PermissionDto(p.Role, p.Key, p.Mode))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<PermissionDto>> UpdatePermissionsAsync(UpdatePermissionsRequest request, CancellationToken ct)
    {
        if (request.Permissions.Any(p => p.Role == UserRole.Owner && p.Mode != PermissionMode.Allowed))
        {
            throw new BadRequestException("permissions", "Owner permissions cannot be lowered.");
        }

        var existing = await db.RolePermissions.ToListAsync(ct);
        foreach (var p in request.Permissions)
        {
            var row = existing.FirstOrDefault(e => e.Role == p.Role && e.Key == p.Key);
            if (row is null)
            {
                row = new RolePermission { Id = Guid.CreateVersion7(), Role = p.Role, Key = p.Key };
                db.RolePermissions.Add(row);
                existing.Add(row);
            }

            row.Mode = p.Mode;
        }

        await catalogVersion.BumpAsync(ct);
        await db.SaveChangesAsync(ct);
        return await GetPermissionsAsync(ct);
    }

    public static StoreSettingsDto ToDto(StoreSettings s) => new()
    {
        StoreName = s.StoreName,
        OperatorName = s.OperatorName,
        Address = s.Address,
        VatRegTin = s.VatRegTin,
        PosProviderName = s.PosProviderName,
        AccreditationNo = s.AccreditationNo,
        ReceiptFooter = s.ReceiptFooter,
        VatRegistered = s.VatRegistered,
        PricesIncludeVat = s.PricesIncludeVat,
        VatRate = s.VatRate,
        ScPwdRate = s.ScPwdRate,
        BnpcRate = s.BnpcRate,
        ManagerManualDiscountMax = s.ManagerManualDiscountMax,
        MarginWarnFloor = s.MarginWarnFloor,
        ShortageApprovalThreshold = s.ShortageApprovalThreshold,
    };
}
