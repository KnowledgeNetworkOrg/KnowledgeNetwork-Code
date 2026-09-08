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
public sealed class TaskBriefTests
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
    public void Every_step_is_told_the_card_in_the_cards_own_words()
    {
        foreach (var prompt in AllThree())
        {
            Assert.Contains("someone/some-repo", prompt);
            Assert.Contains("Make understand, change and check real.", prompt);
            Assert.Contains("Start the brief thin.", prompt);
        }
    }

    [Fact]
    public void Every_step_is_told_what_it_may_not_do_rather_than_discovering_it()
    {
        // The tools are denied at launch whatever the prompt says. Saying so anyway produces a
        // cleaner refusal than an agent finding out halfway through a plan it cannot carry out.
        foreach (var prompt in AllThree())
        {
            Assert.Contains("Do not run git", prompt);
        }
    }

    [Fact]
    public void Understanding_is_asked_for_a_plan_and_forbidden_from_editing()
    {
        var prompt = AgentPrompts.Understand(Brief);

        Assert.Contains("produce a plan", prompt);
        Assert.Contains("Do NOT create, edit or delete any file", prompt);
    }

    [Fact]
    public void The_first_two_steps_are_asked_to_write_down_what_they_assumed()
    {
        // The cheapest answer this project has to its own worst failure mode. The agent cannot ask
        // a question — the tool for it is switched off so an unattended run cannot hang — so it
        // guesses, and a guess nobody wrote down is only found by reading the diff.
        Assert.Contains("Assumptions:", AgentPrompts.Understand(Brief));
        Assert.Contains("Assumptions:", AgentPrompts.Change(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Changing_is_handed_the_plan_that_was_produced()
    {
        Assert.Contains("1. Do the thing.", AgentPrompts.Change(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Checking_asks_for_one_word_back_and_says_where_to_look_for_the_build()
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
    public void A_card_with_no_description_says_so_rather_than_handing_over_a_blank()
    {
        var thin = new TaskBrief { Repository = "someone/some-repo", Title = "Something with no body" };
        var prompt = AgentPrompts.Understand(thin);

        Assert.Contains("Something with no body", prompt);
        Assert.Contains("no description", prompt);
    }

    [Fact]
    public void A_gigantic_card_is_cut_down_rather_than_sent_whole()
    {
        var huge = Brief with { Body = new string('x', 60_000) };

        Assert.Contains("truncated", AgentPrompts.Understand(huge));
        Assert.True(AgentPrompts.Understand(huge).Length < 30_000);
    }

    private static IEnumerable<string> AllThree() =>
    [
        AgentPrompts.Understand(Brief),
        AgentPrompts.Change(Brief, "1. Do the thing."),
        AgentPrompts.Check(Brief, "Did the thing."),
    ];
}
