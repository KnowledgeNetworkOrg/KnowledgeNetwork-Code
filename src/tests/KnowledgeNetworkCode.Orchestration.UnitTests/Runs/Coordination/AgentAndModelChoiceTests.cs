using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

/// <summary>Choosing the agent, model and effort a run starts with, and stamping it on its steps.</summary>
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

    [Fact]
    public void Available_KnownAgentSpelledInAnotherCase_ReturnsItsEntry()
    {
        var claude = Claude();

        AgentAndModelChoice.Available("CLAUDE", [claude]).ShouldBeSameAs(claude);
    }

    [Fact]
    public void Available_UnknownAgent_RefusedSayingTheListingCouldNotBeRead()
    {
        var refused = Should.Throw<ArgumentException>(
            () => AgentAndModelChoice.Available("codex", [Claude()]));

        refused.Message.ShouldBe(
            "Agent 'codex' is not available. This tool could not ask it for its models.");
        refused.ParamName.ShouldBeNull();
    }

    [Fact]
    public void Available_UnavailableAgent_RefusedWithTheListingsOwnReason()
    {
        var listed = new[]
        {
            Agent("opencode", available: false, reason: "'opencode models' printed no models."),
        };

        var refused = Should.Throw<ArgumentException>(
            () => AgentAndModelChoice.Available("opencode", listed));

        refused.Message.ShouldBe("Agent 'opencode' is not available. 'opencode models' printed no models.");
        refused.ParamName.ShouldBeNull();
    }

    [Fact]
    public void Chosen_NoModelAndNoEffort_TakesTheAgentsConfiguredDefaults()
    {
        AgentAndModelChoice.Chosen("claude", null, null, [Claude()])
            .ShouldBe(new AgentChoice("claude", "sonnet", "xhigh"));
    }

    [Fact]
    public void Chosen_ModelSpelledInAnotherCase_StoresTheAgentsSpelling()
    {
        AgentAndModelChoice.Chosen("claude", "OPUS", null, [Claude()]).Model.ShouldBe("opus");
    }

    [Fact]
    public void Chosen_EffortSpelledInAnotherCase_StoresTheAgentsSpelling()
    {
        AgentAndModelChoice.Chosen("claude", null, "HIGH", [Claude()]).Effort.ShouldBe("high");
    }

    [Fact]
    public void Chosen_ModelNotOffered_RefusedNamingTheModels()
    {
        var refused = Should.Throw<ArgumentException>(
            () => AgentAndModelChoice.Chosen("claude", "gpt-5", null, [Claude()]));

        refused.Message.ShouldBe(
            "Agent 'claude' does not offer the model 'gpt-5'. Its models: fable, opus, sonnet, haiku.");
        refused.ParamName.ShouldBeNull();
    }

    [Fact]
    public void Chosen_ModelNotOfferedByALongList_NamesEightAndCountsTheRest()
    {
        var many = Opencode(models: Enumerable.Range(1, 20).Select(number => $"provider/model-{number}").ToArray());

        var refused = Should.Throw<ArgumentException>(
            () => AgentAndModelChoice.Chosen("opencode", "provider/other", null, [many]));

        refused.Message.ShouldEndWith("provider/model-8 and 12 more.", Case.Sensitive);
        refused.Message.ShouldNotContain("provider/model-9", Case.Sensitive);
    }

    [Fact]
    public void Chosen_EffortNotOffered_RefusedNamingTheEfforts()
    {
        var refused = Should.Throw<ArgumentException>(
            () => AgentAndModelChoice.Chosen("claude", null, "ultra", [Claude()]));

        refused.Message.ShouldBe(
            "Agent 'claude' does not offer the effort 'ultra'. Its efforts: low, medium, high, xhigh, max.");
        refused.ParamName.ShouldBeNull();
    }

    [Fact]
    public void Chosen_EffortAskedOfAnAgentThatOffersNone_Refused()
    {
        var refused = Should.Throw<ArgumentException>(
            () => AgentAndModelChoice.Chosen("opencode", null, "high", [Opencode()]));

        refused.Message.ShouldBe("Agent 'opencode' does not offer an effort, so it cannot run at 'high'.");
        refused.ParamName.ShouldBeNull();
    }

    [Fact]
    public void SecondReviewer_ModelNeitherTheWriterNorTheReviewerHas_TakesIt()
    {
        var listed = new[]
        {
            Claude(models: ["sonnet", "opus"]),
            Opencode(defaultModel: "only", models: ["only"]),
        };

        var choice = AgentAndModelChoice.SecondReviewer(
            new AgentChoice("claude", "sonnet", "xhigh"),
            new AgentChoice("opencode", "only", null),
            listed);

        choice.ShouldBe(new AgentChoice("claude", "opus", "xhigh"));
    }

    [Fact]
    public void SecondReviewer_NoModelButTheReviewers_TakesAnotherOfTheWriters()
    {
        var listed = new[]
        {
            Claude(models: ["sonnet"]),
            Opencode(defaultModel: "only", models: ["only"]),
        };

        var choice = AgentAndModelChoice.SecondReviewer(
            new AgentChoice("claude", "sonnet", "xhigh"),
            new AgentChoice("opencode", "only", null),
            listed);

        choice.ShouldBe(new AgentChoice("claude", "sonnet", "xhigh"));
    }

    [Fact]
    public void SecondReviewer_TheWriterHasTheAgentsDefault_TakesItsFirstOtherModel()
    {
        var listed = new[]
        {
            Claude(defaultModel: "haiku", models: ["haiku"]),
            Opencode(defaultModel: "sonnet", models: ["sonnet", "other"]),
        };

        var choice = AgentAndModelChoice.SecondReviewer(
            new AgentChoice("claude", "haiku", "xhigh"),
            new AgentChoice("opencode", "sonnet", null),
            listed);

        choice.ShouldBe(new AgentChoice("opencode", "other", null));
    }

    [Fact]
    public void SecondReviewer_TheDefaultFitsButIsNotFirst_TakesTheDefaultAtTheConfiguredEffort()
    {
        var listed = new[]
        {
            Claude(defaultModel: "haiku", models: ["haiku", "sonnet", "opus"]),
            Opencode(defaultModel: "only", models: ["only"]),
        };

        var choice = AgentAndModelChoice.SecondReviewer(
            new AgentChoice("claude", "sonnet", "xhigh"),
            new AgentChoice("opencode", "only", null),
            listed);

        choice.ShouldBe(new AgentChoice("claude", "haiku", "xhigh"));
    }

    [Fact]
    public void SecondReviewer_UnavailableAgentListsAModel_SkipsIt()
    {
        var listed = new[]
        {
            Opencode(defaultModel: "big", models: ["big"]) with
            {
                Available = false,
                UnavailableReason = "Not signed in.",
            },
            Claude(models: ["sonnet", "opus"]),
        };

        var choice = AgentAndModelChoice.SecondReviewer(
            new AgentChoice("claude", "sonnet", "xhigh"),
            new AgentChoice("claude", "sonnet", "xhigh"),
            listed);

        choice.ShouldBe(new AgentChoice("claude", "opus", "xhigh"));
    }

    [Fact]
    public void SecondReviewer_NoOtherModelFits_FallsBackToTheReviewer()
    {
        var reviewing = new AgentChoice("claude", "sonnet", "xhigh");

        AgentAndModelChoice.SecondReviewer(
                new AgentChoice("claude", "sonnet", "xhigh"),
                reviewing,
                [Claude(models: ["sonnet"])])
            .ShouldBeSameAs(reviewing);
    }

    [Fact]
    public void Limited_ReviewWithALimit_TakesTheReviewRounds()
    {
        AgentAndModelChoice.Limited(Step(RunStepKind.Review) with { MaxFixes = 1 }, 7, 3, 3)
            .MaxFixes.ShouldBe(7);
    }

    [Fact]
    public void Limited_ReviewWithNoLimit_IsLeftAlone()
    {
        AgentAndModelChoice.Limited(Step(RunStepKind.Review), 7, 3, 3).MaxFixes.ShouldBeNull();
    }

    [Fact]
    public void Limited_Check_TakesTheCheckFixes()
    {
        AgentAndModelChoice.Limited(Step(RunStepKind.Check) with { MaxFixes = 1 }, 7, 4, 3)
            .MaxFixes.ShouldBe(4);
    }

    [Fact]
    public void Limited_Land_TakesTheConflictRounds()
    {
        AgentAndModelChoice.Limited(Step(RunStepKind.Land) with { MaxFixes = 1 }, 7, 4, 2)
            .MaxFixes.ShouldBe(2);
    }

    [Fact]
    public void Limited_AnotherKind_IsLeftAlone()
    {
        var edit = Step(RunStepKind.Edit) with { MaxFixes = 1 };

        AgentAndModelChoice.Limited(edit, 7, 4, 2).ShouldBe(edit);
    }

    [Fact]
    public void Stamped_AgentStepWithoutAModel_TakesTheWritingChoice()
    {
        var stamped = AgentAndModelChoice.Stamped(
            Step(RunStepKind.Edit), Writing(), Reviewing(), reviewer: null, Listed());

        (stamped.Agent, stamped.Model, stamped.Effort).ShouldBe(("claude", "sonnet", "xhigh"));
    }

    [Fact]
    public void Stamped_ReviewStep_TakesTheReviewingChoice()
    {
        var stamped = AgentAndModelChoice.Stamped(
            Step(RunStepKind.Review), Writing(), Reviewing(), reviewer: null, Listed());

        (stamped.Agent, stamped.Model, stamped.Effort).ShouldBe(("opencode", "opencode/big-pickle", null));
    }

    [Fact]
    public void Stamped_StepThatNamesItsOwnAgent_IsLeftAlone()
    {
        var step = Step(RunStepKind.Edit) with { Agent = "opencode", Model = "opus" };

        AgentAndModelChoice.Stamped(step, Writing(), Reviewing(), reviewer: null, Listed()).ShouldBe(step);
    }

    [Fact]
    public void Stamped_StepNamesOnlyAModel_KeepsItUnderTheChosenAgentInItsSpelling()
    {
        var stamped = AgentAndModelChoice.Stamped(
            Step(RunStepKind.Edit) with { Model = "OPUS" }, Writing(), Reviewing(), reviewer: null, Listed());

        (stamped.Agent, stamped.Model, stamped.Effort).ShouldBe(("claude", "opus", "xhigh"));
    }

    [Fact]
    public void Stamped_StepNamesOnlyAModelTheChosenAgentLacks_Refused()
    {
        var refused = Should.Throw<ArgumentException>(() => AgentAndModelChoice.Stamped(
            Step(RunStepKind.Edit) with { Model = "gpt-5" },
            new AgentChoice("opencode", "opencode/big-pickle", null),
            Reviewing(),
            reviewer: null,
            Listed()));

        refused.Message.ShouldBe(
            "Step 'Edit' names the model 'gpt-5' but no agent, so it would run under 'opencode', "
            + "which does not offer that model. Its models: opencode/big-pickle, anthropic/claude-sonnet-4-5.");
        refused.ParamName.ShouldBeNull();
    }

    [Fact]
    public void Stamped_ReviewNamesOnlyAModelTheDefaultReviewerLacks_ExplainsWhereTheReviewerCameFrom()
    {
        var refused = Should.Throw<ArgumentException>(() => AgentAndModelChoice.Stamped(
            Step(RunStepKind.Review) with { Model = "opus" },
            Writing(),
            Reviewing(),
            reviewer: null,
            Listed()));

        refused.Message.ShouldBe(
            "Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
            + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
            + "anthropic/claude-sonnet-4-5. No reviewer was chosen, so the review goes to the agent "
            + "that is not writing the change.");
    }

    [Fact]
    public void Stamped_ReviewNamesOnlyAModelTheNamedReviewerLacks_DoesNotExplainWhereItCameFrom()
    {
        var refused = Should.Throw<ArgumentException>(() => AgentAndModelChoice.Stamped(
            Step(RunStepKind.Review) with { Model = "opus" },
            Writing(),
            Reviewing(),
            reviewer: "opencode",
            Listed()));

        refused.Message.ShouldBe(
            "Step 'Review' names the model 'opus' but no agent, so it would run under the reviewer, "
            + "'opencode', which does not offer that model. Its models: opencode/big-pickle, "
            + "anthropic/claude-sonnet-4-5.");
    }

    [Fact]
    public void Stamped_ReviewFallsBackToTheWriter_RefusalNamesTheAgentThatCouldNotRun()
    {
        var listed = new[]
        {
            Claude(),
            Opencode() with
            {
                Available = false,
                UnavailableReason = "'opencode models' printed no models.",
            },
        };

        var refused = Should.Throw<ArgumentException>(() => AgentAndModelChoice.Stamped(
            Step(RunStepKind.Review) with { Model = "anthropic/claude-sonnet-4-5" },
            Writing(),
            Writing(),
            reviewer: null,
            listed));

        refused.Message.ShouldBe(
            "Step 'Review' names the model 'anthropic/claude-sonnet-4-5' but no agent, so it would run "
            + "under the reviewer, 'claude', which does not offer that model. Its models: fable, opus, "
            + "sonnet, haiku. No reviewer was chosen and no other agent is available, so the writing "
            + "agent reviews too. Agent 'opencode' is not available. 'opencode models' printed no models.");
        refused.ParamName.ShouldBeNull();
    }

    [Fact]
    public void Stamped_StepThatSetsItsOwnEffort_KeepsIt()
    {
        var stamped = AgentAndModelChoice.Stamped(
            Step(RunStepKind.Edit) with { Model = "opus", Effort = "max" },
            Writing(),
            Reviewing(),
            reviewer: null,
            Listed());

        stamped.Effort.ShouldBe("max");
    }

    [Theory]
    [InlineData(RunStepKind.Plan)]
    [InlineData(RunStepKind.Edit)]
    [InlineData(RunStepKind.Check)]
    public void WithCompactAt_WritingSteps_TakeTheWritingPoint(RunStepKind kind)
    {
        AgentAndModelChoice.WithCompactAt(RunStepOf(kind), 200_000, 400_000)
            .CompactAt.ShouldBe(200_000);
    }

    [Fact]
    public void WithCompactAt_Review_TakesTheReviewingPoint()
    {
        AgentAndModelChoice.WithCompactAt(RunStepOf(RunStepKind.Review), 200_000, 400_000)
            .CompactAt.ShouldBe(400_000);
    }

    [Theory]
    [InlineData(RunStepKind.Prepare)]
    [InlineData(RunStepKind.Land)]
    [InlineData(RunStepKind.Approve)]
    public void WithCompactAt_NonAgentStep_CarriesNoPoint(RunStepKind kind)
    {
        AgentAndModelChoice.WithCompactAt(RunStepOf(kind), 200_000, 400_000)
            .CompactAt.ShouldBeNull();
    }

    [Fact]
    public void WithCompactAt_StepThatNamesItsOwnAgent_StillTakesTheRolePoint()
    {
        // The point is the role's, not its agent's: a workflow step that names another agent still
        // runs under the choice this run made for the role.
        var step = RunStepOf(RunStepKind.Edit) with { Agent = "opencode" };

        AgentAndModelChoice.WithCompactAt(step, 200_000, 400_000).CompactAt.ShouldBe(200_000);
    }

    [Fact]
    public void WithCompactAt_NeitherPointChosen_LeavesTheHarnessSettingToDecide()
    {
        AgentAndModelChoice.WithCompactAt(RunStepOf(RunStepKind.Edit), null, null)
            .CompactAt.ShouldBeNull();
    }

    private static RunStep RunStepOf(RunStepKind kind) => new()
    {
        Id = 1,
        Name = kind.ToString(),
        Kind = kind,
        Performer = Workflow.PerformerOf(kind),
    };

    private static AgentChoice Writing() => new("claude", "sonnet", "xhigh");

    private static AgentChoice Reviewing() => new("opencode", "opencode/big-pickle", null);

    private static IReadOnlyList<AgentEntry> Listed() => [Claude(), Opencode()];

    private static WorkflowStep Step(RunStepKind kind) => new()
    {
        Kind = kind,
        Name = kind.ToString(),
        Performer = Workflow.PerformerOf(kind),
    };

    private static AgentEntry Claude(string defaultModel = "sonnet", string[]? models = null) => new()
    {
        Name = "claude",
        Available = true,
        Models = models ?? ["fable", "opus", "sonnet", "haiku"],
        DefaultModel = defaultModel,
        Efforts = ["low", "medium", "high", "xhigh", "max"],
        DefaultEffort = "xhigh",
    };

    private static AgentEntry Opencode(string defaultModel = "opencode/big-pickle", string[]? models = null) => new()
    {
        Name = "opencode",
        Available = true,
        Models = models ?? ["opencode/big-pickle", "anthropic/claude-sonnet-4-5"],
        DefaultModel = defaultModel,
        Efforts = [],
        DefaultEffort = "",
    };

    private static AgentEntry Agent(string name, bool available = true, string? reason = null) => new()
    {
        Name = name,
        Available = available,
        UnavailableReason = reason,
        Models = [],
        DefaultModel = "",
        Efforts = [],
        DefaultEffort = "",
    };
}
