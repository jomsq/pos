using Bunit;
using FluentAssertions;
using NSubstitute;
using UI.Features.Settings;
using UI.Platform;
using UI.Tests.Support;

namespace UI.Tests.Features;

/// <summary>Settings › Hardware on the Windows app, where the receipt printer can be picked.</summary>
public sealed class HardwareTabTests : PosTestContext
{
    public HardwareTabTests()
    {
        SignInBackOffice();
        Printer.Capabilities.Returns(new PrinterCapabilities(SupportsRawPrinting: true, SupportsDrawer: true, SupportsPrinterSelection: true));
    }

    [Fact]
    public void HardwareTab_NoPrinterPicked_ShowsTheAutomaticReceiptPrinter()
    {
        Printers("Microsoft Print to PDF", "EPSON L3150 Series", "POS-58");

        var cut = Render<HardwareTab>();

        cut.WaitForAssertion(() => cut.Find("select option[value='']").TextContent.Should().Be("Automatic: POS-58"));
    }

    [Fact]
    public void HardwareTab_NoReceiptPrinterInstalled_AsksToPickOne()
    {
        Printers("Microsoft Print to PDF", "EPSON L3150 Series");

        var cut = Render<HardwareTab>();

        cut.WaitForAssertion(() => cut.Find("select option[value='']").TextContent.Should().Be("Pick a printer"));
    }

    private void Printers(params string[] names) =>
        Printer.GetPrintersAsync(default).ReturnsForAnyArgs(Task.FromResult<IReadOnlyList<string>>(names));
}
