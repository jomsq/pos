namespace Contracts.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize);

public sealed record ClientVersionDto(string MinimumVersion, string LatestVersion);

/// <summary>Header names shared by the API and both UIs.</summary>
public static class PosHeaders
{
    /// <summary>Secret issued when a counter is registered; required for PIN login.</summary>
    public const string TerminalKey = "X-Terminal-Key";
}
