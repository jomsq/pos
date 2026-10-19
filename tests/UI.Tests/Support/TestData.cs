using Contracts.Auth;
using Contracts.Catalog;
using Contracts.Common;
using Contracts.Sales;
using Contracts.Settings;
using Contracts.Shifts;

namespace UI.Tests.Support;

/// <summary>The sample products and cart from the checkout design (totals ₱836.00).</summary>
public static class TestData
{
    public static readonly Guid TerminalId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public static readonly Guid CashierId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static readonly CounterProductDto Pancit = Product("Pancit Canton Original 60g", "NDL-0060", "4800016644290", "pc", 16m,
        Tier(1, "Wholesale 1", 12, 15m), Tier(2, "Per Box (72)", 72, 14.25m), Manual(3, "Dealer", 14m));

    public static readonly CounterProductDto Coffee = Product("3-in-1 Coffee Twin Pack", "BEV-0220", "4800361405126", "pack", 14m,
        Tier(1, "Wholesale 1", 10, 12.75m), Manual(2, "Dealer", 12.25m));

    public static readonly CounterProductDto Sardines = Product("Sardines in Tomato Sauce 155g", "CAN-0155", "4800115000157", "can", 27m,
        Tier(1, "Wholesale 1", 6, 25.5m), Tier(2, "Per Box (100)", 100, 24m), Manual(3, "Dealer", 24.5m));

    public static readonly CounterProductDto CornedBeef = Product("Corned Beef 150g", "CAN-0150", "4800047010125", "can", 56m,
        Tier(1, "Wholesale 1", 6, 53m));

    public static readonly CounterProductDto Rice = Product("Rice, Well-milled", "RCE-0001", "2000000000015", "kg", 52m,
        Tier(1, "Per Sack (25 kg)", 25, 49m));

    public static readonly CounterProductDto Softdrink = Product("Softdrink 1.5L", "BEV-1500", "4801989111154", "bottle", 75m,
        Tier(1, "Per Case (12)", 12, 70m), Manual(2, "Dealer", 68m)) with
    { ScPwdEligible = false };

    public static readonly (CounterProductDto Product, decimal Qty)[] DesignCart =
    [
        (Pancit, 12), (Coffee, 4), (Sardines, 6), (CornedBeef, 2), (Rice, 5), (Softdrink, 1),
    ];

    public static TerminalDto Terminal => new(TerminalId, "T-01", "Counter 1", null, null, null, PaperWidth.Mm58, null, true, true);

    public static ShiftDto Shift => new(Guid.NewGuid(), 412, TerminalId, "T-01", CashierId, "Ana R.", DateTime.UtcNow.AddHours(-3), null, 2000m, ShiftStatus.Open);

    public static StoreSettingsDto Store => new() { StoreName = "Mini Grocery" };

    public static ReceiptDto DesignReceipt()
    {
        var lines = new List<ReceiptLineDto>
        {
            new("Pancit Canton Orig 60g", 12, "pc", 16, 15, 180, "Wholesale 1", 12),
            new("3-in-1 Coffee Twin Pk", 4, "pk", 14, 14, 56, null, 0),
            new("Sardines Tomato 155g", 6, "can", 27, 25.5m, 153, "Wholesale 1", 9),
            new("Corned Beef 150g", 2, "can", 56, 56, 112, null, 0),
            new("Rice Well-milled", 5, "kg", 52, 52, 260, null, 0),
            new("Softdrink 1.5L", 1, "btl", 75, 75, 75, null, 0),
        };
        var totals = new CartTotalsDto(30, 6, 857, 21, 0, 0, 746.43m, 89.57m, 0, 0, 836, 21);
        var header = new ReceiptHeaderDto("MINI GROCERY", "Juan Dela Cruz", "Session Rd, Baguio City", "000-000-000-00000",
            "MIN123", "SN456", "PTU789", "Quintara", "ACC-001", "Thank you, come again!");
        return new ReceiptDto(Guid.NewGuid(), "00000418", "T-01", "Ana R.", new DateTime(2026, 10, 15, 2, 26, 0, DateTimeKind.Utc),
            CustomerType.Retail, null, lines, totals,
            [new PaymentDto(PaymentMethod.Cash, 836, 1000, 164, null, null, null)], 164, DiscountKind.None, null, null, 0, header);
    }

    private static CounterProductDto Product(string name, string sku, string barcode, string unit, decimal retail, params PriceTierDto[] tiers) =>
        new(Guid.NewGuid(), name, sku, barcode, unit, retail, true, false, false, 100, tiers);

    private static PriceTierDto Tier(int position, string name, decimal min, decimal price) => new(Guid.NewGuid(), position, name, TierMode.MinQty, min, price);

    private static PriceTierDto Manual(int position, string name, decimal price) => new(Guid.NewGuid(), position, name, TierMode.Manual, null, price);
}
