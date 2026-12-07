using KnowledgeNetworkCode.Orchestration.Profiles;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Profiles;

public sealed class HowARunGoesTests
{
    private static readonly string[] Known = ["claude", "opencode"];

    [Theory]
    [InlineData("""{ "ReviewRounds": 0 }""", "ReviewRounds must be a whole number of 1 or more.")]
    [InlineData("""{ "CheckFixes": 0 }""", "CheckFixes must be a whole number of 1 or more.")]
    [InlineData("""{ "ConflictRounds": 0 }""", "ConflictRounds must be a whole number of 1 or more.")]
    [InlineData("""{ "Level": "Sometimes" }""", "The review level 'Sometimes' in Level is not a level this tool knows. Known levels: Exhaustive, Strict, Balanced, Lenient, Minimal.")]
    [InlineData("""{ "Writer": { "Agent": "codex" } }""", "The agent 'codex' in Writer is not an agent this tool has. Known agents: claude, opencode.")]
    [InlineData("""{ "Reviewer": { "Agent": "codex" } }""", "The agent 'codex' in Reviewer is not an agent this tool has. Known agents: claude, opencode.")]
    [InlineData("""{ "SecondReviewer": { "Agent": "codex" } }""", "The agent 'codex' in SecondReviewer is not an agent this tool has. Known agents: claude, opencode.")]
    [InlineData("""{ "Writer": { "Agent": "off" } }""", "Only the judge may be off, so Writer cannot be 'off'.")]
    [InlineData("""{ "Reviewer": { "Agent": "off" } }""", "Only the judge may be off, so Reviewer cannot be 'off'.")]
    [InlineData("""{ "SecondReviewer": { "Agent": "off" } }""", "Only the judge may be off, so SecondReviewer cannot be 'off'.")]
    [InlineData("""{ "ReviewRounds": "five" }""", "ReviewRounds must be a whole number.")]
    [InlineData("""{ "Writer": "claude" }""", "Writer must be an object.")]
    public void Check_ABadValue_RefusesIt(string json, string sentence)
    {
        var (value, _) = HowARunGoes.Parse(json);

        var refused = Should.Throw<ArgumentException>(() => value.Check(Known));

        refused.Message.ShouldBe(sentence);
    }

    [Fact]
    public void Check_AJudgeOff_AcceptsIt()
    {
        var (value, _) = HowARunGoes.Parse("""{ "Judge": { "Agent": "off" } }""");

        Should.NotThrow(() => value.Check(Known));
    }

    [Fact]
    public void Check_AJudgeAgentThisToolDoesNotHave_AcceptsIt()
    {
        var (value, _) = HowARunGoes.Parse("""{ "Judge": { "Agent": "no-such-agent" } }""");

        Should.NotThrow(() => value.Check(Known));
    }

    [Fact]
    public void Check_AnEmptyRecord_AcceptsIt()
    {
        Should.NotThrow(() => new HowARunGoes().Check(Known));
    }

    [Fact]
    public void Parse_KeysOfDifferentCase_ReadsThem()
    {
        var (value, unread) = HowARunGoes.Parse(
            """{ "WRITER": { "AGENT": "claude", "MODEL": "sonnet" }, "level": "Strict" }""");

        value.Writer!.Agent.ShouldBe("claude");
        value.Writer.Model.ShouldBe("sonnet");
        value.Level.ShouldBe("Strict");
        unread.ShouldBeEmpty();
    }

    [Fact]
    public void Parse_ARoleWithAnEffort_ReadsIt()
    {
        var (value, unread) = HowARunGoes.Parse(
            """{ "Writer": { "Agent": "claude", "Model": "opus", "Effort": "high" } }""");

        value.Writer.ShouldBe(new RolePick { Agent = "claude", Model = "opus", Effort = "high" });
        unread.ShouldBeEmpty();
    }

    [Fact]
    public void Parse_AnUnknownKey_HandsItBack()
    {
        var (_, unread) = HowARunGoes.Parse("""{ "Writer": { "Agent": "claude", "Flags": "x" }, "Future": 1 }""");

        unread.ShouldBe(["Writer.Flags", "Future"], ignoreOrder: true);
    }

    [Fact]
    public void Parse_NotAnObject_ReportsTheShape()
    {
        var (value, _) = HowARunGoes.Parse("""["claude"]""");

        value.ShapeProblem.ShouldNotBeNull();
        Should.Throw<ArgumentException>(() => value.Check(Known)).Message.ShouldBe("It is not a JSON object.");
    }

    [Fact]
    public void ShippedDefault_Always_HoldsTheOldBehaviour()
    {
        HowARunGoes.ShippedDefault.Writer!.Agent.ShouldBe("claude");
        HowARunGoes.ShippedDefault.Judge!.Agent.ShouldBe("opencode");
        HowARunGoes.ShippedDefault.Judge.Model.ShouldBe("opencode-go/deepseek-v4.1-flash");
        HowARunGoes.ShippedDefault.Reviewer.ShouldBeNull();
        HowARunGoes.ShippedDefault.SecondReviewer.ShouldBeNull();
        HowARunGoes.ShippedDefault.Level.ShouldBe("Balanced");
        HowARunGoes.ShippedDefault.ReviewRounds.ShouldBe(5);
        HowARunGoes.ShippedDefault.CheckFixes.ShouldBe(3);
        HowARunGoes.ShippedDefault.ConflictRounds.ShouldBe(3);
    }
}
