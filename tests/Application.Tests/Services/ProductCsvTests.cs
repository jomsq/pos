using System.Text;
using Application.Catalog;
using Application.Common;
using FluentAssertions;

namespace Application.Tests.Services;

public class ProductCsvTests
{
    private static byte[] Utf8(string text, bool bom = false) =>
        bom ? [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)] : Encoding.UTF8.GetBytes(text);

    [Fact]
    public void Read_HeadersInAnyOrderAndCase_MatchesColumns()
    {
        var file = ProductCsv.Read(Utf8("Retail_Price,SKU,Name\r\n16.00,NDL-1,Pancit\r\n", bom: true));

        file.FileErrors.Should().BeEmpty();
        var row = file.Rows.Should().ContainSingle().Subject;
        row.LineNo.Should().Be(2);
        row.Get(ProductCsv.Sku).Should().Be("NDL-1");
        row.Get(ProductCsv.RetailPrice).Should().Be("16.00");
        row.Get(ProductCsv.Barcode).Should().BeNull();
    }

    [Fact]
    public void Read_UnknownAndMissingColumns_AreFileErrors()
    {
        var file = ProductCsv.Read(Utf8("sku,price,colour\r\nA,1,red\r\n"));

        file.FileErrors.Should().Contain(e => e.Contains("\"price\"") && e.StartsWith("Unknown"));
        file.FileErrors.Should().Contain(e => e.Contains("\"colour\""));
        file.FileErrors.Should().Contain("Missing column \"name\".");
        file.FileErrors.Should().Contain("Missing column \"retail_price\".");
        file.Rows.Should().BeEmpty();
    }

    [Fact]
    public void Read_DuplicateColumn_IsFileError()
    {
        ProductCsv.Read(Utf8("sku,name,retail_price,SKU\r\n")).FileErrors.Should().ContainSingle(e => e.Contains("more than once"));
    }

    [Fact]
    public void Read_TooManyRows_IsFileError()
    {
        var csv = new StringBuilder("sku,name,retail_price\n");
        for (var i = 0; i <= ProductCsv.MaxRows; i++)
        {
            csv.Append("S").Append(i).Append(",N,1\n");
        }

        ProductCsv.Read(Utf8(csv.ToString())).FileErrors.Should().ContainSingle(e => e.Contains("more than 5,000 rows"));
    }

    [Fact]
    public void Read_TooLarge_IsFileError()
    {
        ProductCsv.Read(new byte[ProductCsv.MaxBytes + 1]).FileErrors.Should().ContainSingle(e => e.Contains("2 MB"));
    }

    [Fact]
    public void Read_BlankLinesAndEmptyRows_AreSkippedAndLinesNumberedFromTheFile()
    {
        var file = ProductCsv.Read(Utf8("sku,name,retail_price\n\n,,\nA,Apple,5\n"));

        file.Rows.Should().ContainSingle().Which.LineNo.Should().Be(4);
    }

    [Fact]
    public void Decode_InvalidUtf8_FallsBackToWindows1252()
    {
        // "Piña" saved by Excel as plain CSV on Windows: ñ is 0xF1 in Windows-1252 and invalid on its own in UTF-8.
        var bytes = Encoding.ASCII.GetBytes("sku,name,retail_price\r\nP1,Pi?a,5\r\n");
        bytes[Array.IndexOf(bytes, (byte)'?')] = 0xF1;

        var file = ProductCsv.Read(bytes);

        file.Rows.Single().Get(ProductCsv.Name).Should().Be("Piña");
    }

    [Fact]
    public void Decode_Utf8WithBom_RemovesBom()
    {
        ProductCsv.Decode(Utf8("sku", bom: true)).Should().Be("sku");
        ProductCsv.Decode(Utf8("₱ñ")).Should().Be("₱ñ");
    }

    [Theory]
    [InlineData("16", 16)]
    [InlineData("1,234.50", 1234.50)]
    [InlineData("₱1,234.50", 1234.50)]
    [InlineData(" ₱ 17.00 ", 17)]
    [InlineData("-3", -3)]
    public void TryParseNumber_InvariantWithPesoAndCommas_Parses(string text, double expected)
    {
        ProductCsv.TryParseNumber(text, out var value).Should().BeTrue();
        value.Should().Be((decimal)expected);
    }

    [Theory]
    [InlineData("12,5x")]
    [InlineData("1e3")]
    [InlineData("abc")]
    public void TryParseNumber_NotANumber_False(string text)
    {
        ProductCsv.TryParseNumber(text, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("yes", true)]
    [InlineData("Y", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    [InlineData("no", false)]
    [InlineData("n", false)]
    [InlineData("False", false)]
    [InlineData("0", false)]
    public void TryParseBool_KnownWords_Parse(string text, bool expected)
    {
        ProductCsv.TryParseBool(text, out var value).Should().BeTrue();
        value.Should().Be(expected);
    }

    [Fact]
    public void TryParseBool_Other_False()
    {
        ProductCsv.TryParseBool("maybe", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("=SUM(A1)", "'=SUM(A1)")]
    [InlineData("+63 917", "'+63 917")]
    [InlineData("-x", "'-x")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("\tx", "'\tx")]
    [InlineData("'quoted", "''quoted")]
    [InlineData("Pancit", "Pancit")]
    public void Text_FormulaStart_GetsApostropheAndCleanTextRemovesIt(string value, string exported)
    {
        CsvFiles.Text(value).Should().Be(exported);
        ProductCsv.CleanText(exported).Should().Be(value.Trim());
    }

    [Fact]
    public void Write_Csv_HasBomHeaderAndInvariantNumbers()
    {
        var bytes = CsvFiles.Write(["a", "b"], [["x, y", CsvFiles.Money(1234.5m)]]);

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        Encoding.UTF8.GetString(bytes[3..]).Should().Be("a,b\r\n\"x, y\",1234.50\r\n");
    }

    [Fact]
    public void Template_HeaderAndExamples_ParseWithoutFileErrors()
    {
        var template = new ProductImportService(null!, null!, null!, null!, null!, TimeProvider.System, null!).Template();
        var file = ProductCsv.Read(template.Content);

        file.FileErrors.Should().BeEmpty();
        file.Rows.Should().HaveCount(2);
        file.Rows[0].Get(ProductCsv.TierName(2)).Should().Be("Per Box (72)");
        file.Rows[0].Get(ProductCsv.UnitName(1)).Should().Be("box");
        file.Rows[1].Get(ProductCsv.BaseUnit).Should().Be("kg");
    }
}
