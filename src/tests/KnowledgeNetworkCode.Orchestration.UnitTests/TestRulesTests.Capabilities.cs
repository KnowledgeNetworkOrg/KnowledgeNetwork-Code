using System.Text.RegularExpressions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

public sealed partial class TestRulesTests
{
    [Fact]
    public void CapabilitiesProject_Always_ReferencesNoOtherProjectAndNoWebOrMcpPackage()
    {
        var project = Path.Combine(
            RepositoryRoot(),
            "src/backend/KnowledgeNetworkCode.Capabilities/KnowledgeNetworkCode.Capabilities.csproj");
        var text = File.ReadAllText(project);
        var offenders = new List<string>();

        if (text.Contains("<ProjectReference", StringComparison.Ordinal))
        {
            offenders.Add("the project references another project");
        }

        foreach (Match reference in References().Matches(text))
        {
            var include = reference.Groups["include"].Value;

            if (include.Contains("AspNetCore", StringComparison.OrdinalIgnoreCase)
                || include.Contains("ModelContextProtocol", StringComparison.OrdinalIgnoreCase))
            {
                offenders.Add($"the project references {include}");
            }
        }

        AssertNone(
            offenders,
            "The Capabilities project references no other project and no web or MCP package. It does:");
    }

    /// <summary>A package or framework reference, and the name it includes.</summary>
    [GeneratedRegex("<(?:PackageReference|FrameworkReference)\\b[^>]*Include=\"(?<include>[^\"]+)\"")]
    private static partial Regex References();
}
