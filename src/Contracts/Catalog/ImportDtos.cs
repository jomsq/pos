using System.Text.Json.Serialization;

namespace Contracts.Catalog;

[JsonConverter(typeof(JsonStringEnumConverter<ImportAction>))]
public enum ImportAction
{
    Create,
    Update,
    Unchanged,
    Error,
}

/// <summary>One CSV data row. LineNo is the line in the file (the header is line 1). Changes lists what an Update would change.</summary>
public sealed record ImportRowResultDto(
    int LineNo,
    string? Sku,
    string? Name,
    ImportAction Action,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Changes);

/// <summary>FileErrors are problems with the whole file (missing columns, too many rows); then Rows may be empty.</summary>
public sealed record ImportPreviewDto(
    int RowCount,
    int CreateCount,
    int UpdateCount,
    int UnchangedCount,
    int ErrorCount,
    IReadOnlyList<string> FileErrors,
    IReadOnlyList<string> NewCategories,
    IReadOnlyList<ImportRowResultDto> Rows);

public sealed record ImportResultDto(int Created, int Updated, int Unchanged, IReadOnlyList<string> CreatedCategories);
