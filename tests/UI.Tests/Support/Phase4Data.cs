using Contracts.EServices;

namespace UI.Tests.Support;

/// <summary>Phase 4 design figures: store GCash ₱18,420, load ₱2,150, bills ₱9,800, drawer ₱15,420.</summary>
public static class Phase4Data
{
    public static readonly Guid MeralcoId = Guid.NewGuid();

    public static EServiceTodayDto Today(decimal gcash = 18_420m, decimal drawer = 15_420m) => new(
        [
            new WalletDto(WalletKind.StoreGCash, "Store GCash", "0917 *** 4821", gcash, 5000m, DateTime.UtcNow),
            new WalletDto(WalletKind.Load, "Load wallet", null, 2150m, 500m, DateTime.UtcNow),
            new WalletDto(WalletKind.Bills, "Bills wallet", null, 9800m, 1000m, DateTime.UtcNow),
        ],
        drawer,
        [],
        66,
        534m);

    public static IReadOnlyList<BillerDto> Billers =>
    [
        new BillerDto(MeralcoId, "Meralco", "Electricity", "Customer account no. (CAN)", 15m, true),
        new BillerDto(Guid.NewGuid(), "PLDT", "Internet + cable", "Account no.", 10m, true),
    ];

    public static IReadOnlyList<LoadPromoDto> Promos =>
    [
        new LoadPromoDto(Guid.NewGuid(), "Data 1GB", "3 days", 50m, null, true),
    ];

    public static EServiceDto Recorded(EServiceType type, decimal amount, decimal fee, decimal collect, decimal give, string? reference = "1234567890123") => new(
        Guid.NewGuid(), type, DateTime.UtcNow, Guid.NewGuid(), "T-01", "Ana R.", amount, fee, 0m, collect, give, collect - give,
        WalletKind.StoreGCash, -amount, 18_420m - amount, "09171234567", "Juan D.", type == EServiceType.CashOut ? CashOutFeeMode.Deduct : null,
        null, null, null, null, null, null, reference);
}
