using Contracts.EServices;
using FluentAssertions;
using Pricing;

namespace Application.Tests.Pricing;

public class EServiceMathTests
{
    [Theory]
    [InlineData(100, 10)]
    [InlineData(500, 10)]
    [InlineData(501, 20)]
    [InlineData(1000, 20)]
    [InlineData(10000, 200)]
    public void CashInOutFee_TenPerStarted500(decimal amount, decimal fee)
    {
        EServiceMath.CashInOutFee(amount, 10m).Should().Be(fee);
    }

    [Fact]
    public void Calculate_CashIn1000_Collects1020AndTakesFromGCash()
    {
        var f = EServiceMath.Calculate(EServiceType.CashIn, 1000m, 10m, 0.03m);

        f.Should().Be(new EServiceFigures(20m, 0m, 1020m, 0m, WalletKind.StoreGCash, -1000m));
        f.DrawerDelta.Should().Be(1020m);
    }

    [Fact]
    public void Calculate_CashOut2000_DeductOrOnTop()
    {
        var deduct = EServiceMath.Calculate(EServiceType.CashOut, 2000m, 10m, 0.03m, CashOutFeeMode.Deduct);
        var onTop = EServiceMath.Calculate(EServiceType.CashOut, 2000m, 10m, 0.03m, CashOutFeeMode.OnTop);

        deduct.Give.Should().Be(1960m);
        deduct.DrawerDelta.Should().Be(-1960m);
        onTop.Give.Should().Be(2000m);
        onTop.Collect.Should().Be(40m);
        onTop.DrawerDelta.Should().Be(-1960m);
        deduct.WalletDelta.Should().Be(2000m);
    }

    [Fact]
    public void Calculate_Load100_WalletPays97AndStoreKeeps3()
    {
        var f = EServiceMath.Calculate(EServiceType.Load, 100m, 10m, 0.03m);

        f.WalletDelta.Should().Be(-97m);
        f.Margin.Should().Be(3m);
        f.Collect.Should().Be(100m);
        EServiceMath.Income(f).Should().Be(3m);
    }

    [Fact]
    public void Calculate_MeralcoBill_CollectsAmountPlusFee()
    {
        var f = EServiceMath.Calculate(EServiceType.Bills, 2486.40m, 10m, 0.03m, billerFee: 15m);

        f.Collect.Should().Be(2501.40m);
        f.WalletDelta.Should().Be(-2486.40m);
        f.Wallet.Should().Be(WalletKind.Bills);
    }

    [Theory]
    [InlineData("0917 123 4567", MobileNetwork.GlobeTm)]
    [InlineData("09981234567", MobileNetwork.SmartTnt)]
    [InlineData("+63 991 234 5678", MobileNetwork.Dito)]
    [InlineData("09761234567", MobileNetwork.Gomo)]
    [InlineData("0800", null)]
    [InlineData(null, null)]
    public void NetworkFromNumber_UsesPrefix(string? number, MobileNetwork? expected)
    {
        EServiceMath.NetworkFromNumber(number).Should().Be(expected);
    }
}
