using System.Reflection;
using KnowledgeNetworkCode.Orchestration.TestSupport.Rules;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests;

/// <summary>The test rules, run against the integration tests.</summary>
public sealed class TestRulesTests : TestRules
{
    /// <summary>
    /// Every launch-allowance row names a test method that exists. The reason column says why the
    /// test still needs real git; only a person can judge that, so it is not read here.
    /// </summary>
    [Fact]
    public void LaunchAllowances_Always_NameARealTest()
    {
        const string rows = "src/tests/test-launch-exceptions.csv";

        var tests = typeof(TestRulesTests)
            .Assembly
            .GetTypes()
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
            .Select(method => $"{method.DeclaringType!.FullName}.{method.Name}")
            .ToHashSet(StringComparer.Ordinal);

        var offenders = File.ReadAllLines(Path.Combine(RepositoryRoot(), rows))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#') && !line.StartsWith("test,", StringComparison.Ordinal))
            .Select(line => line.Split(',')[0].Trim())
            .Where(test => !tests.Contains(test));

        AssertNone(offenders, $"These rows of {rows} name no integration test:");
    }
}
