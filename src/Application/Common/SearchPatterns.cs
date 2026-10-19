namespace Application.Common;

/// <summary>Builds LIKE / ILIKE patterns from user input so %, _ and \ match literally.</summary>
public static class SearchPatterns
{
    /// <summary>The escape character passed to EF.Functions.ILike.</summary>
    public const string Escape = "\\";

    /// <summary>Escapes \, % and _ in user input.</summary>
    public static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// <summary>"%term%" with the term escaped and trimmed.</summary>
    public static string Contains(string term) => "%" + EscapeLike(term.Trim()) + "%";
}
