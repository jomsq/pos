using Contracts.Common;
using Contracts.Sales;
using Contracts.Shifts;
using FluentAssertions;

namespace Offline.Tests;

public class OfflineReadingsTests
{
    [Fact]
    public void Build_SumsCashSales_PaymentsPerMethod_AndSiRange()
    {
        var shift = Shift(openingFloat: 1000m);
        var receipts = new[]
        {
            Receipt("00000418", total: 100m, vatable: 89.29m, vat: 10.71m, PaymentMethod.Cash, 100m),
            Receipt("00000419", total: 250m, vatable: 223.21m, vat: 26.79m, PaymentMethod.GCash, 250m),
            Receipt("00000420", total: 50m, vatable: 44.64m, vat: 5.36m, PaymentMethod.Cash, 50m),
        };

        var reading = OfflineReadings.Build(shift, receipts);

        reading.OpeningFloat.Should().Be(1000m);
        reading.CashSales.Should().Be(150m);          // 100 + 50
        reading.ExpectedCash.Should().Be(1150m);       // float + cash sales
        reading.TransactionCount.Should().Be(3);
        reading.GrossSales.Should().Be(400m);
        reading.VatableSales.Should().Be(357.14m);
        reading.VatAmount.Should().Be(42.86m);
        reading.FirstSiNo.Should().Be("00000418");
        reading.LastSiNo.Should().Be("00000420");

        reading.Payments.Should().HaveCount(4);
        reading.Payments.Single(p => p.Method == PaymentMethod.Cash).Amount.Should().Be(150m);
        reading.Payments.Single(p => p.Method == PaymentMethod.GCash).Amount.Should().Be(250m);
        reading.Payments.Single(p => p.Method == PaymentMethod.Card).Count.Should().Be(0);
    }

    [Fact]
    public void Build_NoSales_YieldsFloatOnlyAndNullSiRange()
    {
        var reading = OfflineReadings.Build(Shift(500m), []);

        reading.TransactionCount.Should().Be(0);
        reading.CashSales.Should().Be(0m);
        reading.ExpectedCash.Should().Be(500m);
        reading.FirstSiNo.Should().BeNull();
        reading.LastSiNo.Should().BeNull();
    }

    private static ShiftDto Shift(decimal openingFloat) => new(
        Guid.NewGuid(), 412, Guid.NewGuid(), "T-02", Guid.NewGuid(), "Ana R.",
        new DateTime(2026, 10, 19, 6, 0, 0, DateTimeKind.Utc), null, openingFloat, ShiftStatus.Open);

    private static ReceiptDto Receipt(string siNo, decimal total, decimal vatable, decimal vat, PaymentMethod method, decimal amount)
    {
        var totals = new CartTotalsDto(1, 1, total, 0, 0, 0, vatable, vat, 0, 0, total, 0);
        var header = new ReceiptHeaderDto("MINI GROCERY", "Op", "Addr", "TIN", null, null, null, "Quintara", "ACC", "Footer");
        return new ReceiptDto(
            Guid.NewGuid(), siNo, "T-02", "Ana R.", new DateTime(2026, 10, 19, 7, 0, 0, DateTimeKind.Utc),
            CustomerType.Retail, null, [], totals,
            [new PaymentDto(method, amount, null, 0m, null, null, null)], 0m, DiscountKind.None, null, null, 0, header);
    }
}
