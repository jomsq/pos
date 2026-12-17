using FluentAssertions;
using UI.Printing;

namespace UI.Tests.Printing;

public sealed class ReceiptPrinterMatchTests
{
    [Fact]
    public void Pick_TypicalCounterPc_PicksTheThermalPrinter()
    {
        string[] installed = ["Microsoft Print to PDF", "Microsoft XPS Document Writer", "EPSON L3150 Series", "Fax", "POS-58"];

        ReceiptPrinterMatch.Pick(installed).Should().Be("POS-58");
    }

    [Theory]
    [InlineData("POS58 Printer")]
    [InlineData("XP-58")]
    [InlineData("XP-80C")]
    [InlineData("Xprinter XP-365B")]
    [InlineData("EPSON TM-T82III Receipt")]
    [InlineData("EPSON TM-U220")]
    [InlineData("ZJ-58")]
    [InlineData("Star TSP100")]
    [InlineData("RONGTA 80mm Series Printer")]
    [InlineData("Thermal Printer 58 mm")]
    [InlineData("Generic / Text Only")]
    public void Pick_ReceiptPrinterNames_AreRecognized(string name)
    {
        ReceiptPrinterMatch.Pick(["EPSON L3150 Series", name]).Should().Be(name);
    }

    [Theory]
    [InlineData("Microsoft Print to PDF")]
    [InlineData("Fax")]
    [InlineData("OneNote (Desktop)")]
    [InlineData("Composite Printer")]
    [InlineData("Generic PostScript Printer")]
    [InlineData("HP LaserJet PostScript")]
    [InlineData("Poster Printer")]
    [InlineData("EPSON L5590 Series")]
    [InlineData("HP LaserJet Pro M404")]
    public void Pick_OfficeAndVirtualPrinters_AreIgnored(string name)
    {
        ReceiptPrinterMatch.Pick([name]).Should().BeNull();
    }

    [Fact]
    public void Pick_PostScriptOfficePrinterNextToThermal_StillPicksTheThermal()
    {
        ReceiptPrinterMatch.Pick(["Generic PostScript Printer", "POS-58"]).Should().Be("POS-58");
    }

    [Fact]
    public void Pick_TwoReceiptPrinters_PicksNoneSoTheOwnerChooses()
    {
        ReceiptPrinterMatch.Pick(["POS-58", "XP-80C"]).Should().BeNull();
    }

    [Fact]
    public void Pick_SamePrinterListedTwice_StillPicksIt()
    {
        ReceiptPrinterMatch.Pick(["POS-58", "pos-58"]).Should().Be("POS-58");
    }

    [Fact]
    public void Pick_NoPrinters_ReturnsNull()
    {
        ReceiptPrinterMatch.Pick([]).Should().BeNull();
    }
}
