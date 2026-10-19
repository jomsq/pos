using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Settings;
using Contracts.Sync;
using Microsoft.AspNetCore.Identity;

namespace Offline.Tests.Support;

/// <summary>The six design-cart products, a terminal, settings and an approver, assembled into a snapshot.</summary>
internal static class TestCatalog
{
    public static readonly Guid TerminalId = Guid.Parse("22222222-0000-0000-0000-000000000002");
    public static readonly Guid ApproverId = Guid.Parse("33333333-0000-0000-0000-000000000003");
    public const string ApproverPin = "4242";

    public static readonly CounterProductDto Pancit = Product("a0000000-0000-0000-0000-000000000001",
        "Pancit Canton Original 60g", "NDL-0060", "4800016644290", "pc", 16m,
        Qty(1, "Wholesale 1", 12, 15m), Qty(2, "Per Box (72)", 72, 14.25m), Manual(3, "Dealer", 14m));

    public static readonly CounterProductDto Coffee = Product("a0000000-0000-0000-0000-000000000002",
        "3-in-1 Coffee Twin Pack", "BEV-0220", "4800361405126", "pack", 14m,
        Qty(1, "Wholesale 1", 10, 12.75m), Manual(2, "Dealer", 12.25m));

    public static readonly CounterProductDto Sardines = Product("a0000000-0000-0000-0000-000000000003",
        "Sardines in Tomato Sauce 155g", "CAN-0155", "4800115000157", "can", 27m,
        Qty(1, "Wholesale 1", 6, 25.5m), Qty(2, "Per Box (100)", 100, 24m), Manual(3, "Dealer", 24.5m));

    public static readonly CounterProductDto CornedBeef = Product("a0000000-0000-0000-0000-000000000004",
        "Corned Beef 150g", "CAN-0150", "4800047010125", "can", 56m, Qty(1, "Wholesale 1", 6, 53m));

    public static readonly CounterProductDto Rice = Product("a0000000-0000-0000-0000-000000000005",
        "Rice, Well-milled", "RCE-0001", "2000000000015", "kg", 52m, Qty(1, "Per Sack (25 kg)", 25, 49m));

    public static readonly CounterProductDto Softdrink = ProductNoScPwd("a0000000-0000-0000-0000-000000000006",
        "Softdrink 1.5L", "BEV-1500", "4801989111154", "bottle", 75m,
        Qty(1, "Per Case (12)", 12, 70m), Manual(2, "Dealer", 68m));

    public static readonly (CounterProductDto Product, decimal Qty)[] DesignCart =
    [
        (Pancit, 12), (Coffee, 4), (Sardines, 6), (CornedBeef, 2), (Rice, 5), (Softdrink, 1),
    ];

    public static readonly IReadOnlyList<CounterProductDto> AllProducts =
        [Pancit, Coffee, Sardines, CornedBeef, Rice, Softdrink];

    public static TerminalDto Terminal => new(
        TerminalId, "T-02", "Counter 2", "MIN123", "SN456", "PTU789",
        PaperWidth.Mm58, null, AutoCut: true, DrawerViaPrinter: true, OwnsSequence: true);

    public static StoreSettingsDto Settings => new()
    {
        StoreName = "MINI GROCERY",
        OperatorName = "Juan Dela Cruz",
        Address = "Session Rd, Baguio City",
        VatRegTin = "000-000-000-00000",
        PosProviderName = "Quintara",
        AccreditationNo = "ACC-001",
        ReceiptFooter = "Thank you, come again!",
    };

    public static ApproverPinDto Approver(string pin = ApproverPin)
    {
        var hasher = new PasswordHasher<object>();
        var dummy = new object();
        return new ApproverPinDto(ApproverId, "Maria Manager", UserRole.Manager, hasher.HashPassword(dummy, pin));
    }

    public static CatalogSnapshotDto Snapshot(
        long version = 1,
        IReadOnlyList<CounterProductDto>? products = null,
        bool full = true)
    {
        products ??= AllProducts;
        var barcodes = products
            .Where(p => p.Barcode is not null)
            .Select(p => new CatalogBarcodeDto(p.Barcode!, p.Id, p.BaseUnit, 1m))
            .ToList();

        return new CatalogSnapshotDto(
            version,
            new DateTime(2026, 10, 19, 0, 0, 0, DateTimeKind.Utc),
            full,
            Terminal,
            Settings,
            Permissions,
            products,
            barcodes,
            [new CustomerDto(Guid.Parse("44444444-0000-0000-0000-000000000004"), "Dealer Dan", CustomerType.Dealer)],
            [Approver()],
            []);
    }

    public static readonly IReadOnlyList<PermissionDto> Permissions =
    [
        new(UserRole.Manager, PermissionKey.ManualDiscount, PermissionMode.Allowed),
        new(UserRole.Cashier, PermissionKey.Sell, PermissionMode.Allowed),
    ];

    private static CounterProductDto Product(string id, string name, string sku, string barcode, string unit, decimal retail, params PriceTierDto[] tiers) =>
        new(Guid.Parse(id), name, sku, barcode, unit, retail, true, true, false, 100, tiers);

    private static CounterProductDto ProductNoScPwd(string id, string name, string sku, string barcode, string unit, decimal retail, params PriceTierDto[] tiers) =>
        new(Guid.Parse(id), name, sku, barcode, unit, retail, false, false, false, 100, tiers);

    private static PriceTierDto Qty(int pos, string name, decimal min, decimal price) => new(Guid.NewGuid(), pos, name, TierMode.MinQty, min, price);

    private static PriceTierDto Manual(int pos, string name, decimal price) => new(Guid.NewGuid(), pos, name, TierMode.Manual, null, price);
}
