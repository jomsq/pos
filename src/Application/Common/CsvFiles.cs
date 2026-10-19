using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;

namespace Application.Common;

/// <summary>A CSV download: the file name for Content-Disposition and the bytes (UTF-8 with BOM).</summary>
public sealed record CsvFile(string FileName, byte[] Content)
{
    public const string ContentType = "text/csv; charset=utf-8";
}

/// <summary>CSV writing rules shared by every export: UTF-8 with BOM, commas, a header row, invariant numbers.</summary>
public static class CsvFiles
{
    public static readonly CsvConfiguration Config = new(CultureInfo.InvariantCulture)
    {
        Delimiter = ",",
        HasHeaderRecord = true,
        NewLine = "\r\n",
    };

    public static byte[] Write(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)))
        using (var csv = new CsvWriter(writer, Config))
        {
            foreach (var name in header)
            {
                csv.WriteField(name);
            }

            csv.NextRecord();
            foreach (var row in rows)
            {
                foreach (var field in row)
                {
                    csv.WriteField(field ?? "");
                }

                csv.NextRecord();
            }
        }

        return stream.ToArray();
    }

    /// <summary>
    /// User text for a CSV cell. A leading ' is added in front of text that starts with = + - @, tab or CR, so a
    /// spreadsheet never runs it as a formula; the import removes it again. Text that already starts with ' gets
    /// one too, so it survives the round trip.
    /// </summary>
    public static string? Text(string? value) =>
        value is { Length: > 0 } && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\'' ? "'" + value : value;

    public static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Cost per unit keeps up to 4 decimals (weighted average cost).</summary>
    public static string Cost(decimal value) => value.ToString("0.00##", CultureInfo.InvariantCulture);

    public static string Qty(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Bool(bool value) => value ? "yes" : "no";

    /// <summary>"sales-lines-2026-10-19.csv" for one day, "sales-lines-2026-10-01-to-2026-10-19.csv" for a range.</summary>
    public static string RangeFileName(string prefix, DateOnly from, DateOnly to) =>
        from == to ? $"{prefix}-{Date(from)}.csv" : $"{prefix}-{Date(from)}-to-{Date(to)}.csv";
}
