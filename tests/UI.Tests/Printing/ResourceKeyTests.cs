using System.Resources;
using System.Text.RegularExpressions;
using FluentAssertions;

namespace UI.Tests.Printing;

public sealed partial class ResourceKeyTests
{
    [Fact]
    public void Strings_EveryKeyUsedInUi_ExistsInResx()
    {
        var root = FindRepoRoot();
        var uiDir = Path.Combine(root, "src", "UI");
        var resources = new ResourceManager("UI.Resources.Strings", typeof(UI.Resources.Strings).Assembly);
        var files = Directory.EnumerateFiles(uiDir, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        var missing = files
            .SelectMany(f => KeyPattern().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Where(k => !k.EndsWith('.'))
            .Distinct()
            .Where(k => resources.GetString(k, System.Globalization.CultureInfo.InvariantCulture) is null)
            .ToList();

        missing.Should().BeEmpty();
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "App.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [GeneratedRegex(@"\b[Ll]\[""([A-Za-z0-9_.]+)""")]
    private static partial Regex KeyPattern();
}
