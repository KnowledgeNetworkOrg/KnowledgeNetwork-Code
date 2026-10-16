using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Agents;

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
        // A Check is handed the plan as well as the change's summary, so it can run the plan's own
        // proof rather than only the build and the suite (#219).
        Assert.Equal(
            AgentPrompts.Check(Brief, "the plan", "the summary"),
            AgentPrompts.For(
                RunStepKind.Check,
                Brief,
                new AgentPrompts.PromptInput("the summary", "the plan")));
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
    public void For_PlanWithAnAnswer_ReturnsPlanPromptWithIt()
    {
        // The answer reaches every later agent step (ADR-008 §4), so each kind's entry passes it on.
        Assert.Equal(
            AgentPrompts.Plan(Brief, "the answer"),
            AgentPrompts.For(RunStepKind.Plan, Brief, new AgentPrompts.PromptInput("", Answer: "the answer")));
    }

    [Fact]
    public void For_EditWithAnAnswer_ReturnsEditPromptWithIt()
    {
        Assert.Equal(
            AgentPrompts.Edit(Brief, "the plan", "the answer"),
            AgentPrompts.For(
                RunStepKind.Edit, Brief, new AgentPrompts.PromptInput("the plan", Answer: "the answer")));
    }

    [Fact]
    public void For_EditAfterReviewWithAnAnswer_ReturnsFixPromptWithIt()
    {
        // A decision in the review loop sits between a Review and its Fix, and the Fix still answers
        // the review: the gate is a person's step, so the nearest agent step is still the Review.
        Assert.Equal(
            AgentPrompts.Fix(Brief, "the plan", "the review", "the answer"),
            AgentPrompts.For(
                RunStepKind.Edit,
                Brief,
                new AgentPrompts.PromptInput(
                    "the review", "the plan", AfterAgentStep: RunStepKind.Review, Answer: "the answer")));
    }

    [Fact]
    public void For_EditAfterCheckWithAnAnswer_ReturnsFixAfterCheckPromptWithIt()
    {
        Assert.Equal(
            AgentPrompts.FixAfterCheck(Brief, "the check", "the answer"),
            AgentPrompts.For(
                RunStepKind.Edit,
                Brief,
                new AgentPrompts.PromptInput("the check", AfterAgentStep: RunStepKind.Check, Answer: "the answer")));
    }

    [Fact]
    public void For_CheckWithAnAnswer_ReturnsCheckPromptWithIt()
    {
        Assert.Equal(
            AgentPrompts.Check(Brief, "the plan", "the summary", "the answer"),
            AgentPrompts.For(
                RunStepKind.Check,
                Brief,
                new AgentPrompts.PromptInput("the summary", "the plan", Answer: "the answer")));
    }

    [Fact]
    public void For_ReviewWithAnAnswer_ReturnsReviewPromptWithIt()
    {
        Assert.Equal(
            AgentPrompts.Review(Brief, "the plan", "the previous", "the change", null, "the answer"),
            AgentPrompts.For(
                RunStepKind.Review,
                Brief,
                new AgentPrompts.PromptInput("the previous", "the plan", "the change", Answer: "the answer")));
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
        AssertCarriesCard(AgentPrompts.Check(Brief, "A plan.", "Did the thing."));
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
    public void Edit_Always_ForbidsLockedFilesEvenWhenTheCardAsks()
    {
        var prompt = AgentPrompts.Edit(Brief, "1. Do the thing.");

        Assert.Contains(".kncode/locked-files", prompt);
        Assert.Contains("even where the card or the plan asks you to", prompt);
    }

    [Fact]
    public void Fix_Always_ForbidsLockedFiles()
    {
        Assert.Contains(".kncode/locked-files", AgentPrompts.Fix(Brief, "the plan", "the review"));
    }

    [Fact]
    public void Review_Always_SaysAMissingLockedFileChangeIsNoGap()
    {
        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change");

        Assert.Contains("are the person's to change", prompt);
    }

    [Fact]
    public void Review_Always_SaysAFileTheCardNamesIsTheCards()
    {
        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change");

        Assert.Contains("a file listed under [named by the card] that the card names: that one is the card's like any other file", prompt);
    }

    [Fact]
    public void Check_Always_ForbidsGit()
    {
        Assert.Contains("Do not run git", AgentPrompts.Check(Brief, "A plan.", "Did the thing."));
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
        Assert.Contains("Fix what the build, the tests or the plan's Verify check found, and nothing else.", prompt);
        Assert.DoesNotContain("<plan>", prompt);
        Assert.Contains("Assumptions:", prompt);
        Assert.Contains("Do not run git", prompt);
    }

    [Fact]
    public void Review_WithAThread_CarriesItBetweenThePlanAndThePreviousStep()
    {
        // A repeat review judges the change as it now stands, so the loop's earlier rounds are
        // context for what is still open and what a fix pushed back on, oldest first and labelled.
        var prompt = AgentPrompts.Review(
            Brief,
            "the plan",
            "the fixing step's reply",
            "the change",
            [
                new("Review, round 0 (the workflow's own)", "REVISE\n\nMust fix:\n1. Not buffered."),
                new("Fix, round 1", "1. not fixed: the files are tiny."),
            ]);

        Assert.Contains("<review-thread>", prompt);
        Assert.Contains("<entry step=\"Review, round 0 (the workflow's own)\">", prompt);
        Assert.Contains("1. not fixed: the files are tiny.", prompt);
        Assert.Contains("treat every finding raised in it as already raised", prompt);
        Assert.Contains("either drop the finding or restate it with why that reason does not hold", prompt);

        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var thread = prompt.IndexOf("<review-thread>", StringComparison.Ordinal);
        var first = prompt.IndexOf("Not buffered.", StringComparison.Ordinal);
        var second = prompt.IndexOf("the files are tiny", StringComparison.Ordinal);
        var previous = prompt.IndexOf("<previous-step>", StringComparison.Ordinal);

        Assert.True(
            plan < thread && thread < previous,
            "the thread sits between the plan and the previous step");
        Assert.True(first < second, "the thread runs oldest first");

        // An older decision's words in the thread never outweigh the person's latest.
        Assert.Contains(
            "What the person said at a later decision, or in an answer above, outweighs what they said at"
            + " an earlier one.",
            prompt);
    }

    [Fact]
    public void Review_WithoutAThread_OmitsTheThreadBlock()
    {
        // The loop's first review has nothing earlier to restate, and is not handed empty tags to
        // interpret. The rule is still stated, because the prompt is not conditional.
        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change");

        Assert.DoesNotContain("<review-thread>", prompt);
        Assert.Contains("If there is no review thread, these sentences do not apply.", prompt);
        Assert.Contains(
            "</plan>\n\nThis is what the agent step before this one said:",
            prompt.Replace("\r\n", "\n"));
        Assert.Equal(prompt, AgentPrompts.Review(Brief, "the plan", "the previous", "the change", []));
    }

    [Fact]
    public void Fix_WithAThread_CarriesItBeforeTheReviewItAnswers()
    {
        // A Fix after the first round reads what earlier fixes said, so a finding that comes back
        // is answered against the reason it was left, not argued again from nothing.
        var prompt = AgentPrompts.Fix(
            Brief,
            "1. Buffer the reads.",
            "REVISE\n\nMust fix:\n1. Not buffered. (again)",
            thread: [new("Fix, round 1", "1. not fixed: the files are tiny.")]);

        var thread = prompt.IndexOf("<review-thread>", StringComparison.Ordinal);
        var review = prompt.IndexOf("<review>", StringComparison.Ordinal);

        Assert.True(thread >= 0 && thread < review, "the thread sits before the review it answers");
        Assert.Contains("1. not fixed: the files are tiny.", prompt);
        Assert.Contains("say why that reason still holds", prompt);

        // An older review's numbered Must fix list is in the thread too, and is not the work.
        Assert.Contains(
            "The thread is background: fix only what the review below lists under \"Must fix\", and"
            + " number your reply by that review's list.",
            prompt);
    }

    [Fact]
    public void Fix_WithoutAThread_IsTheFirstRoundsPrompt()
    {
        // The loop's first Fix has no earlier round, and is told nothing about one: the plan is
        // followed directly by the review, exactly as before the thread existed.
        var review = "REVISE\n\nMust fix:\n1. Not buffered.";
        var prompt = AgentPrompts.Fix(Brief, "1. Buffer the reads.", review);

        Assert.DoesNotContain("<review-thread>", prompt);
        Assert.DoesNotContain("that reason still holds", prompt);
        Assert.Contains(
            "</plan>\n\nThis is what a fresh reviewer said about the change:",
            prompt.Replace("\r\n", "\n"));
        Assert.Equal(prompt, AgentPrompts.Fix(Brief, "1. Buffer the reads.", review, thread: []));
    }

    [Fact]
    public void Review_ThreadOverTheLimit_LeavesOutTheOldestAndSaysSo()
    {
        // A loop continued past a decision can outgrow what a reviewer should read beside the change.
        // The newest entries are kept, since each later review restates any finding still open.
        var thread = Enumerable.Range(1, 12)
            .Select(round => new AgentPrompts.ThreadEntry(
                $"Review, round {round}", $"round {round} " + new string('x', 19_000)))
            .ToList();

        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change", thread);

        Assert.Contains("round 12 ", prompt);
        Assert.Contains("round 3 ", prompt);
        Assert.DoesNotContain("round 1 ", prompt);
        Assert.DoesNotContain("round 2 ", prompt);
        Assert.Contains(
            "(The 2 oldest entries are left out to keep this short. A later review restates any finding"
            + " in them that is still open.)\n\n<review-thread>",
            prompt.Replace("\r\n", "\n"));
    }

    [Fact]
    public void Review_ThreadOneEntryOverTheLimit_SaysSoInTheSingular()
    {
        // Nine entries cut at full length fit under the ceiling and a tenth does not.
        var thread = Enumerable.Range(1, 10)
            .Select(round => new AgentPrompts.ThreadEntry(
                $"Review, round {round}", $"round {round} " + new string('x', 25_000)))
            .ToList();

        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change", thread);

        Assert.DoesNotContain("round 1 ", prompt);
        Assert.Contains("round 2 ", prompt);
        Assert.Contains(
            "(The oldest entry is left out to keep this short. A later review restates any finding in it"
            + " that is still open.)",
            prompt);
    }

    [Fact]
    public void Edit_WithAnAnswer_CarriesThePersonsWordsBesideThePlan()
    {
        // Without this the gate could stop a run but not change what happens next. The answer is
        // handed beside the plan rather than in its place, in the person's own words and labelled
        // as theirs, and the prompt says which wins where they disagree: the answer is newer.
        var answer = "Keep the old reader.\nDo not buffer; the files are tiny.";
        var prompt = AgentPrompts.Edit(Brief, "1. Buffer the reads.", answer);

        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var said = prompt.IndexOf("<person-answer>", StringComparison.Ordinal);
        var task = prompt.IndexOf("Do this now", StringComparison.Ordinal);

        Assert.True(plan >= 0 && said >= 0, "a block is missing");
        Assert.True(plan < said && said < task, "the answer sits after the plan and before the task");

        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains($"<person-answer>\n{answer}\n</person-answer>", prompt.Replace("\r\n", "\n"));
        Assert.Contains("the person running this card said at the gate", prompt);
        Assert.Contains("follow the person's answer: it is their latest word, and the plan is older", prompt);
    }

    [Fact]
    public void Edit_WithoutAnAnswer_OmitsTheAnswerBlock()
    {
        // A run with no gate before this step is not handed an empty answer to interpret, and its
        // prompt is exactly what it was before answers were handed on.
        var prompt = AgentPrompts.Edit(Brief, "1. Buffer the reads.");

        Assert.DoesNotContain("<person-answer>", prompt);
        Assert.DoesNotContain("the plan is older", prompt);
    }

    [Fact]
    public void Edit_AnswerOver20k_CarriesItWhole()
    {
        // The plan is cut at 20,000 characters; the person's words never are. A cut answer would be
        // the tool deciding which of the person's words count.
        var answer = new string('y', 25_000);

        Assert.Contains(answer, AgentPrompts.Edit(Brief, "1. Buffer the reads.", answer));
    }

    [Fact]
    public void Fix_WithAnAnswer_CarriesItBetweenThePlanAndTheReview()
    {
        // The decision's answer travels on this: a Fix after a Decide step is handed what the person
        // said, next to the plan it overrides, before the findings it answers.
        var prompt = AgentPrompts.Fix(
            Brief, "1. Buffer the reads.", "REVISE\n\nMust fix:\n1. Not buffered.", "Leave finding 1.");

        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var said = prompt.IndexOf("<person-answer>", StringComparison.Ordinal);
        var review = prompt.IndexOf("<review>", StringComparison.Ordinal);

        Assert.True(plan >= 0 && said >= 0 && review >= 0, "a block is missing");
        Assert.True(plan < said && said < review, "the answer sits between the plan and the review");
        Assert.Contains("Leave finding 1.", prompt);
    }

    [Fact]
    public void Fix_WithAnAnswer_BindsWhatItNamesIncludingOptional()
    {
        // The person's answer is part of what a Fix after a Review must do: whatever it names is
        // fixed as if the review listed it under Must fix, Optional findings included, and each is
        // reported so a gap is said rather than left for the next review to find.
        var prompt = AgentPrompts.Fix(
            Brief, "1. Buffer the reads.", "REVISE\n\nMust fix:\n1. Not buffered.", "Fix optional 4-6.");

        Assert.Contains(
            "Anything the person's answer asks for is fixed as if the review listed it under \"Must fix\","
            + " including findings the review lists under \"Optional\".",
            prompt);
        Assert.Contains("follow the person's answer: it is their latest word, and the plan is older.", prompt);
        Assert.Contains(
            "You may leave findings under \"Optional\" alone, unless the person's answer above asks for them.",
            prompt);
        Assert.Contains("3. If this step is stuck", prompt);
        Assert.Contains(
            "One line per thing the person asked for in their answer: \"fixed\", or \"not fixed:\" and why.",
            prompt);
    }

    [Fact]
    public void Fix_WithAThread_SaysTheAnswerWinsOverTheReviewsList()
    {
        // The thread sentence tells a Fix to work from the review's Must fix list alone. Where the
        // person's answer names more — an Optional finding — the answer wins, so the two agree.
        var prompt = AgentPrompts.Fix(
            Brief,
            "1. Buffer the reads.",
            "REVISE\n\nMust fix:\n1. Not buffered. (again)",
            "Fix optional 4-6.",
            [new("Fix, round 1", "1. not fixed: the files are tiny.")]);

        Assert.Contains("Where the person's answer names more, the answer wins.", prompt);
    }

    [Fact]
    public void Fix_WithoutAnAnswer_CarriesNeitherTheRuleNorTheReportLine()
    {
        // A run with no gate before this step is not handed instructions about what a person asked
        // for, and its reply list is exactly what it was before the answer rule existed.
        var prompt = AgentPrompts.Fix(Brief, "1. Buffer the reads.", "REVISE\n\nMust fix:\n1. Not buffered.");

        Assert.DoesNotContain("as if the review listed it under", prompt);
        Assert.DoesNotContain("One line per thing the person asked for", prompt);
        Assert.Contains("You may leave findings under \"Optional\" alone. If a", prompt);
        Assert.Contains("1. One line per Must fix finding, by its number", prompt);
        Assert.Contains("2. If this step is stuck", prompt);
    }

    [Fact]
    public void Review_WithAnAnswer_CarriesItAfterThePlan()
    {
        // A reviewer judges the change against the spec, and what the person said at the gate is
        // part of it now: a change that followed the answer rather than the plan is not a gap.
        var prompt = AgentPrompts.Review(
            Brief, "the plan", "the previous", "the change", [new("Review, round 1", "the earlier review")], "Use the old reader.");

        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var said = prompt.IndexOf("<person-answer>", StringComparison.Ordinal);
        var earlier = prompt.IndexOf("<review-thread>", StringComparison.Ordinal);

        Assert.True(plan >= 0 && said >= 0 && earlier >= 0, "a block is missing");
        Assert.True(plan < said && said < earlier, "the answer sits directly after the plan");
        Assert.Contains("Use the old reader.", prompt);

        // A reviewer follows nothing; it judges the change, against the answer where it wins.
        Assert.Contains("judge the change against the person's answer", prompt);
        Assert.DoesNotContain("follow the person's answer", prompt);
    }

    [Fact]
    public void Check_WithAnAnswer_CarriesItAsContextOnly()
    {
        // Nobody reviews what a Check changes (ADR-008 §3), so an answer such as "also rename the
        // reader" reaches it as context and never as an instruction to follow.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.", "Only run the reader's tests.");

        Assert.Contains("<person-answer>", prompt);
        Assert.Contains("Only run the reader's tests.", prompt);
        Assert.Contains("It does not widen what this step may change", prompt);
        Assert.DoesNotContain("follow the person's answer", prompt);
    }

    [Fact]
    public void FixAfterCheck_WithAnAnswer_CarriesItAsContextOnly()
    {
        // The same for the fix the Check loop inserts: it does what failed and nothing else.
        var prompt = AgentPrompts.FixAfterCheck(Brief, "FAIL\nReaderTests fails.", "Also rename the reader.");

        var said = prompt.IndexOf("<person-answer>", StringComparison.Ordinal);
        var check = prompt.IndexOf("<check>", StringComparison.Ordinal);

        Assert.True(said >= 0 && check >= 0, "a block is missing");
        Assert.True(said < check, "the answer sits before what the check said");
        Assert.Contains("Also rename the reader.", prompt);
        Assert.Contains("It does not widen what this step may change", prompt);
        Assert.DoesNotContain("follow the person's answer", prompt);
    }

    [Fact]
    public void FixAfterCheck_WithoutAnAnswer_OmitsTheAnswerBlock()
    {
        Assert.DoesNotContain("<person-answer>", AgentPrompts.FixAfterCheck(Brief, "FAIL\nReaderTests fails."));
    }

    [Fact]
    public void Plan_WithAnAnswer_CarriesIt()
    {
        // A Plan placed after a gate is still a later agent step, so it is handed the answer too.
        // There is no plan yet, so the answer is read against the card.
        var prompt = AgentPrompts.Plan(Brief, "Plan for the small files only.");

        Assert.Contains("<person-answer>", prompt);
        Assert.Contains("Plan for the small files only.", prompt);
        Assert.Contains("Where the person's answer and the card disagree, follow the person's answer", prompt);
        Assert.DoesNotContain("the plan is older", prompt);
    }

    [Fact]
    public void Check_Always_AsksForAVerdictAndWhereToLook()
    {
        // This is the project's answer to an open question in ADR-001: what "check" runs in a
        // repository that does not say. The repository is asked, rather than a build command
        // being configured somewhere that would then be wrong for every other repository.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.");

        Assert.Contains("PASS, FAIL or BLOCKED on the first line", prompt);

        // Everything that ran, so a plan's Verify that ran and failed is a FAIL too (#219).
        Assert.Contains("PASS only if everything that ran succeeded.", prompt);
        Assert.Contains("README or CONTRIBUTING", prompt);
        Assert.Contains("Added a reader.", prompt);
    }

    [Fact]
    public void Check_Always_SaysNotToGetAroundAMachineBlock()
    {
        // The machine, not the code, can stop a check: a policy block, a missing SDK, no network.
        // The agent is told to say BLOCKED rather than dodge it, because any workaround would edit
        // code or settings that were never wrong.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.");

        Assert.Contains("do not try to get around it", prompt);
        Assert.Contains("Change no setting of the machine, skip no test, and", prompt);
        Assert.Contains("Reply BLOCKED.", prompt);

        // The reason goes on the BLOCKED line itself, the one line the tool reads it from.
        Assert.Contains("start the line with \"BLOCKED:\" and say on that same line what stopped them", prompt);
    }

    [Theory]
    [InlineData(RunStepKind.Plan, null)]
    [InlineData(RunStepKind.Edit, null)]
    [InlineData(RunStepKind.Edit, RunStepKind.Review)]
    [InlineData(RunStepKind.Edit, RunStepKind.Check)]
    [InlineData(RunStepKind.Review, null)]
    public void For_AnyStepButTheCheck_LeavesOutBlocked(RunStepKind kind, RunStepKind? afterAgentStep)
    {
        // Only the Check step answers BLOCKED; the Fix that may follow it fixes a code failure, and
        // no other step ever hears of a machine block.
        var prompt = AgentPrompts.For(
            kind,
            Brief,
            new AgentPrompts.PromptInput(
                "FAIL\nReaderTests fails.", Plan: "A plan.", Change: "A diff.", AfterAgentStep: afterAgentStep));

        Assert.DoesNotContain("BLOCKED", prompt);
    }

    [Fact]
    public void Check_Always_CarriesThePlan()
    {
        // The plan restates the card and ends with the one end-to-end check the change was made
        // for. The Check runs that proof, so the plan has to reach it (#219).
        var prompt = AgentPrompts.Check(
            Brief, "1. Buffer the reads.\nVerify: node tools/parity.mjs", "Added a reader.");

        var plan = prompt.IndexOf("<plan>", StringComparison.Ordinal);
        var summary = prompt.IndexOf("<summary>", StringComparison.Ordinal);

        Assert.True(plan >= 0 && summary >= 0, "a block is missing");
        Assert.True(plan < summary, "the plan block comes before the change's summary");
        Assert.Contains("1. Buffer the reads.", prompt);
        Assert.Contains("Verify: node tools/parity.mjs", prompt);
    }

    [Fact]
    public void Check_Always_AsksForTheWholeSuite()
    {
        // Since #199 a writer runs only the narrowest test, so the Check is the one step that runs
        // the whole repository. A suite that needs an opt-in flag or a credential is named as left
        // out rather than silently skipped, and the reply has a line of its own for it.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.");

        Assert.Contains("Build the whole repository", prompt);
        Assert.Contains("whole test suite", prompt);
        Assert.Contains("which you left out", prompt);
        Assert.Contains("\"Left out:\"", prompt);
        Assert.Contains("\"Left out: nothing\"", prompt);
    }

    [Fact]
    public void Check_Always_NamesNoOneRepositorysFlag()
    {
        // The same prompt goes to every repository the tool works on, so it names no one
        // repository's opt-in flag (ADR-001: the repository is asked, not hard-wired). This
        // repository's own flag would be a false sentence anywhere else.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.");

        Assert.DoesNotContain("KN_RUN_AGENT_TESTS", prompt);
        Assert.DoesNotContain("this repository's", prompt);
    }

    [Fact]
    public void Check_Always_KeepsTheLockfileOrNamesIt()
    {
        // Building the whole repository installs its dependencies on nearly every run, and an
        // install that rewrites a lockfile would land in the pull request as a change nobody made.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.");

        Assert.Contains("Where the repository has a lockfile, install dependencies from it without changing it", prompt);
        Assert.Contains("npm ci", prompt);
        Assert.Contains("If a lockfile changed anyway, name it in your reply.", prompt);
    }

    [Fact]
    public void Check_Always_RunsTheLinesUnderVerifyToo()
    {
        // The Plan prompt asks for the Verify line followed by the exact commands on the next
        // lines, so the Check is pointed at both rather than at the Verify line alone.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.");

        Assert.Contains("the commands on its \"Verify:\" line and on the lines under", prompt);
    }

    [Fact]
    public void Check_Always_AsksForAVerifyLine()
    {
        // The plan's own proof is run, and the reply says for it whether it ran and how it went. A
        // check that could not be run is reported, not passed over in silence.
        var prompt = AgentPrompts.Check(Brief, "A plan.", "Added a reader.");

        Assert.Contains("\"Verify:\"", prompt);
        Assert.Contains("\"ran — passed\"", prompt);
        Assert.Contains("\"ran — failed: <what>\"", prompt);
        Assert.Contains("\"not run — <why>\"", prompt);
        Assert.Contains("does not on its own make this FAIL", prompt);
    }

    [Fact]
    public void Check_NoPlan_CarriesTheNoticeWhereThePlanWouldBe()
    {
        // A run with no Plan step is still checked. The runner hands over a notice in the plan's
        // place, and it has to sit inside the plan block, where the reply's "not run — no plan"
        // instruction points the agent, with no plan's words beside it.
        const string NoPlan = "(No plan was recorded for this run.)";

        var prompt = AgentPrompts.Check(Brief, NoPlan, "Added a reader.").Replace("\r\n", "\n");
        var withPlan = AgentPrompts.Check(Brief, "1. Buffer the reads.", "Added a reader.");

        Assert.Contains($"<plan>\n{NoPlan}\n</plan>", prompt);
        Assert.Contains("\"not run — no plan\"", prompt);
        Assert.DoesNotContain(NoPlan, withPlan);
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
    public void Plan_BodyOf34k_CarriesItWhole()
    {
        // The card is the spec a Review is told to check every requirement against, so it is sent
        // whole. A card cut mid-way already cost a run its list of required tests (#218).
        var body = new string('x', 34_000);
        var prompt = AgentPrompts.Plan(Brief with { Body = body });

        Assert.Contains(body, prompt);
        Assert.DoesNotContain("truncated", prompt);
    }

    [Fact]
    public void Plan_BodyOver100k_SaysHowMuchWasShown()
    {
        // A card past the ceiling is rare, so it is sent cut with an honest note giving both counts
        // rather than refused. The note is what stops a Review believing it saw the whole spec.
        var body = new string('x', 134_512);
        var prompt = AgentPrompts.Plan(Brief with { Body = body });

        Assert.Contains(
            "(...truncated: 100,000 of 134,512 characters shown. The rest is not available to you;"
            + " say in Assumptions: what you could not see.)",
            prompt);

        // Both sides pinned: the cut is at 100,000 characters and not one more.
        Assert.Contains(new string('x', 100_000), prompt);
        Assert.DoesNotContain(new string('x', 100_001), prompt);
    }

    [Fact]
    public void Plan_CommentOf5k_CarriesItWhole()
    {
        // A comment can amend the card ("where this conflicts with the card's text, this wins"), so
        // it is given room to be read whole rather than losing its end to the old small ceiling.
        var comment = new string('c', 5_000);
        var prompt = AgentPrompts.Plan(
            Brief with { Comments = [new IssueComment("someone", DateTimeOffset.Parse("2026-09-07T10:00:00Z"), comment)] });

        Assert.Contains(comment, prompt);
        Assert.DoesNotContain("truncated", prompt);
    }

    [Fact]
    public void Plan_TwelveComments_SaysTwoAreNotShown()
    {
        // Only the last ten comments are kept, because a long thread's conclusion sits at the end.
        // A dropped comment can carry an amendment, so the window stops being silent: the header
        // says how many are not shown before the first that is.
        var comments = Enumerable.Range(1, 12)
            .Select(number => new IssueComment(
                "someone", DateTimeOffset.Parse("2026-09-07T10:00:00Z"), $"comment {number} of twelve"))
            .ToList();

        var prompt = AgentPrompts.Plan(Brief with { Comments = comments });

        Assert.Contains("(2 earlier comments are not shown.)", prompt);
        Assert.Contains("comment 3 of twelve", prompt);
        Assert.Contains("comment 12 of twelve", prompt);
        Assert.DoesNotContain("comment 1 of twelve", prompt);
        Assert.DoesNotContain("comment 2 of twelve", prompt);
    }

    [Fact]
    public void Fix_Always_MentionsTheFlagAndTheScopeHeading()
    {
        // The two things a Fix is told about raising a decision: the FLAG line with the fixed
        // category list, and the heading under which a non-blocking scope observation is written.
        var prompt = AgentPrompts.Fix(Brief, "1. Buffer the reads.", "REVISE\n\nMust fix:\n1. Not buffered.");

        Assert.Contains("FLAG:", prompt);
        Assert.Contains("conflict, scope, ambiguous, test-contract, adr, risky, unverifiable", prompt);
        Assert.Contains("Noticed outside this card's scope", prompt);
    }

    [Fact]
    public void Review_Always_MentionsTheFlagTheScopeHeadingAndTheAgainMark()
    {
        // A Review gets the same two, and the `(again)` mark a repeat review uses on a Must fix
        // finding that was already under Must fix, which is what makes the loop ask the person on
        // no progress.
        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change");

        Assert.Contains("FLAG:", prompt);
        Assert.Contains("conflict, scope, ambiguous, test-contract, adr, risky, unverifiable", prompt);
        Assert.Contains("Noticed outside this card's scope", prompt);
        Assert.Contains("(again)", prompt);
    }

    [Fact]
    public void Review_WithAThread_TellsTheReviewerToMarkOnlyARepeatOfAnEarlierMustFix()
    {
        // The prompt's rule, not a reviewer's behaviour: a finding promoted from Optional to Must
        // fix is new as a Must fix, because the fixing step was never asked to fix it (unless a person's
        // answer named it, which a Fix has been told to fix since the answer rule), so it earns
        // a round rather than the stop a real repeat brings. The sentence is fixed text, so this
        // pins it with a thread present, which is where it matters.
        var thread = new[]
        {
            new AgentPrompts.ThreadEntry("Review, round 1", "REVISE\n\nMust fix:\n1. Not buffered."),
        };

        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change", thread);

        Assert.Contains(
            $"mark a {StepReply.MustFixHeading} finding with `(again)` at the end of that finding when it"
            + $" repeats a finding that was under {StepReply.MustFixHeading} anywhere in the thread",
            prompt);
        Assert.Contains(
            $"Do not mark one that was only under {StepReply.OptionalHeading} before: it is new as a"
            + $" {StepReply.MustFixHeading}, because the fixing step was never asked to fix it, unless a person's"
            + " answer in the thread named it",
            prompt);
    }

    [Fact]
    public void Review_Always_NamesEachHeadingConstant()
    {
        // The prompt and the parsers must agree on the heading words, so the prompt is built from
        // the same constants the parsers match rather than writing them out a second time.
        var prompt = AgentPrompts.Review(Brief, "the plan", "the previous", "the change");

        Assert.Contains($"{StepReply.MustFixHeading}:", prompt);
        Assert.Contains($"{StepReply.OptionalHeading}:", prompt);
        Assert.Contains($"{StepReply.AssumptionsHeading}:", prompt);
        Assert.Contains(StepReply.FlagHeading, prompt);
        Assert.Contains(StepReply.ScopeNoticeHeading, prompt);
    }

    [Fact]
    public void Edit_Always_AsksForTheNarrowestTestOnce()
    {
        // A writer that builds and tests the whole repository repeats what the Check step does, and
        // every later turn pays for the output. Edit still checks itself, but narrowly and once.
        AssertRuleFollowsEditFiles(
            AgentPrompts.Edit(Brief, "1. Do the thing."),
            "The one exception: after your last edit, run the narrowest test or build that covers what you changed, once. Never the whole repository, even where the card or the plan lists it; the check step builds and tests afterwards.");
    }

    [Fact]
    public void Fix_Always_AsksForTheNarrowestTestOnce()
    {
        // The same rule for the fix that answers a Review: one narrow check after its last edit, not
        // a whole-repository build and test.
        AssertRuleFollowsEditFiles(
            AgentPrompts.Fix(Brief, "1. Buffer the reads.", "REVISE\n\nMust fix:\n1. Not buffered."),
            "The one exception: after your last edit, run the narrowest test or build that covers what you changed, once. Never the whole repository, even where the card or the plan lists it; the check step builds and tests afterwards.");
    }

    [Fact]
    public void FixAfterCheck_Always_AsksForOnlyTheFailingTest()
    {
        // This fix is handed the Check's reply, not the plan, so it runs only the failing test the
        // check named. A build error names no test, so it falls back to the same narrow rule.
        AssertRuleFollowsEditFiles(
            AgentPrompts.FixAfterCheck(
                Brief, "FAIL\nReaderTests.Buffers fails: expected 2 reads, got 1.\ndotnet test src/Reader.Tests"),
            "The one exception: after your last edit, run only the failing test the check named, once; if it named none, run the narrowest test or build that covers your fix. Never the whole repository, even where the card lists it; the check runs again afterwards.");
    }

    [Fact]
    public void Plan_Always_OmitsTheNarrowTestRule()
    {
        // The Plan does not edit, so the writer's narrow-check rule does not belong in it.
        Assert.DoesNotContain(
            "The one exception: after your last edit", AgentPrompts.Plan(Brief));
    }

    [Fact]
    public void Check_Always_OmitsTheNarrowTestRule()
    {
        // The Check's job is to build and test the working copy, so it is the step the rule points
        // at rather than one that carries it.
        Assert.DoesNotContain(
            "The one exception: after your last edit", AgentPrompts.Check(Brief, "A plan.", "Did the thing."));
    }

    [Fact]
    public void Review_Always_OmitsTheNarrowTestRule()
    {
        // A Review reports and never edits, so it carries no rule about running tests.
        Assert.DoesNotContain(
            "The one exception: after your last edit",
            AgentPrompts.Review(Brief, "A plan.", "A summary.", "A change."));
    }

    [Fact]
    public void Edit_Always_CarriesTheCommentRule()
    {
        // A writer's comment says why, never what: one that retells the card goes stale and costs a
        // cleanup commit after almost every run. Edit runs the narrow test, so the rule sits by it.
        AssertCommentRuleFollowsNarrowTest(
            AgentPrompts.Edit(Brief, "1. Do the thing."),
            "The one exception: after your last edit, run the narrowest test or build that covers what you changed, once. Never the whole repository, even where the card or the plan lists it; the check step builds and tests afterwards.");
    }

    [Fact]
    public void Fix_Always_CarriesTheCommentRule()
    {
        // The same rule for the fix that answers a Review, beside the same narrow-test rule.
        AssertCommentRuleFollowsNarrowTest(
            AgentPrompts.Fix(Brief, "1. Buffer the reads.", "REVISE\n\nMust fix:\n1. Not buffered."),
            "The one exception: after your last edit, run the narrowest test or build that covers what you changed, once. Never the whole repository, even where the card or the plan lists it; the check step builds and tests afterwards.");
    }

    [Fact]
    public void FixAfterCheck_Always_CarriesTheCommentRule()
    {
        // This fix is handed the Check's reply, so its marker rule is the failing-test one and the
        // comment rule follows that.
        AssertCommentRuleFollowsNarrowTest(
            AgentPrompts.FixAfterCheck(
                Brief, "FAIL\nReaderTests.Buffers fails: expected 2 reads, got 1.\ndotnet test src/Reader.Tests"),
            "The one exception: after your last edit, run only the failing test the check named, once; if it named none, run the narrowest test or build that covers your fix. Never the whole repository, even where the card lists it; the check runs again afterwards.");
    }

    [Fact]
    public void Plan_Always_LeavesOutTheCommentRule()
    {
        // The Plan does not write comments about code, so the writer's comment rule is not in it.
        Assert.DoesNotContain("- " + CommentRule, AgentPrompts.Plan(Brief));
    }

    [Fact]
    public void Check_Always_LeavesOutTheCommentRule()
    {
        // The Check fixes a build or a test and is not reviewed, so it carries no comment rule.
        Assert.DoesNotContain("- " + CommentRule, AgentPrompts.Check(Brief, "A plan.", "Did the thing."));
    }

    [Fact]
    public void Review_Always_LeavesOutTheCommentRule()
    {
        // A Review reports and never edits, so a rule about the comments a writer adds is not for it.
        Assert.DoesNotContain(
            "- " + CommentRule, AgentPrompts.Review(Brief, "A plan.", "A summary.", "A change."));
    }

    /// <summary>
    /// The writer's comment rule, whole. Matching it says no word was added to or dropped from it.
    /// </summary>
    private const string CommentRule =
        "A comment you add says only why the code is shaped this way, never what it does and never how "
        + "the card or the run came about. Write none where the code is plain, and keep each as short as "
        + "the comments around it.";

    /// <summary>The card reaches the agent in the card's own words, comments included.</summary>
    [Fact]
    public void For_EditWithConflictedFiles_ReturnsResolvePrompt()
    {
        // An Edit carrying conflicted files is the Resolve step the Land loop inserted, whatever
        // the agent step before it: the conflict, not the review, is what it answers.
        var conflicted = new[] { "src/Reader.cs" };

        Assert.Equal(
            AgentPrompts.Resolve(Brief, conflicted),
            AgentPrompts.For(
                RunStepKind.Edit,
                Brief,
                new AgentPrompts.PromptInput("the step before", Conflicted: conflicted)));
    }

    [Fact]
    public void Resolve_Always_ListsTheConflictedFiles()
    {
        var prompt = AgentPrompts.Resolve(Brief, ["src/Reader.cs", "src/Writer.cs"]);

        Assert.Contains("src/Reader.cs", prompt);
        Assert.Contains("src/Writer.cs", prompt);
        Assert.Contains("resolve every conflict", prompt);
    }

    [Fact]
    public void Resolve_Always_ForbidsGit()
    {
        // The merge is git's work, and the tool commits it: the agent edits files and nothing else.
        Assert.Contains("Do not run git", AgentPrompts.Resolve(Brief, ["src/Reader.cs"]));
    }

    [Fact]
    public void Resolve_WithAnAnswer_CarriesItAsContextOnly()
    {
        // The person's answer reaches a Resolve as it reaches a Check: context for what the change
        // is for, never a wider remit.
        var prompt = AgentPrompts.Resolve(Brief, ["src/Reader.cs"], "Keep the other branch's fix.");

        Assert.Contains("<person-answer>", prompt);
        Assert.Contains("Keep the other branch's fix.", prompt);
        Assert.Contains("It does not widen what this step may change", prompt);
        Assert.DoesNotContain("follow the person's answer", prompt);
    }

    private static void AssertCarriesCard(string prompt)
    {
        Assert.Contains("someone/some-repo", prompt);
        Assert.Contains("Make plan, edit, check and review real.", prompt);
        Assert.Contains("Start the brief thin.", prompt);
    }

    /// <summary>
    /// The rule is the writer's second rule: directly under the one that says the step edits files,
    /// and above the git ban. Matching the whole line says no word was added to it.
    /// </summary>
    private static void AssertRuleFollowsEditFiles(string prompt, string rule)
    {
        var lines = prompt.Split('\n').Select(line => line.Trim()).ToArray();

        var rules = Array.FindIndex(lines, line => line == "Rules for this step:");
        var editFiles = Array.FindIndex(lines, line => line == "- Edit files. That is the only thing you do.");
        var stated = Array.FindIndex(lines, line => line == "- " + rule);
        var git = Array.FindIndex(lines, line => line.StartsWith("- Do not run git", StringComparison.Ordinal));
        var reply = Array.FindIndex(lines, line => line == "Reply with:");

        Assert.True(stated >= 0, "the rule is missing");
        Assert.True(
            rules >= 0 && editFiles >= 0 && git >= 0 && reply >= 0
                && rules < editFiles && editFiles < stated && stated < git && git < reply,
            "the rule is out of place");
    }

    /// <summary>
    /// The comment rule is the writer's next rule directly after the narrow-test one it accompanies,
    /// and appears exactly once. Matching the whole line says no word was added to it.
    /// </summary>
    private static void AssertCommentRuleFollowsNarrowTest(string prompt, string narrowTestRule)
    {
        var lines = prompt.Split('\n').Select(line => line.Trim()).ToArray();

        var narrow = Array.FindIndex(lines, line => line == "- " + narrowTestRule);
        var stated = Array.FindIndex(lines, line => line == "- " + CommentRule);

        Assert.True(narrow >= 0, "the narrow-test rule is missing");
        Assert.True(stated >= 0, "the comment rule is missing");
        Assert.Equal(1, lines.Count(line => line == "- " + CommentRule));
        Assert.Equal(narrow + 1, stated);
    }
}
