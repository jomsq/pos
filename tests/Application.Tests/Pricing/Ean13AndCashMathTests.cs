using Contracts.Shifts;
using FluentAssertions;
using Pricing;

namespace Application.Tests.Pricing;

public class Ean13AndCashMathTests
{
    [Theory]
    [InlineData("4806502170126", false)]
    [InlineData("4800016644290", true)]
    [InlineData("2000000000015", true)]
    [InlineData("123", false)]
    [InlineData(null, false)]
    public void IsValid_ChecksLengthDigitsAndCheckDigit(string? code, bool expected)
    {
        Ean13.IsValid(code).Should().Be(expected);
    }

    [Theory]
    [InlineData("769503412177", "0769503412177")]     // UPC-A as scanners send it: the leading 0 comes back
    [InlineData("0769503412177", "0769503412177")]    // already EAN-13
    [InlineData("4800016644290", "4800016644290")]
    [InlineData(" 769503412177 ", "0769503412177")]   // trimmed first
    [InlineData("769503412178", "769503412178")]      // wrong check digit: left alone, still invalid
    [InlineData("12345", "12345")]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void Normalize_TurnsUpcAIntoEan13(string? code, string? expected)
    {
        Ean13.Normalize(code).Should().Be(expected);
    }

    [Fact]
    public void InStore_FirstSequence_MatchesDesignRiceCode()
    {
        Ean13.InStore(1).Should().Be("2000000000015");
    }

    [Fact]
    public void Total_OpeningCountFromDesign_Is2000()
    {
        var counts = new[]
        {
            new DenominationCountDto(1000, false, 1), new DenominationCountDto(500, false, 1),
            new DenominationCountDto(100, false, 3), new DenominationCountDto(50, false, 2),
            new DenominationCountDto(20, false, 5),
        };

        CashMath.Total(counts).Should().Be(2000m);
    }

    [Fact]
    public void ShortageNeedsApproval_OnlyAboveThreshold()
    {
        CashMath.ShortageNeedsApproval(-35m, 20m).Should().BeTrue();
        CashMath.ShortageNeedsApproval(-20m, 20m).Should().BeFalse();
        CashMath.ShortageNeedsApproval(15m, 20m).Should().BeFalse();
    }

    [Fact]
    public void FormatSiNo_PadsToEightDigits()
    {
        CashMath.FormatSiNo(418).Should().Be("00000418");
    }

    [Fact]
    public void ExpectedCash_AddsEServicesNet_DefaultsToZero()
    {
        CashMath.ExpectedCash(1000m, 500m, 50m, 30m).Should().Be(1420m);
        CashMath.ExpectedCash(1000m, 500m, 50m, 30m, eServicesNet: -840m).Should().Be(580m);
    }
}
