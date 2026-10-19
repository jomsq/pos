using Contracts.Common;
using Contracts.Sales;
using FluentAssertions;
using Offline.Tests.Support;
using Pricing;

namespace Offline.Tests;

public class OfflineSaleBuilderTests
{
    [Fact]
    public async Task Build_DesignCart_TotalsMatchCartCalculator_And836()
    {
        await using var store = await SeededStoreAsync();
        var builder = new OfflineSaleBuilder(store);

        var cart = DesignCart(CustomerType.Retail);
        var sale = await builder.BuildAsync(cart, Context(siNumber: 418, shiftNumber: 412));

        var expected = CartCalculator.Calculate(ExpectedLines(CustomerType.Retail), DiscountInput.None, PricingRates.Default);
        sale.Receipt.Totals.Should().Be(expected);
        sale.Receipt.Totals.Total.Should().Be(836m);

        sale.Receipt.SiNo.Should().Be("00000418");
        sale.Receipt.TerminalCode.Should().Be("T-02");
        sale.Receipt.Header.StoreName.Should().Be("MINI GROCERY");
        sale.Request.SiNumber.Should().Be(418);
        sale.Request.ShiftNumber.Should().Be(412);
        sale.Request.ExpectedTotal.Should().Be(836m);
        sale.Request.ClientCreatedAt.Should().NotBeNull();
        sale.Receipt.Change.Should().Be(164m); // tendered 1000 - 836
    }

    [Fact]
    public async Task Build_ScPwdCart_TotalsMatchCartCalculator()
    {
        await using var store = await SeededStoreAsync();
        var builder = new OfflineSaleBuilder(store);

        var cart = DesignCart(CustomerType.Retail) with
        {
            Discount = new OfflineDiscount(DiscountKind.ScPwd, IdNumber: "SC-123", IdName: "Lola Rosa",
                IdType: ScPwdType.Senior, OfflineApproverId: TestCatalog.ApproverId),
        };

        var sale = await builder.BuildAsync(cart, Context(419, 412));

        var expected = CartCalculator.Calculate(ExpectedLines(CustomerType.Retail), new DiscountInput(DiscountKind.ScPwd), PricingRates.Default);
        sale.Receipt.Totals.Should().Be(expected);
        sale.Receipt.DiscountKind.Should().Be(DiscountKind.ScPwd);
        sale.Receipt.DiscountIdNumber.Should().Be("SC-123");
        sale.Request.Discount!.OfflineApproverId.Should().Be(TestCatalog.ApproverId);
        sale.Request.Discount!.ApprovalToken.Should().BeNull("offline approvals travel as an id, not a token");
    }

    private static async Task<SqliteLocalStore> SeededStoreAsync()
    {
        var store = new SqliteLocalStore($"file:builder-{Guid.NewGuid():N}?mode=memory&cache=shared");
        await store.SaveCatalogAsync(TestCatalog.Snapshot());
        return store;
    }

    private static OfflineCart DesignCart(CustomerType customer) => new(
        customer,
        CustomerId: null,
        Lines: TestCatalog.DesignCart.Select(c => new OfflineCartLine(c.Product.Id, c.Qty)).ToList(),
        Payments: [new PaymentRequest(PaymentMethod.Cash, 836m, 1000m, null, null, null)]);

    private static OfflineSaleContext Context(long siNumber, int shiftNumber) =>
        new(Guid.NewGuid(), siNumber, shiftNumber, "Ana R.", new DateTime(2026, 10, 19, 2, 26, 0, DateTimeKind.Utc));

    private static List<CartLineInput> ExpectedLines(CustomerType customer) =>
        TestCatalog.DesignCart.Select(c =>
        {
            var tier = TierResolver.Resolve(c.Product.RetailPrice, c.Product.Tiers, c.Qty, customer, null);
            return new CartLineInput(c.Qty, c.Product.RetailPrice, tier.UnitPrice,
                c.Product.ScPwdEligible, c.Product.BasicNecessity, c.Product.VatExempt);
        }).ToList();
}
