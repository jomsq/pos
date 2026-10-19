using Application.Common;
using Application.Shifts;
using Contracts.Common;
using Domain.Entities;
using FluentAssertions;

namespace Application.Tests.Services;

public class ZReadingMathTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 13, 0, 0, DateTimeKind.Utc); // 21:00 in Manila
    private static readonly DateTime Morning = new(2026, 10, 19, 0, 30, 0, DateTimeKind.Utc);

    private static ZSaleRow Sale(long si, decimal total, decimal discount = 0, decimal lessVat = 0, DiscountKind kind = DiscountKind.None,
        ScPwdType? idType = null, decimal vatable = 0, decimal vat = 0, decimal exempt = 0) =>
        new(Guid.NewGuid(), si, Morning.AddMinutes(si), total, discount, lessVat, vatable, vat, exempt, 0m, kind, idType);

    private static ZPeriod Empty() => new([], [], [], [], [], []);

    [Fact]
    public void Compute_EmptyPeriod_ZeroFiguresAndNextCounter()
    {
        var z = ZReadingMath.Compute(Empty(), previousZCounter: 4, resetCounter: 0, previousAccumulatedSales: 1000m, Now);

        z.ZCounter.Should().Be(5);
        z.StartAt.Should().BeNull();
        z.BeginSiNo.Should().BeNull();
        z.EndReturnNo.Should().BeNull();
        z.NetAmount.Should().Be(0);
        z.PresentAccumulatedSales.Should().Be(1000m);
        z.BusinessDate.Should().Be(new DateOnly(2026, 10, 19));
        z.Methods.Should().HaveCount(8);
        z.Methods.Should().OnlyContain(m => m.Count == 0 && m.Amount == 0);
    }

    [Fact]
    public void Compute_SalesRefundsAndDiscounts_FollowTheFormulas()
    {
        var a = Sale(10, 100m, vatable: 89.29m, vat: 10.71m);
        var senior = Sale(11, 128.57m, discount: 32.14m, lessVat: 19.29m, kind: DiscountKind.ScPwd, idType: ScPwdType.Senior, exempt: 160.71m);
        var pwd = Sale(12, 50m, discount: 10m, lessVat: 6m, kind: DiscountKind.ScPwd, idType: ScPwdType.Pwd, exempt: 60m);
        var bnpc = Sale(13, 95m, discount: 5m, kind: DiscountKind.Bnpc, idType: ScPwdType.Senior, vatable: 84.82m, vat: 10.18m);
        var unspecified = Sale(14, 40m, discount: 8m, lessVat: 4m, kind: DiscountKind.ScPwd, exempt: 48m);
        var manual = Sale(15, 90m, discount: 10m, kind: DiscountKind.Manual, vatable: 80.36m, vat: 9.64m);
        var refund = new ZRefundRow(3, Morning.AddMinutes(30), PaymentMethod.Cash, 51m, 45.54m, 5.46m, 0m, 0m);
        var refund2 = new ZRefundRow(4, Morning.AddMinutes(40), PaymentMethod.GCash, 10m, 8.93m, 1.07m, 0m, 0m);
        var period = new ZPeriod(
            [a, senior, pwd, bnpc, unspecified, manual],
            [refund, refund2],
            [new(a.Id, PaymentMethod.Cash, 100m), new(senior.Id, PaymentMethod.Cash, 100m), new(senior.Id, PaymentMethod.GCash, 28.57m),
             new(pwd.Id, PaymentMethod.Cash, 50m), new(bnpc.Id, PaymentMethod.GCash, 95m), new(unspecified.Id, PaymentMethod.Cash, 40m),
             new(manual.Id, PaymentMethod.Card, 90m)],
            [16m, 4m],
            [new(Morning.AddMinutes(-5), 20m)],
            [new(Morning.AddMinutes(-10), 1000m, 1400m, -2m)]);

        var z = ZReadingMath.Compute(period, previousZCounter: 1, resetCounter: 0, previousAccumulatedSales: 5000m, Now);

        var salesTotal = 100m + 128.57m + 50m + 95m + 40m + 90m;
        z.GrossAmount.Should().Be(salesTotal + (32.14m + 10m + 5m + 8m + 10m) + (19.29m + 6m + 4m));
        z.LessDiscount.Should().Be(65.14m);
        z.LessVatAdjustment.Should().Be(29.29m);
        z.LessReturn.Should().Be(61m);
        z.NetAmount.Should().Be(salesTotal - 61m);
        z.SalesForTheDay.Should().Be(z.NetAmount);
        z.PresentAccumulatedSales.Should().Be(5000m + z.NetAmount);

        z.SeniorDiscount.Should().Be(32.14m + 5m);
        z.PwdDiscount.Should().Be(10m);
        z.ScPwdUnspecifiedDiscount.Should().Be(8m);
        z.OtherDiscount.Should().Be(10m);
        z.SeniorCount.Should().Be(2);
        z.PwdCount.Should().Be(1);
        z.SeniorVatExemption.Should().Be(19.29m); // BNPC removes no VAT
        z.PwdVatExemption.Should().Be(6m);
        z.ScPwdUnspecifiedVatExemption.Should().Be(4m);

        z.VatableSales.Should().Be(89.29m + 84.82m + 80.36m - 45.54m - 8.93m);
        z.VatAmount.Should().Be(10.71m + 10.18m + 9.64m - 5.46m - 1.07m);
        z.VatExemptSales.Should().Be(160.71m + 60m + 48m);
        z.VatOnReturns.Should().Be(6.53m);

        z.BeginSiNo.Should().Be(10);
        z.EndSiNo.Should().Be(15);
        z.BeginReturnNo.Should().Be(3);
        z.EndReturnNo.Should().Be(4);
        z.TransactionCount.Should().Be(6);
        z.ReturnCount.Should().Be(2);
        z.ShiftCount.Should().Be(1);
        z.StartAt.Should().Be(Morning.AddMinutes(-10));
        z.VoidedLineCount.Should().Be(2);
        z.VoidedLineTotal.Should().Be(20m);
        z.OpeningFund.Should().Be(1000m);
        z.PaidOuts.Should().Be(20m);
        z.CashInDrawer.Should().Be(1400m);
        z.ShortOver.Should().Be(-2m);

        var cash = z.Methods.Single(m => m.Kind == ZMethodKind.Payment && m.Method == PaymentMethod.Cash);
        cash.Count.Should().Be(4);
        cash.Amount.Should().Be(290m);
        var gcash = z.Methods.Single(m => m.Kind == ZMethodKind.Payment && m.Method == PaymentMethod.GCash);
        gcash.Count.Should().Be(2);
        gcash.Amount.Should().Be(123.57m);
        z.Methods.Single(m => m.Kind == ZMethodKind.Refund && m.Method == PaymentMethod.GCash).Amount.Should().Be(10m);
        z.Methods.Single(m => m.Kind == ZMethodKind.Refund && m.Method == PaymentMethod.Cash).Count.Should().Be(1);
    }

    [Fact]
    public void ZPeriod_IsEmpty_OnlyWhenNothingHappened()
    {
        Empty().IsEmpty.Should().BeTrue();
        (Empty() with { PaidOuts = [new(Now, 1m)] }).IsEmpty.Should().BeFalse();
        (Empty() with { Shifts = [new(Now, 0m, 0m, 0m)] }).IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void DateOf_LateEveningUtc_IsNextStoreDay()
    {
        StoreTime.DateOf(new DateTime(2026, 10, 19, 16, 30, 0, DateTimeKind.Utc)).Should().Be(new DateOnly(2026, 10, 20));
    }

    [Fact]
    public void ParseDocumentNumber_AcceptsEveryFormat()
    {
        AccessScope.ParseDocumentNumber("418").Should().Be(418);
        AccessScope.ParseDocumentNumber("00000418").Should().Be(418);
        AccessScope.ParseDocumentNumber("SI 00000418").Should().Be(418);
        AccessScope.ParseDocumentNumber("SI-00000418").Should().Be(418);
        AccessScope.ParseDocumentNumber("SI").Should().BeNull();
    }

    [Fact]
    public void EscapeLike_Wildcards_AreLiteral()
    {
        SearchPatterns.Contains(" 50%_off\\ ").Should().Be("%50\\%\\_off\\\\%");
    }

    [Fact]
    public void DocumentRefs_Refund_IsRfAnd8Digits()
    {
        DocumentRefs.Refund(21).Should().Be("RF 00000021");
    }
}
