using System.Text.RegularExpressions;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>
/// The prompts name the finding headings only through <c>StepReply</c>, so renaming a heading cannot
/// leave a typed copy behind in one of them.
/// </summary>
public sealed partial class TestRulesTests
{
    [Fact]
    public void AgentPromptsFile_Always_NamesTheFindingHeadingsOnlyThroughStepReply()
    {
        // An approved prompt reads the same whether its words are typed or built, so the source is
        // the only place a typed heading shows.
        const string path = "src/backend/KnowledgeNetworkCode.Orchestration/Agents/AgentPrompts.cs";
        var typed = new Regex(@"\bMust fix\b|(?<![.\w])(Optional|Nits?)\b", RegexOptions.CultureInvariant);
        var lines = File.ReadAllLines(Path.Combine(RepositoryRoot(), path));
        var offenders = new List<string>();

        for (var line = 0; line < lines.Length; line++)
        {
            if (lines[line].TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (typed.IsMatch(lines[line]))
            {
                offenders.Add($"{path}:{line + 1}: types a finding heading instead of naming StepReply");
            }
        }

        AssertNone(
            offenders,
            "The prompts name the finding headings only through StepReply. These lines do not:");
    }
}
