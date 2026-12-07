using System.Text;
using System.Text.RegularExpressions;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>
/// A reading kept only for rows written before some change says which layout it was written for, so
/// the layout change that makes it dead fails the suite at that reading.
/// </summary>
public sealed partial class TestRulesTests
{
    private const string OlderRowsMarker = "Older rows: layout ";

    [Fact]
    public void OlderRowReadings_Always_NameTheCurrentLayout()
    {
        var root = RepositoryRoot();
        var backend = Path.Combine(root, "src/backend");
        var offenders = new List<string>();

        foreach (var path in RepositoryFiles(root, backend)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(Path.Combine(root, path));

            foreach (var (line, layout) in OlderRowMarkersBelowTheLayout(text))
            {
                offenders.Add(
                    $"{path}:{line}: reads rows of layout {layout}, below {RunsDatabaseLayout.Version}");
            }
        }

        AssertNone(
            offenders,
            "A reading kept for older rows is removed with the layout it was written for. These are below it:");
    }

    [Fact]
    public void OlderRowReadings_MarkerBelowTheLayout_ReportsIt()
    {
        OlderRowMarkersBelowTheLayout($"// {OlderRowsMarker}{RunsDatabaseLayout.Version - 1}.")
            .ShouldBe([(1, RunsDatabaseLayout.Version - 1)]);
    }

    [Fact]
    public void OlderRowReadings_MarkerAtTheLayout_ReportsNothing()
    {
        OlderRowMarkersBelowTheLayout($"// {OlderRowsMarker}{RunsDatabaseLayout.Version}.").ShouldBeEmpty();
    }

    [Fact]
    public void OlderRowReadings_MarkerInAString_ReportsNothing()
    {
        string[] lines =
        [
            $"var a = \"{OlderRowsMarker}{RunsDatabaseLayout.Version - 1}.\";",
            $"var b = @\"{OlderRowsMarker}{RunsDatabaseLayout.Version - 1}.\";",
        ];

        OlderRowMarkersBelowTheLayout(string.Join('\n', lines)).ShouldBeEmpty();
    }

    private static IReadOnlyList<(int Line, long Layout)> OlderRowMarkersBelowTheLayout(string text) =>
        [.. OlderRowMarkers(text).Where(marker => marker.Layout < RunsDatabaseLayout.Version)];

    /// <summary>The markers in a text's comments, each with the line it sits on and its layout.</summary>
    private static IReadOnlyList<(int Line, long Layout)> OlderRowMarkers(string text)
    {
        var marker = new Regex(
            Regex.Escape(OlderRowsMarker) + @"(?<layout>\d+)\.",
            RegexOptions.CultureInvariant);
        var lines = WithoutStrings(text).Split('\n');
        var found = new List<(int Line, long Layout)>();

        for (var line = 0; line < lines.Length; line++)
        {
            foreach (Match match in marker.Matches(lines[line]))
            {
                found.Add((line + 1, long.Parse(match.Groups["layout"].Value)));
            }
        }

        return found;
    }

    /// <summary>
    /// The text with its string and character literals blanked out, and newlines kept, so a marker
    /// in a comment is read while the same words inside a string are not.
    /// </summary>
    private static string WithoutStrings(string text)
    {
        var blanked = new StringBuilder(text.Length);
        var i = 0;

        while (i < text.Length)
        {
            var c = text[i];

            if (c == '\'')
            {
                var end = EndOfCharacter(text, i);

                // An apostrophe in a comment closes no literal, so it is left in place.
                if (end > i + 1 && text[end - 1] == '\'')
                {
                    Blank(blanked, text, i, end);
                    i = end;
                    continue;
                }
            }

            if (TryEndOfString(text, i, out var stringEnd))
            {
                Blank(blanked, text, i, stringEnd);
                i = stringEnd;
                continue;
            }

            blanked.Append(c);
            i++;
        }

        return blanked.ToString();
    }
}
