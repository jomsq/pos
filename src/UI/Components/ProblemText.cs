using System.Text.RegularExpressions;
using UI.Services.Api;

namespace UI.Components;

/// <summary>
/// Server validation messages that have no input next to them (e.g. "lines": "Receive at least one item before
/// posting.", or "lines[2].purchaseOrderLineId") go in the page banner, so none is lost. Keys are matched without
/// regard to case: the API sends "lines[0].UnitName" as well as "lines[0].unitName".
/// </summary>
public static class ProblemText
{
    /// <param name="problem">The 400 ProblemDetails.</param>
    /// <param name="unmatched">Messages ContractValidator could not place on any field.</param>
    /// <param name="shownInline">Patterns of the keys that have a ValidationMessage on the page.</param>
    /// <returns>The banner text, or null when every message is already shown next to its field.</returns>
    public static string? Banner(Problem problem, IReadOnlyList<string> unmatched, params string[] shownInline)
    {
        var hidden = problem.Errors
            .Where(e => !shownInline.Any(p => Regex.IsMatch(e.Key, p, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100))))
            .SelectMany(e => e.Value);
        var messages = unmatched.Concat(hidden).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();
        return messages.Count > 0 ? string.Join(" ", messages) : null;
    }
}
