using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Coordination;

public sealed class RunValuesTests
{
    private const string PersonalFile = "C:/one/.kncode/settings.local.json";

    public static TheoryData<
        string, HowARunGoes?, string?, string?, string?,
        ValueSource, string, string?, string?> Roles => new()
    {
        {
            "Writer",
            new HowARunGoes { Writer = new RolePick { Agent = "claude", Model = "opus" } },
            "claude", "sonnet", "high",
            ValueSource.RunChoices, "claude", "sonnet", "high"
        },
        {
            "Writer",
            new HowARunGoes { Writer = new RolePick { Agent = "opencode" } },
            null, null, null,
            ValueSource.Profile, "opencode", null, null
        },
        {
            "Writer",
            HowARunGoes.Parse("""{ "Writer": { "Model": "opus" } }""").Value,
            null, null, null,
            ValueSource.ShippedProfile, "claude", null, null
        },
        {
            "Reviewer",
            new HowARunGoes(),
            null, null, null,
            ValueSource.Automatic, "", null, null
        },
        {
            "Reviewer",
            new HowARunGoes { Reviewer = new RolePick { Agent = "opencode", Model = "big-pickle" } },
            null, null, null,
            ValueSource.Profile, "opencode", "big-pickle", null
        },
        {
            "SecondReviewer",
            new HowARunGoes
            {
                Reviewer = new RolePick { Agent = "opencode", Model = "big-pickle" },
                SecondReviewer = new RolePick { Agent = "opencode", Model = "big-pickle" },
            },
            null, null, null,
            ValueSource.Profile, "opencode", "big-pickle", null
        },
        {
            "Judge",
            new HowARunGoes { Judge = new RolePick { Agent = "claude", Model = "opus" } },
            null, null, null,
            ValueSource.Profile, "claude", "opus", null
        },
        {
            "Judge",
            new HowARunGoes { Judge = new RolePick { Agent = "off" } },
            null, null, null,
            ValueSource.Profile, "off", null, null
        },
    };

    public static TheoryData<string?, string?, string, ValueSource> Levels => new()
    {
        { "Lenient", "Minimal", "Minimal", ValueSource.RunChoices },
        { "Lenient", null, "Lenient", ValueSource.Profile },
        { null, null, "Balanced", ValueSource.ShippedProfile },
    };

    public static TheoryData<string, int?, int, ValueSource> Limits => new()
    {
        { "ReviewRounds", 7, 7, ValueSource.Profile },
        { "CheckFixes", 2, 2, ValueSource.Profile },
        { "ConflictRounds", null, 3, ValueSource.ShippedProfile },
    };

    public static TheoryData<ValueSource, string> SourceWords => new()
    {
        { ValueSource.RunChoices, " (chosen for this run)" },
        { ValueSource.Override, " (from your own setting)" },
        { ValueSource.OwnProfile, " (from your own profile 'team')" },
        { ValueSource.Profile, " (from the profile 'team' in owner/home at abc1234)" },
        { ValueSource.ShippedProfile, " (from the tool's default profile)" },
        { ValueSource.Automatic, "" },
    };

    [Theory]
    [MemberData(nameof(Roles))]
    public void Role_EachSourceThatSetsIt_WinsInOrder(
        string role,
        HowARunGoes? profile,
        string? agent,
        string? model,
        string? effort,
        ValueSource source,
        string expectedAgent,
        string? expectedModel,
        string? expectedEffort)
    {
        var resolved = Values(profile).Role(role, agent, model, effort);

        resolved.Source.ShouldBe(source);
        resolved.Pick.ShouldBe(new AgentPick
        {
            Agent = expectedAgent,
            Model = expectedModel,
            Effort = expectedEffort,
        });
    }

    [Theory]
    [MemberData(nameof(Levels))]
    public void Level_EachSourceThatSetsIt_WinsInOrder(
        string? profile, string? named, string expected, ValueSource source)
    {
        var values = Values(new HowARunGoes { Level = profile });

        values.Level(named).ShouldBe(new ResolvedValue<string>(expected, source));
    }

    [Theory]
    [MemberData(nameof(Limits))]
    public void Limit_EachSourceThatSetsIt_WinsInOrder(
        string key, int? profile, int expected, ValueSource source)
    {
        var values = Values(profile is null ? new HowARunGoes() : LimitOf(key, profile.Value));

        values.Limit(key).ShouldBe(new ResolvedValue<int>(expected, source));
    }

    [Theory]
    [MemberData(nameof(SourceWords))]
    public void SourceWords_EachSource_NamesWhereItCameFrom(ValueSource source, string expected) =>
        Values().SourceWords(source).ShouldBe(expected);

    [Fact]
    public void Level_RunChoicesSendOnlyTheLevel_TheRolesStayWithTheProfile()
    {
        var values = Values(
            new HowARunGoes { Writer = new RolePick { Agent = "claude" }, Level = "Strict" });

        values.Level("Minimal").ShouldBe(new ResolvedValue<string>("Minimal", ValueSource.RunChoices));
        values.Role("Writer", null, null, null).Source.ShouldBe(ValueSource.Profile);
    }

    [Fact]
    public void Role_ProfileWithNoRepository_IsRecordedAsTheShippedProfile()
    {
        var values = Values(
            profile: new HowARunGoes
            {
                Writer = new RolePick { Agent = "claude" },
                Level = "Strict",
                ReviewRounds = 4,
            },
            repository: null);

        var writer = values.Role("Writer", null, null, null);

        writer.Source.ShouldBe(ValueSource.ShippedProfile);
        values.Level(null).Source.ShouldBe(ValueSource.ShippedProfile);
        values.Limit("ReviewRounds").Source.ShouldBe(ValueSource.ShippedProfile);
        values.SourceWords(writer.Source).ShouldBe(" (from the tool's default profile)");
    }

    [Fact]
    public void Role_OwnProfileSetsTheWriter_RecordsOwnProfile()
    {
        var values = Values(
            new HowARunGoes
            {
                Writer = new RolePick { Agent = "opencode", Model = "big-pickle" },
                Level = "Strict",
                ReviewRounds = 4,
            },
            repository: null,
            own: true);

        var writer = values.Role("Writer", null, null, null);

        writer.Source.ShouldBe(ValueSource.OwnProfile);
        writer.Pick.Agent.ShouldBe("opencode");
        values.Level(null).ShouldBe(new ResolvedValue<string>("Strict", ValueSource.OwnProfile));
        values.Limit("ReviewRounds").ShouldBe(new ResolvedValue<int>(4, ValueSource.OwnProfile));
        values.SourceWords(writer.Source).ShouldBe(" (from your own profile 'team')");
    }

    [Fact]
    public void Limit_OwnProfileLeavesItOut_UsesTheShippedProfile()
    {
        var values = Values(
            new HowARunGoes { Writer = new RolePick { Agent = "opencode" } },
            repository: null,
            own: true);

        values.Limit("CheckFixes").ShouldBe(
            new ResolvedValue<int>(HowARunGoes.ShippedDefault.CheckFixes!.Value, ValueSource.ShippedProfile));
        values.Level(null).Source.ShouldBe(ValueSource.ShippedProfile);
    }

    [Fact]
    public async Task ForPanelAsync_NoReviewerNamed_PicksTheOtherAgentAndAThirdModel()
    {
        var models = Substitute.For<IAgentModels>();
        models.ListAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AgentEntry>>(
        [
            new AgentEntry
            {
                Name = "claude",
                Available = true,
                Models = ["sonnet", "opus"],
                DefaultModel = "sonnet",
                Efforts = ["high"],
                DefaultEffort = "high",
            },
            new AgentEntry
            {
                Name = "opencode",
                Available = true,
                Models = ["big-pickle"],
                DefaultModel = "big-pickle",
                Efforts = [],
                DefaultEffort = "",
            },
        ]));

        var found = new HowARunGoesFound(
            new FoundProfile(
                new ProfileUsed
                {
                    Name = "team",
                    Repository = "owner/home",
                    Commit = "abc1234",
                    AskedFor = "team",
                },
                new HowARunGoes { Writer = new RolePick { Agent = "claude", Model = "sonnet" } },
                []),
            null,
            null,
            PersonalFile);

        var panel = await RunValues.ForPanelAsync(found, models);

        panel.Reviewer.ShouldBe(new PanelRole("opencode", "big-pickle", null, ValueSource.Automatic));
        panel.SecondReviewer.ShouldBe(new PanelRole("claude", "opus", "high", ValueSource.Automatic));
    }

    private static HowARunGoes LimitOf(string key, int value) => key switch
    {
        "ReviewRounds" => new HowARunGoes { ReviewRounds = value },
        "CheckFixes" => new HowARunGoes { CheckFixes = value },
        "ConflictRounds" => new HowARunGoes { ConflictRounds = value },
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "No such loop limit."),
    };

    private static RunValues Values(
        HowARunGoes? profile = null,
        string? repository = "owner/home",
        bool own = false) =>
        new(
            new FoundProfile(
                new ProfileUsed
                {
                    Name = "team",
                    Repository = repository,
                    Commit = repository is null ? null : "abc1234",
                    AskedFor = "team",
                    IsOwn = own,
                },
                profile ?? HowARunGoes.ShippedDefault,
                []));
}
