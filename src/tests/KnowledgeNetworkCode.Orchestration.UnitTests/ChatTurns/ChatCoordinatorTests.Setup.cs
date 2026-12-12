using KnowledgeNetworkCode.Orchestration.ChatTurns;
using KnowledgeNetworkCode.Orchestration.Settings;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.ChatTurns;

public sealed partial class ChatCoordinatorTests
{
    [Fact]
    public void Setup_NothingSet_SaysNoAgentIsChosen()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions());

        var setup = built.Coordinator.Setup();

        setup.Agent.ShouldBeNull();
        setup.Model.ShouldBeNull();
        setup.CannotStart.ShouldNotBeNull();
        setup.CannotStart.Kind.ShouldBe(ChatRefusalKind.NoAgent);
        setup.CannotStart.Sentence.ShouldBe("No agent is chosen for chat yet. Choose one in settings.");
    }

    [Fact]
    public void Setup_AgentSetModelBlank_SaysNoAgentIsChosen()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions { Agent = "claude", Model = "  " });

        var setup = built.Coordinator.Setup();

        setup.Agent.ShouldBeNull();
        setup.Model.ShouldBeNull();
        setup.CannotStart!.Kind.ShouldBe(ChatRefusalKind.NoAgent);
    }

    [Fact]
    public void Setup_BothSet_ReturnsThemAndSeesALaterChange()
    {
        using var built = new ChatCoordinatorBuilder();

        built.Options.Set(new ChatOptions { Agent = " claude ", Model = " test-model " });

        var first = built.Coordinator.Setup();

        first.Agent.ShouldBe("claude");
        first.Model.ShouldBe("test-model");
        first.CannotStart.ShouldBeNull();

        built.Options.Set(new ChatOptions { Agent = "opencode", Model = "another-model" });

        var second = built.Coordinator.Setup();

        second.Agent.ShouldBe("opencode");
        second.Model.ShouldBe("another-model");
        second.CannotStart.ShouldBeNull();
    }
}
