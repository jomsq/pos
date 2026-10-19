using System.Globalization;

namespace UI.Services.Api;

/// <summary>Builds query strings with invariant numbers and ISO dates.</summary>
internal sealed class Query
{
    private readonly List<string> _parts = [];

    public Query Add(string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            _parts.Add(name + "=" + Uri.EscapeDataString(value.Trim()));
        }

        return this;
    }

    public Query Add(string name, DateOnly? value) =>
        value is { } date ? Add(name, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)) : this;

    public Query Add(string name, Guid? value) => value is { } id ? Add(name, id.ToString()) : this;

    public Query Add(string name, int value) => Add(name, value.ToString(CultureInfo.InvariantCulture));

    public string ToString(string path) => _parts.Count == 0 ? path : path + "?" + string.Join('&', _parts);
}
