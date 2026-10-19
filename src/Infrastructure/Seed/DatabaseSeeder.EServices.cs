using Application.EServices;
using Contracts.EServices;
using Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Seed;

public sealed partial class DatabaseSeeder
{
    /// <summary>The settings row and the three wallets (always needed); balances only with sample data.</summary>
    private async Task SeedEServiceBasicsAsync(bool sampleData, CancellationToken ct)
    {
        if (!await db.EServiceSettings.AnyAsync(ct))
        {
            db.EServiceSettings.Add(new EServiceSettings
            {
                Id = Guid.CreateVersion7(),
                StoreGCashNumber = sampleData ? "09170004821" : null,
                UpdatedAt = Now,
            });
        }

        (WalletKind Kind, decimal Balance)[] wallets = [(WalletKind.StoreGCash, 18_420m), (WalletKind.Load, 2_150m), (WalletKind.Bills, 9_800m)];
        var existing = await db.Wallets.Select(w => w.Kind).ToListAsync(ct);
        foreach (var (kind, balance) in wallets.Where(w => !existing.Contains(w.Kind)))
        {
            var wallet = new Wallet
            {
                Id = Guid.CreateVersion7(),
                Kind = kind,
                Name = EServiceRules.DefaultWalletName(kind),
                Balance = sampleData ? balance : 0m,
                UpdatedAt = Now,
            };
            db.Wallets.Add(wallet);
            if (wallet.Balance != 0m && await db.Users.Where(u => u.DisplayName == "Owner").Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct) is { } ownerId)
            {
                db.WalletMovements.Add(new WalletMovement
                {
                    Id = Guid.CreateVersion7(),
                    WalletId = wallet.Id,
                    Kind = kind,
                    Type = WalletMovementType.Correction,
                    Delta = wallet.Balance,
                    BalanceAfter = wallet.Balance,
                    Note = "Opening balance",
                    ById = ownerId,
                    CreatedAt = Now,
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SeedBillersAndPromosAsync(CancellationToken ct)
    {
        (string Name, string Category, string Label, decimal Fee)[] billers =
        [
            ("Meralco", "Electricity", "CAN", 15m),
            ("Water district", "Water", "Account no.", 15m),
            ("PLDT", "Internet + cable", "Account no.", 10m),
            ("Converge", "Internet + cable", "Account no.", 10m),
            ("SSS", "Government", "SS number", 15m),
            ("Pag-IBIG", "Government", "MID", 15m),
            ("PhilHealth", "Government", "PIN", 15m),
        ];
        var names = await db.Billers.Select(b => b.Name).ToListAsync(ct);
        foreach (var b in billers.Where(b => !names.Contains(b.Name)))
        {
            db.Billers.Add(new Biller
            {
                Id = Guid.CreateVersion7(),
                Name = b.Name,
                Category = b.Category,
                AccountLabel = b.Label,
                Fee = b.Fee,
                IsActive = true,
                CreatedAt = Now,
                UpdatedAt = Now,
            });
        }

        (string Label, string Validity, decimal Price)[] promos =
        [
            ("Data 1GB", "3 days", 50m),
            ("Call + text", "7 days", 99m),
            ("Data 5GB", "7 days", 149m),
            ("All-net", "30 days", 299m),
        ];
        var labels = await db.LoadPromos.Select(p => p.Label).ToListAsync(ct);
        foreach (var p in promos.Where(p => !labels.Contains(p.Label)))
        {
            db.LoadPromos.Add(new LoadPromo
            {
                Id = Guid.CreateVersion7(),
                Label = p.Label,
                Validity = p.Validity,
                Price = p.Price,
                IsActive = true,
                CreatedAt = Now,
                UpdatedAt = Now,
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
