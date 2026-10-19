namespace UI.Printing;

/// <summary>Code 39 bar pattern for the SI number barcode on the receipt preview and browser print.</summary>
public static class Code39
{
    // 9 elements per character, alternating bar/space starting with a bar; 'w' = wide, 'n' = narrow.
    private static readonly Dictionary<char, string> Patterns = new()
    {
        ['0'] = "nnnwwnwnn",
        ['1'] = "wnnwnnnnw",
        ['2'] = "nnwwnnnnw",
        ['3'] = "wnwwnnnnn",
        ['4'] = "nnnwwnnnw",
        ['5'] = "wnnwwnnnn",
        ['6'] = "nnwwwnnnn",
        ['7'] = "nnnwnnwnw",
        ['8'] = "wnnwnnwnn",
        ['9'] = "nnwwnnwnn",
        ['A'] = "wnnnnwnnw",
        ['B'] = "nnwnnwnnw",
        ['C'] = "wnwnnwnnn",
        ['D'] = "nnnnwwnnw",
        ['E'] = "wnnnwwnnn",
        ['F'] = "nnwnwwnnn",
        ['G'] = "nnnnnwwnw",
        ['H'] = "wnnnnwwnn",
        ['I'] = "nnwnnwwnn",
        ['J'] = "nnnnwwwnn",
        ['K'] = "wnnnnnnww",
        ['L'] = "nnwnnnnww",
        ['M'] = "wnwnnnnwn",
        ['N'] = "nnnnwnnww",
        ['O'] = "wnnnwnnwn",
        ['P'] = "nnwnwnnwn",
        ['Q'] = "nnnnnnwww",
        ['R'] = "wnnnnnwwn",
        ['S'] = "nnwnnnwwn",
        ['T'] = "nnnnwnwwn",
        ['U'] = "wwnnnnnnw",
        ['V'] = "nwwnnnnnw",
        ['W'] = "wwwnnnnnn",
        ['X'] = "nwnnwnnnw",
        ['Y'] = "wwnnwnnnn",
        ['Z'] = "nwwnwnnnn",
        ['-'] = "nwnnnnwnw",
        ['.'] = "wwnnnnwnn",
        [' '] = "nwwnnnwnn",
        ['*'] = "nwnnwnwnn",
    };

    public sealed record Element(int Width, bool IsBar);

    /// <summary>Elements in narrow-module units (narrow 1, wide 3) including the * start and stop characters.</summary>
    public static IReadOnlyList<Element> Encode(string text)
    {
        var elements = new List<Element>();
        var data = "*" + new string(text.ToUpperInvariant().Where(Patterns.ContainsKey).Where(c => c != '*').ToArray()) + "*";
        for (var i = 0; i < data.Length; i++)
        {
            var pattern = Patterns[data[i]];
            for (var j = 0; j < pattern.Length; j++)
            {
                elements.Add(new Element(pattern[j] == 'w' ? 3 : 1, j % 2 == 0));
            }

            if (i < data.Length - 1)
            {
                elements.Add(new Element(1, false));
            }
        }

        return elements;
    }
}
