using System.Globalization;
using System.Text;
using CsvHelper;
using CsvHelper.Configuration;

namespace Application.Catalog;

/// <summary>One data row of a products CSV: the line in the file (header = line 1) and its cleaned cells by column.</summary>
public sealed record ProductCsvRow(int LineNo, IReadOnlyDictionary<string, string> Cells)
{
    /// <summary>The cleaned cell, or null when the column is missing or the cell is blank.</summary>
    public string? Get(string column) => Cells.TryGetValue(column, out var value) && value.Length > 0 ? value : null;

    public bool AnyFilled(IEnumerable<string> columns) => columns.Any(c => Get(c) is not null);
}

/// <summary>A parsed products CSV. When FileErrors is not empty the file can't be imported and Rows may be incomplete.</summary>
public sealed record ProductCsvFile(IReadOnlyList<string> FileErrors, IReadOnlyList<ProductCsvRow> Rows);

/// <summary>The products CSV format: columns, reading (encoding, headers, limits) and cell values. Pure logic.</summary>
public static class ProductCsv
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxRows = 5000;
    public const int TierColumns = 5;
    public const int UnitColumns = 3;

    public const string Sku = "sku";
    public const string Name = "name";
    public const string Barcode = "barcode";
    public const string Category = "category";
    public const string BaseUnit = "base_unit";
    public const string CostPrice = "cost_price";
    public const string RetailPrice = "retail_price";
    public const string ReorderLevel = "reorder_level";
    public const string ReorderQty = "reorder_qty";
    public const string PreferredSupplier = "preferred_supplier";
    public const string TrackExpiry = "track_expiry";
    public const string ScPwdEligible = "sc_pwd_eligible";
    public const string BasicNecessity = "basic_necessity";
    public const string VatExempt = "vat_exempt";
    public const string Active = "active";
    public const string OpeningStock = "opening_stock";

    public static string TierName(int n) => $"tier{n}_name";
    public static string TierMinQty(int n) => $"tier{n}_min_qty";
    public static string TierPrice(int n) => $"tier{n}_price";
    public static string UnitName(int n) => $"unit{n}_name";
    public static string UnitQty(int n) => $"unit{n}_qty";
    public static string UnitBarcode(int n) => $"unit{n}_barcode";
    public static string UnitSellable(int n) => $"unit{n}_sellable";

    public static IReadOnlyList<string> TierCells(int n) => [TierName(n), TierMinQty(n), TierPrice(n)];
    public static IReadOnlyList<string> UnitCells(int n) => [UnitName(n), UnitQty(n), UnitBarcode(n), UnitSellable(n)];

    /// <summary>Every column, in template order.</summary>
    public static readonly IReadOnlyList<string> Columns =
    [
        Sku, Name, Barcode, Category, BaseUnit, CostPrice, RetailPrice, ReorderLevel, ReorderQty, PreferredSupplier,
        TrackExpiry, ScPwdEligible, BasicNecessity, VatExempt, Active, OpeningStock,
        .. Enumerable.Range(1, TierColumns).SelectMany(TierCells),
        .. Enumerable.Range(1, UnitColumns).SelectMany(UnitCells),
    ];

    public static readonly IReadOnlyList<string> RequiredColumns = [Sku, Name, RetailPrice];

    private static readonly HashSet<string> Known = new(Columns, StringComparer.Ordinal);

    /// <summary>
    /// Reads a products CSV. UTF-8 with or without BOM; bytes that aren't valid UTF-8 are read as Windows-1252 (Excel's
    /// plain "CSV" on Windows). Headers match case-insensitively in any order. Blank lines are skipped.
    /// </summary>
    public static ProductCsvFile Read(byte[] bytes)
    {
        if (bytes.Length > MaxBytes)
        {
            return new ProductCsvFile(["The file is larger than 2 MB."], []);
        }

        var text = Decode(bytes);
        var config = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            HasHeaderRecord = true,
            BadDataFound = null,
            MissingFieldFound = null,
            HeaderValidated = null,
            IgnoreBlankLines = true,
            DetectColumnCountChanges = false,
        };

        using var reader = new StringReader(text);
        using var csv = new CsvReader(reader, config);
        if (!csv.Read() || !csv.ReadHeader() || csv.HeaderRecord is not { Length: > 0 } header)
        {
            return new ProductCsvFile(["The file is empty."], []);
        }

        var errors = new List<string>();
        var names = header.Select(h => (h ?? "").Trim().ToLowerInvariant()).ToArray();
        var seen = new HashSet<string>();
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            if (name.Length == 0)
            {
                continue;
            }

            if (!Known.Contains(name))
            {
                errors.Add($"Unknown column \"{header[i].Trim()}\".");
            }
            else if (!seen.Add(name))
            {
                errors.Add($"Column \"{name}\" appears more than once.");
            }
        }

        errors.AddRange(RequiredColumns.Where(c => !seen.Contains(c)).Select(c => $"Missing column \"{c}\"."));
        if (errors.Count > 0)
        {
            return new ProductCsvFile(errors, []);
        }

        var rows = new List<ProductCsvRow>();
        while (csv.Read())
        {
            var cells = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < names.Length && i < csv.Parser.Count; i++)
            {
                if (names[i].Length > 0)
                {
                    cells[names[i]] = CleanText(csv.GetField(i));
                }
            }

            if (cells.Values.All(v => v.Length == 0))
            {
                continue;
            }

            if (rows.Count == MaxRows)
            {
                return new ProductCsvFile([$"The file has more than {MaxRows:N0} rows. Split it into smaller files."], []);
            }

            rows.Add(new ProductCsvRow(csv.Parser.RawRow, cells));
        }

        return new ProductCsvFile([], rows);
    }

    /// <summary>Strict UTF-8 (BOM removed), else Windows-1252.</summary>
    public static string Decode(byte[] bytes)
    {
        string text;
        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            text = Windows1252.GetString(bytes);
        }

        return text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
    }

    private static Encoding Windows1252 => CodePagesEncodingProvider.Instance.GetEncoding(1252)
        ?? throw new InvalidOperationException("Windows-1252 is not available.");

    /// <summary>Trims the cell and removes one leading ' (added by the export to stop spreadsheet formulas).</summary>
    public static string CleanText(string? value)
    {
        var text = (value ?? "").Trim();
        return text.StartsWith('\'') ? text[1..].Trim() : text;
    }

    /// <summary>Invariant numbers; a leading ₱ and thousands commas are removed. False when it isn't a number.</summary>
    public static bool TryParseNumber(string text, out decimal value)
    {
        var cleaned = text.Trim();
        if (cleaned.StartsWith('₱'))
        {
            cleaned = cleaned[1..].Trim();
        }

        cleaned = cleaned.Replace(",", "");
        return decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out value);
    }

    /// <summary>yes/no, y/n, true/false or 1/0, ignoring case. False when it isn't one of those.</summary>
    public static bool TryParseBool(string text, out bool value)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "yes" or "y" or "true" or "1":
                value = true;
                return true;
            case "no" or "n" or "false" or "0":
                value = false;
                return true;
            default:
                value = false;
                return false;
        }
    }
}
