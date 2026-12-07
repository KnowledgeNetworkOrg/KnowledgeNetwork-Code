using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

public sealed partial class TestRulesTests
{
    [Fact]
    public void Program_Always_UsesTheStrayRequestGuardBeforeAnyOtherMiddleware()
    {
        // Program.cs has no class to name a test after, so the wiring it must keep is a rule here.
        const string path = "src/backend/KnowledgeNetworkCode.Api/Program.cs";
        const string guard = "app.UseMiddleware<StrayRequestGuard>()";
        var lines = File.ReadAllLines(Path.Combine(RepositoryRoot(), path));
        var offenders = new List<string>();
        var found = false;

        for (var line = 0; line < lines.Length; line++)
        {
            var text = lines[line];

            if (text.TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            if (found)
            {
                break;
            }

            if (text.Contains(guard, StringComparison.Ordinal))
            {
                if (text != text.TrimStart())
                {
                    offenders.Add($"{path}:{line + 1}: the guard is indented, so it may not always be wired");
                }

                found = true;
                continue;
            }

            if (text.Contains("app.Use", StringComparison.Ordinal)
                || text.Contains("app.Map", StringComparison.Ordinal))
            {
                offenders.Add($"{path}:{line + 1}: {text.Trim()} comes before the guard");
            }
        }

        if (!found)
        {
            offenders.Add($"{path}: has no line holding {guard}");
        }

        AssertNone(offenders, "Program.cs uses the stray-request guard before any other middleware. It does not:");
    }
}
