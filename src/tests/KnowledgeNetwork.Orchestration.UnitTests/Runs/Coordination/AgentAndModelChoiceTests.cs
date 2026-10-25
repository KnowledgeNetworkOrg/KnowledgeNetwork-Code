using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Runs.Coordination;

/// <summary>Who reviews when no reviewer was named.</summary>
public sealed class AgentAndModelChoiceTests
{
    public static TheoryData<string, IReadOnlyList<AgentEntry>, string> Listings => new()
    {
        { "claude", [Agent("claude"), Agent("opencode")], "opencode" },
        { "claude", [Agent("claude"), Agent("opencode", available: false)], "claude" },
        { "claude", [Agent("claude")], "claude" },
        { "Claude", [Agent("claude"), Agent("opencode")], "opencode" },
    };

    [Theory]
    [MemberData(nameof(Listings))]
    public void OtherThan_EachListing_NamesTheReviewingAgent(
        string agent, IReadOnlyList<AgentEntry> listed, string expected)
    {
        AgentAndModelChoice.OtherThan(agent, listed).ShouldBe(expected);
    }

    private static AgentEntry Agent(string name, bool available = true) => new()
    {
        Name = name,
        Available = available,
        Models = [],
        DefaultModel = "",
        Efforts = [],
        DefaultEffort = "",
    };
}
