using Application.Common;
using Application.Sales;
using Contracts.Common;
using Contracts.Sales;
using FluentAssertions;

namespace Application.Tests.Services;

public class PaymentAllocatorTests
{
    private static PaymentRequest Cash(decimal amount, decimal? tendered = null) => new(PaymentMethod.Cash, amount, tendered, null, null, null);
    private static PaymentRequest GCash(decimal amount, string? reference = "1234567890123") => new(PaymentMethod.GCash, amount, null, reference, null, null);

    [Fact]
    public void Allocate_CashOverTotal_ReturnsChangeAndNetAmount()
    {
        var (payments, change) = PaymentAllocator.Allocate([Cash(1000m)], 836m);

        change.Should().Be(164m);
        payments.Should().ContainSingle();
        payments[0].Amount.Should().Be(836m);
        payments[0].Tendered.Should().Be(1000m);
        payments[0].Change.Should().Be(164m);
    }

    [Fact]
    public void Allocate_CashAmountWithLargerTendered_UsesTendered()
    {
        var (payments, change) = PaymentAllocator.Allocate([Cash(836m, 1000m)], 836m);

        change.Should().Be(164m);
        payments[0].Amount.Should().Be(836m);
    }

    [Fact]
    public void Allocate_ExactCash_NoChange()
    {
        var (_, change) = PaymentAllocator.Allocate([Cash(836m)], 836m);

        change.Should().Be(0m);
    }

    [Fact]
    public void Allocate_SplitGCashAndCash_ChangeFromCash()
    {
        var (payments, change) = PaymentAllocator.Allocate([GCash(500m), Cash(500m)], 836m);

        change.Should().Be(164m);
        payments.Single(p => p.Method == PaymentMethod.GCash).Amount.Should().Be(500m);
        payments.Single(p => p.Method == PaymentMethod.Cash).Amount.Should().Be(336m);
    }

    [Fact]
    public void Allocate_NonCashOverTotal_Throws()
    {
        var act = () => PaymentAllocator.Allocate([GCash(900m)], 836m);

        act.Should().Throw<BadRequestException>().WithMessage("*Only cash*");
    }

    [Fact]
    public void Allocate_NotCovered_Throws()
    {
        var act = () => PaymentAllocator.Allocate([Cash(800m)], 836m);

        act.Should().Throw<BadRequestException>().WithMessage("*do not cover*");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("12345")]
    [InlineData("12345678901234")]
    public void Allocate_GCashWithoutValidReference_Throws(string? reference)
    {
        var act = () => PaymentAllocator.Allocate([GCash(836m, reference)], 836m);

        act.Should().Throw<BadRequestException>().Which.Errors.Should().ContainKey("payments[0].referenceNo");
    }

    [Fact]
    public void Allocate_CardWithoutLast4_Throws()
    {
        var act = () => PaymentAllocator.Allocate([new PaymentRequest(PaymentMethod.Card, 836m, null, null, "AP1234", null)], 836m);

        act.Should().Throw<BadRequestException>().Which.Errors.Should().ContainKey("payments[0].cardLast4");
    }

    [Fact]
    public void Allocate_CardWithApprovalAndLast4_Passes()
    {
        var (payments, change) = PaymentAllocator.Allocate([new PaymentRequest(PaymentMethod.Card, 836m, null, null, "AP1234", "4242")], 836m);

        change.Should().Be(0m);
        payments[0].CardLast4.Should().Be("4242");
    }

    [Fact]
    public void Allocate_NoPayments_Throws()
    {
        var act = () => PaymentAllocator.Allocate([], 10m);

        act.Should().Throw<BadRequestException>();
    }
}
