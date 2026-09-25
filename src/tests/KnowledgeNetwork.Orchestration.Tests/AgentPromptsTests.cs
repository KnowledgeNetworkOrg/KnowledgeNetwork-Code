using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests;

/// <summary>
/// What a card turns into when an agent is asked to act on it.
/// </summary>
/// <remarks>
/// The brief is the piece that most decides whether results are any good, and the hardest to get
/// right before watching real runs. These tests therefore check the few things that would be
/// wrong under any wording — the card's own words reach the agent, each step asks for the one
/// thing it needs back, and the rules the run depends on are stated rather than discovered. The
/// mapping from a step's kind to its prompt is checked too, because the engine and its tests read
/// it from the same place.
/// <para>
/// The tools are denied at launch whatever the prompt says, and saying so anyway produces a
/// cleaner refusal than an agent finding out halfway through a plan it cannot carry out.
/// </para>
/// </remarks>
public sealed class AgentPromptsTests
{
    private static readonly TaskBrief Brief = new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        Title = "The agent steps",
        Body = "Make plan, edit, check and review real.",
        Comments =
        [
            new IssueComment("someone", DateTimeOffset.Parse("2026-09-07T10:00:00Z"), "Start the brief thin."),
        ],
    };

    [Fact]
    public void For_Plan_ReturnsPlanPrompt()
    {
        // One entry point, so the mapping from a step's kind to its prompt lives in one place and
        // the engine cannot send a prompt its own tests do not know about.
        Assert.Equal(
            AgentPrompts.Plan(Brief),
            AgentPrompts.For(RunStepKind.Plan, Brief, new AgentPrompts.PromptInput("")));
    }

    [Fact]
    public void For_Edit_ReturnsEditPrompt()
    {
        Assert.Equal(
            AgentPrompts.Edit(Brief, "the plan"),
            AgentPrompts.For(RunStepKind.Edit, Brief, new AgentPrompts.PromptInput("the plan")));
    }

    [Fact]
    public void For_EditAfterReview_ReturnsFixPrompt()
    {
        // An Edit directly after a Review answers it, so it is sent the fix prompt rather than the
        // ordinary one. What ran before decides; the step's name never does.
        Assert.Equal(
            AgentPrompts.Fix(Brief, "the plan", "the review"),
            AgentPrompts.For(
                RunStepKind.Edit,
                Brief,
                new AgentPrompts.PromptInput("the review", "the plan", AfterAgentStep: RunStepKind.Review)));
    }

    [Fact]
    public void For_EditAfterPlan_ReturnsEditPrompt()
    {
        Assert.Equal(
            AgentPrompts.Edit(Brief, "the plan"),
            AgentPrompts.For(
                RunStepKind.Edit,
                Brief,
                new AgentPrompts.PromptInput("the plan", "the plan", AfterAgentStep: RunStepKind.Plan)));
    }

    [Fact]
    public void For_EditAfterCheck_ReturnsFixAfterCheckPrompt()
    {
        // An Edit directly after a Check fixes what the check found (ADR-008 §3). The nearest agent
        // step decides, so a Review further back does not make it a fix of that review.
        Assert.Equal(
            AgentPrompts.FixAfterCheck(Brief, "the check"),
            AgentPrompts.For(
                RunStepKind.Edit,
                Brief,
                new AgentPrompts.PromptInput("the check", "the plan", AfterAgentStep: RunStepKind.Check)));
    }

    [Fact]
    public void For_EditWithNoAgentStepBefore_ReturnsEditPrompt()
    {
        Assert.Equal(
            AgentPrompts.Edit(Brief, ""),
            AgentPrompts.For(RunStepKind.Edit, Brief, new AgentPrompts.PromptInput("")));
    }

    [Fact]
    public void For_Check_ReturnsCheckPrompt()
    {
        Assert.Equal(
            AgentPrompts.Check(Brief, "the summary"),
            AgentPrompts.For(RunStepKind.Check, Brief, new AgentPrompts.PromptInput("the summary")));
    }

    [Fact]
    public void For_Review_ReturnsReviewPrompt()
    {
        Assert.Equal(
            AgentPrompts.Review(Brief, "the plan", "the previous", "the change"),
            AgentPrompts.For(
                RunStepKind.Review,
                Brief,
                new AgentPrompts.PromptInput("the previous", "the plan", "the change")));
    }

    [Fact]
    public void For_Prepare_Throws()
    {
        // Prepare is the tool's step, not the agent's. Asking for a prompt for it is a programming
        // error, not something to send anywhere.
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AgentPrompts.For(RunStepKind.Prepare, Brief, new AgentPrompts.PromptInput("")));
    }

    [Fact]
    public void Plan_Always_IncludesCardInItsOwnWords()
    {
        AssertCarriesCard(AgentPrompts.Plan(Brief));
    }

    [Fact]
    public void Edit_Always_IncludesCardInItsOwnWords()
    {
        AssertCarriesCard(AgentPrompts.Edit(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Check_Always_IncludesCardInItsOwnWords()
    {
        AssertCarriesCard(AgentPrompts.Check(Brief, "Did the thing."));
    }

    [Fact]
    public void Review_Always_IncludesCardInItsOwnWords()
    {
        AssertCarriesCard(AgentPrompts.Review(Brief, "A plan.", "A summary.", "A change."));
    }

    [Fact]
    public void Plan_Always_ForbidsGit()
    {
        Assert.Contains("Do not run git", AgentPrompts.Plan(Brief));
    }

    [Fact]
    public void Edit_Always_ForbidsGit()
    {
        Assert.Contains("Do not run git", AgentPrompts.Edit(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Check_Always_ForbidsGit()
    {
        Assert.Contains("Do not run git", AgentPrompts.Check(Brief, "Did the thing."));
    }

    [Fact]
    public void Review_Always_ForbidsGit()
    {
        Assert.Contains("Do not run git", AgentPrompts.Review(Brief, "A plan.", "A summary.", "A change."));
    }

    [Fact]
    public void Plan_Always_AsksForPlanAndForbidsEdits()
    {
        var prompt = AgentPrompts.Plan(Brief);

        Assert.Contains("produce a plan", prompt);
        Assert.Contains("Do NOT create, edit or delete any file", prompt);
    }

    [Fact]
    public void Review_Always_AsksForVerdictAndForbidsEdits()
    {
        // The three-pile reply is the whole review: one verdict and two lists. The reviewer reports
        // and never changes code, so it is told that before it starts rather than by being denied.
        var prompt = AgentPrompts.Review(Brief, "A plan.", "A summary.", "A change.");

        Assert.Contains("PASS, MINOR or REVISE on the first line", prompt);
        Assert.Contains("Must fix:", prompt);
        Assert.Contains("Optional:", prompt);
        Assert.Contains("Do NOT create, edit or delete any file", prompt);
    }

    [Fact]
    public void Review_Always_CarriesPlanPreviousAndChangeInOrder()
    {
        // The reviewer judges the change against the spec, so it is handed both, in a fixed order:
        // the card, the plan that restated it, what the step before said, and then the change.
        var prompt = AgentPrompts.Review(Brief, "the plan it made", "the previous words", "the change itself");

        var card = prompt.IndexOf("<card", StringComparison.Ordinal);
        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var previous = prompt.IndexOf("<previous-step>", StringComparison.Ordinal);
        var change = prompt.IndexOf("<change>", StringComparison.Ordinal);

        Assert.True(card >= 0 && plan >= 0 && previous >= 0 && change >= 0, "a block is missing");

        Assert.True(card < plan && plan < previous && previous < change, "the blocks are out of order");

        Assert.Contains("the plan it made", prompt);
        Assert.Contains("the previous words", prompt);
        Assert.Contains("the change itself", prompt);
    }

    [Fact]
    public void Review_ChangeOver60000_TruncatesWithTheReadTheFilesNote()
    {
        // The change is what is being judged, so it gets a far bigger allowance than anything else.
        // When it still does not fit, the reviewer is told where the rest is rather than left to
        // believe it has seen everything.
        var prompt = AgentPrompts.Review(Brief, "A plan.", "A summary.", new string('x', 70_000));

        Assert.Contains("(...truncated — read the changed files directly)", prompt);

        // The first 60,000 characters are kept whole; the sixty-thousand-and-first is not. Pinning
        // both sides is what says the cut is at 60,000 rather than at any other number.
        Assert.Contains(new string('x', 60_000), prompt);
        Assert.DoesNotContain(new string('x', 60_001), prompt);
    }

    [Fact]
    public void Plan_Always_AsksForAssumptions()
    {
        // The cheapest answer this project has to its own worst failure mode. The agent cannot ask
        // a question — the tool for it is switched off so an unattended run cannot hang — so it
        // guesses, and a guess nobody wrote down is only found by reading the diff.
        Assert.Contains("Assumptions:", AgentPrompts.Plan(Brief));
    }

    [Fact]
    public void Edit_Always_AsksForAssumptions()
    {
        // The same reason as for the plan: an agent that cannot ask guesses, and a guess nobody
        // wrote down is only found by reading the diff.
        Assert.Contains("Assumptions:", AgentPrompts.Edit(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Plan_Always_AsksForOutOfScopeAndVerifyBeforeAssumptions()
    {
        // The Edit step needs to know where to stop, and the Review step needs something concrete
        // to check against. Assumptions stays last because landing collects it from every step.
        var prompt = AgentPrompts.Plan(Brief);

        var outOfScope = prompt.IndexOf("\"Out of scope:\"", StringComparison.Ordinal);
        var verify = prompt.IndexOf("\"Verify:\"", StringComparison.Ordinal);
        var assumptions = prompt.IndexOf("\"Assumptions:\"", StringComparison.Ordinal);

        Assert.True(outOfScope >= 0, "the plan prompt asks for an Out of scope: line");
        Assert.True(verify >= 0, "the plan prompt asks for a Verify: line");
        Assert.True(outOfScope < assumptions && verify < assumptions,
            "Assumptions: is asked for after Out of scope: and Verify:");
    }

    [Fact]
    public void Edit_Always_IncludesPlanText()
    {
        Assert.Contains("1. Do the thing.", AgentPrompts.Edit(Brief, "1. Do the thing."));
    }

    [Fact]
    public void Fix_Always_CarriesPlanAndReviewAndTheAnswerRules()
    {
        // The second half of the writer/reviewer loop: the fix is handed the plan and the review,
        // and answers each Must fix finding by number. It is deliberately not handed the diff — the
        // findings name file and line, and the working copy is the change.
        var prompt = AgentPrompts.Fix(
            Brief,
            "1. Buffer the reads.",
            "REVISE\n\nMust fix:\n1. src/Reader.cs:2 does not buffer.");

        AssertCarriesCard(prompt);

        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var review = prompt.IndexOf("<review>", StringComparison.Ordinal);

        Assert.True(plan >= 0 && review >= 0, "a block is missing");
        Assert.True(plan < review, "the review block comes after the plan");

        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("src/Reader.cs:2 does not buffer.", prompt);
        Assert.Contains("Fix every finding under \"Must fix\"", prompt);
        Assert.Contains("Nothing to fix.", prompt);
        Assert.Contains("Assumptions:", prompt);
        Assert.Contains("Do not run git", prompt);
    }

    [Fact]
    public void FixAfterCheck_Always_CarriesTheCheckReplyAndTheScopeRule()
    {
        // The fix is told what the check found: its reply carries the failing line and the
        // commands it ran. This fix is not reviewed, so the prompt keeps it to what failed.
        var prompt = AgentPrompts.FixAfterCheck(
            Brief,
            "FAIL\nReaderTests.Buffers fails: expected 2 reads, got 1.\ndotnet test src/Reader.Tests");

        AssertCarriesCard(prompt);

        Assert.Contains("<check>", prompt);
        Assert.Contains("ReaderTests.Buffers fails: expected 2 reads, got 1.", prompt);
        Assert.Contains("dotnet test src/Reader.Tests", prompt);
        Assert.Contains("Fix what the build or the tests found, and nothing else.", prompt);
        Assert.DoesNotContain("<plan>", prompt);
        Assert.Contains("Assumptions:", prompt);
        Assert.Contains("Do not run git", prompt);
    }

    [Fact]
    public void Review_WithAnEarlierReview_CarriesThePreviousReviewBlock()
    {
        // A repeat review judges the change as it now stands, so the review before it is context
        // for what is still open rather than a verdict to repeat.
        var prompt = AgentPrompts.Review(
            Brief, "the plan", "the fixing step's reply", "the change", "REVISE\n\nMust fix:\n1. Not buffered.");

        Assert.Contains("<previous-review>", prompt);
        Assert.Contains("Not buffered.", prompt);
        Assert.Contains("treat its findings as already raised", prompt);

        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var earlier = prompt.IndexOf("<previous-review>", StringComparison.Ordinal);
        var previous = prompt.IndexOf("<previous-step>", StringComparison.Ordinal);

        Assert.True(
            plan < earlier && earlier < previous,
            "the earlier review sits between the plan and the previous step");
    }

    [Fact]
    public void Review_WithoutAnEarlierReview_OmitsThePreviousReviewBlock()
    {
        // The run's first review has nothing earlier to restate, and is not handed empty tags to
        // interpret. The rule is still stated, because the prompt is not conditional.
        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change");

        Assert.DoesNotContain("<previous-review>", prompt);
        Assert.Contains("If there is no earlier review, this sentence does not apply.", prompt);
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
    public void Plan_CardHasNoBody_SaysNoDescription()
    {
        // A blank card would otherwise reach the agent as an empty tag, and it would guess.
        var thin = new TaskBrief { Repository = "someone/some-repo", Title = "Something with no body" };
        var prompt = AgentPrompts.Plan(thin);

        Assert.Contains("Something with no body", prompt);
        Assert.Contains("no description", prompt);
    }

    [Fact]
    public void Plan_BodyOver20k_TruncatesUnder30k()
    {
        // Cut down rather than sent whole, so one huge card cannot crowd out the prompt.
        var huge = Brief with { Body = new string('x', 60_000) };

        Assert.Contains("truncated", AgentPrompts.Plan(huge));
        Assert.True(AgentPrompts.Plan(huge).Length < 30_000);
    }

    /// <summary>The card reaches the agent in the card's own words, comments included.</summary>
    private static void AssertCarriesCard(string prompt)
    {
        Assert.Contains("someone/some-repo", prompt);
        Assert.Contains("Make plan, edit, check and review real.", prompt);
        Assert.Contains("Start the brief thin.", prompt);
    }
}
