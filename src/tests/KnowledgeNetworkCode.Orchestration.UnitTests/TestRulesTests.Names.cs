using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>The rule that a test's first part is the member its body reaches.</summary>
public sealed partial class TestRulesTests
{
    [Fact]
    public void TestNames_Always_ReachTheMemberTheyName()
    {
        using var folder = new TempFolder("kn-rules-");
        var planted = Path.Combine(folder.Path, "Planted");

        Directory.CreateDirectory(planted);
        File.WriteAllText(
            Path.Combine(planted, "RunCoordinatorTests.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.UnitTests.Planted;

            public sealed class TYPE
            {
                ATTRIBUTE
                public async Task METHOD_REACHED()
                {
                    await CALL_REACHED;
                }

                ATTRIBUTE
                public async Task METHOD_OTHER()
                {
                    await CALL_OTHER;
                }
            }
            """
                .Replace("TYPE", "RunCoordinator" + "Tests", StringComparison.Ordinal)
                .Replace("ATTRIBUTE", "[" + "Fact]", StringComparison.Ordinal)
                .Replace("METHOD_REACHED", "Start" + "Async_ReachesStartAsync_CallsIt", StringComparison.Ordinal)
                .Replace("METHOD_OTHER", "Start" + "Async_ReachesRetryAsync_CallsAnother", StringComparison.Ordinal)
                .Replace("CALL_REACHED", "Start" + "Async()", StringComparison.Ordinal)
                .Replace("CALL_OTHER", "Retry" + "Async()", StringComparison.Ordinal));

        StartMemberOffences(folder.Path).ShouldBe(
            new[] { $"Planted/RunCoordinatorTests.cs: StartAsync_ReachesRetryAsync_CallsAnother" });
    }
}
