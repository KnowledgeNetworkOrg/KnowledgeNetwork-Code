using KnowledgeNetwork.Orchestration.Agents;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What a card turns into when an agent is asked to act on it.
/// </summary>
/// <remarks>
/// The brief is the piece that most decides whether results are any good, and the hardest to get
/// right before watching real runs. These tests therefore check the few things that would be
/// wrong under any wording — the card's own words reach the agent, each step asks for the one
/// thing it needs back, and the rules the run depends on are stated rather than discovered.
/// </remarks>
public sealed class AgentPromptsTests
{
    private static readonly TaskBrief Brief = new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        Title = "The agent steps",
        Body = "Make understand, change and check real.",
        Comments =
        [
            new IssueComment("someone", DateTimeOffset.Parse("2026-09-07T10:00:00Z"), "Start the brief thin."),
        ],
    };

    [Fact]
    public void Understand_Always_IncludesCardInItsOwnWords()
    {
        AssertCarriesCard(AgentPrompts.Understand(Brief));
    }

    [Fact]
    public void Change_Always_IncludesCardInItsOwnWords()
    {
        AssertCarriesCard(AgentPrompts.Change(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Check_Always_IncludesCardInItsOwnWords()
    {
        AssertCarriesCard(AgentPrompts.Check(Brief, "Did the thing."));
    }

    [Fact]
    public void Understand_Always_ForbidsGit()
    {
        // The tools are denied at launch whatever the prompt says. Saying so anyway produces a
        // cleaner refusal than an agent finding out halfway through a plan it cannot carry out.
        Assert.Contains("Do not run git", AgentPrompts.Understand(Brief));
    }

    [Fact]
    public void Change_Always_ForbidsGit()
    {
        // The tools are denied at launch whatever the prompt says. Saying so anyway produces a
        // cleaner refusal than an agent finding out halfway through a plan it cannot carry out.
        Assert.Contains("Do not run git", AgentPrompts.Change(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Check_Always_ForbidsGit()
    {
        // The tools are denied at launch whatever the prompt says. Saying so anyway produces a
        // cleaner refusal than an agent finding out halfway through a plan it cannot carry out.
        Assert.Contains("Do not run git", AgentPrompts.Check(Brief, "Did the thing."));
    }

    [Fact]
    public void Understand_Always_AsksForPlanAndForbidsEdits()
    {
        var prompt = AgentPrompts.Understand(Brief);

        Assert.Contains("produce a plan", prompt);
        Assert.Contains("Do NOT create, edit or delete any file", prompt);
    }

    [Fact]
    public void Understand_Always_AsksForAssumptions()
    {
        // The cheapest answer this project has to its own worst failure mode. The agent cannot ask
        // a question — the tool for it is switched off so an unattended run cannot hang — so it
        // guesses, and a guess nobody wrote down is only found by reading the diff.
        Assert.Contains("Assumptions:", AgentPrompts.Understand(Brief));
    }

    [Fact]
    public void Change_Always_AsksForAssumptions()
    {
        // The same reason as for the plan: an agent that cannot ask guesses, and a guess nobody
        // wrote down is only found by reading the diff.
        Assert.Contains("Assumptions:", AgentPrompts.Change(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Understand_Always_AsksForOutOfScopeAndVerifyBeforeAssumptions()
    {
        // The Edit step needs to know where to stop, and the Review step needs something concrete
        // to check against. Assumptions stays last because landing collects it from every step.
        var prompt = AgentPrompts.Understand(Brief);

        var outOfScope = prompt.IndexOf("\"Out of scope:\"", StringComparison.Ordinal);
        var verify = prompt.IndexOf("\"Verify:\"", StringComparison.Ordinal);
        var assumptions = prompt.IndexOf("\"Assumptions:\"", StringComparison.Ordinal);

        Assert.True(outOfScope >= 0, "the plan prompt asks for an Out of scope: line");
        Assert.True(verify >= 0, "the plan prompt asks for a Verify: line");
        Assert.True(outOfScope < assumptions && verify < assumptions,
            "Assumptions: is asked for after Out of scope: and Verify:");
    }

    [Fact]
    public void Change_Always_IncludesPlanText()
    {
        Assert.Contains("1. Do the thing.", AgentPrompts.Change(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Check_Always_AsksForPassOrFailAndWhereToLook()
    {
        // This is the project's answer to an open question in ADR-001: what "check" runs in a
        // repository that does not say. The repository is asked, rather than a build command
        // being configured somewhere that would then be wrong for every other repository.
        var prompt = AgentPrompts.Check(Brief, "Added a reader.");

        Assert.Contains("PASS or FAIL on the first line", prompt);
        Assert.Contains("README or CONTRIBUTING", prompt);
        Assert.Contains("Added a reader.", prompt);
    }

    [Fact]
    public void Understand_CardHasNoBody_SaysNoDescription()
    {
        // A blank card would otherwise reach the agent as an empty tag, and it would guess.
        var thin = new TaskBrief { Repository = "someone/some-repo", Title = "Something with no body" };
        var prompt = AgentPrompts.Understand(thin);

        Assert.Contains("Something with no body", prompt);
        Assert.Contains("no description", prompt);
    }

    [Fact]
    public void Understand_BodyOver20k_TruncatesUnder30k()
    {
        // Cut down rather than sent whole, so one huge card cannot crowd out the prompt.
        var huge = Brief with { Body = new string('x', 60_000) };

        Assert.Contains("truncated", AgentPrompts.Understand(huge));
        Assert.True(AgentPrompts.Understand(huge).Length < 30_000);
    }

    /// <summary>The card reaches the agent in the card's own words, comments included.</summary>
    private static void AssertCarriesCard(string prompt)
    {
        Assert.Contains("someone/some-repo", prompt);
        Assert.Contains("Make understand, change and check real.", prompt);
        Assert.Contains("Start the brief thin.", prompt);
    }
}
