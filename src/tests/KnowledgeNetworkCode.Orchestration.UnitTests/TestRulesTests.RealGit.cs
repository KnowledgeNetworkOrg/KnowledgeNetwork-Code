using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests;

/// <summary>The rule that a test which writes real git says so.</summary>
public sealed partial class TestRulesTests
{
    /// <summary>
    /// The real-git tests a person has looked at and left without a git marker, with why. A name
    /// is never used to silence the rule for a whole class.
    /// </summary>
    private static readonly (string File, string Method, string Reason)[] KeptRealGitTests =
    [
        (
            "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Runs/StepRunning/AgentStepRunnerRunAsyncClaudeTests.cs",
            "RunAsync_RealClaudeCode_PlansEditsAndCommits",
            "It needs the Claude CLI, whose attribute is the gate that skips it. A second fact attribute would register the test twice."),
    ];

    [Fact]
    public void TestGit_Always_SaysWhenItWritesRealGit()
    {
        AssertNone(
            RealGitOffences(RepositoryRoot(), KeptRealGitTests),
            "Every integration test that writes real git says so, or is named with a reason. These do not:");
    }

    [Fact]
    public void RealGitRule_Always_FindsATestInABlockScopedNamespace()
    {
        using var folder = new TempFolder("kn-rules-");
        var root = folder.Path;
        var contract = Path.Combine(root, "src/tests/KnowledgeNetworkCode.Orchestration.TestSupport/Rules");
        var planted = Path.Combine(root, "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Planted");

        Directory.CreateDirectory(contract);
        Directory.CreateDirectory(planted);
        File.WriteAllText(Path.Combine(contract, "StepCommitsContract.cs"), "NewRepositoryAsync");
        File.WriteAllText(
            Path.Combine(planted, "BlockScopedTests.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Planted
            {
                public sealed class BlockScopedTests
                {
                    [Fact]
                    public async Task WritesRealGit()
                    {
                        await using var repository = await TempRepository.NewAsync();
                    }
                }
            }
            """);
        File.WriteAllText(
            Path.Combine(planted, "TwoSpaceTests.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Planted;

            public sealed class TwoSpaceTests
            {
              [Fact]
              public async Task WritesRealGit()
              {
                await using var repository = await TempRepository.NewAsync();
              }
            }
            """);

        RealGitOffences(root, []).Order().ShouldBe(
            new[]
            {
                "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Planted/BlockScopedTests.cs: WritesRealGit",
                "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Planted/TwoSpaceTests.cs: WritesRealGit",
            }.Order());
    }

    [Fact]
    public void RealGitRule_Always_FollowsAHelperInABaseClass()
    {
        using var folder = new TempFolder("kn-rules-");
        var root = folder.Path;
        var contract = Path.Combine(root, "src/tests/KnowledgeNetworkCode.Orchestration.TestSupport/Rules");
        var builders = Path.Combine(root, "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Support/Builders");
        var planted = Path.Combine(root, "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Planted");

        Directory.CreateDirectory(contract);
        Directory.CreateDirectory(builders);
        Directory.CreateDirectory(planted);
        File.WriteAllText(Path.Combine(contract, "StepCommitsContract.cs"), "NewRepositoryAsync");
        File.WriteAllText(
            Path.Combine(builders, "PlantedBase.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

            public abstract partial class PlantedBase
            {
                protected static Task<TempRepository> UsualRepositoryAsync() => TempRepository.NewAsync();
            }
            """);
        File.WriteAllText(
            Path.Combine(builders, "PlantedBase.StandIns.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Builders;

            public abstract partial class PlantedBase
            {
                protected static Task<TempRepository> StandInRepositoryAsync() => TempRepository.NewAsync();
            }
            """);
        File.WriteAllText(
            Path.Combine(planted, "DerivedTests.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Planted;

            public sealed class DerivedTests : PlantedBase
            {
                [Fact]
                public async Task WritesRealGitThroughUsual()
                {
                    await using var repository = await UsualRepositoryAsync();
                }

                [Fact]
                public async Task WritesRealGitThroughStandIn()
                {
                    await using var repository = await StandInRepositoryAsync();
                }
            }
            """);
        File.WriteAllText(
            Path.Combine(planted, "PrimaryDerivedTests.cs"),
            """
            namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Planted;

            public sealed class PrimaryDerivedTests(Dep dep) : PlantedBase
            {
                [Fact]
                public async Task WritesRealGitThroughTheBase()
                {
                    await using var repository = await UsualRepositoryAsync();
                }
            }
            """);

        RealGitOffences(root, []).Order().ShouldBe(
            new[]
            {
                "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Planted/DerivedTests.cs: WritesRealGitThroughStandIn",
                "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Planted/DerivedTests.cs: WritesRealGitThroughUsual",
                "src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests/Planted/PrimaryDerivedTests.cs: WritesRealGitThroughTheBase",
            }.Order());
    }
}
