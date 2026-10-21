using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task AnswerAsync_ALockedFileDiffersBeforeLand_StopsThereAndPublishesNothing()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge();
            var locked = new UnallowedFiles(["CLAUDE.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .WithLockedFiles(locked)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Origin == RunStepOrigin.LockedFiles);
            var decide = waiting.Steps[decideAt];

            decideAt.ShouldBe(waiting.Steps.Count - 2);
            decide.HeldFiles.ShouldBe(["CLAUDE.md"]);
            decide.Detail!.ShouldContain("CLAUDE.md", Case.Sensitive);
            landing.WasAsked.ShouldBeFalse();

            // The decision comes before the trial merge, so nothing is asked of the base while it waits.
            baseMerge.Trials.ShouldBe(0);

            locked.Files.Clear();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            landing.WasAsked.ShouldBeTrue();
            baseMerge.Trials.ShouldBe(1);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AStepThatHoldsALockedFile_PushesItAndStillStopsAfterTheStep()
    {
        await WithFreshStore(async store =>
        {
            var commits = new PretendCommits();
            var steps = new PushingSteps(commits, step => step == "Edit"
                ? PretendSteps.Fine(step) with { Held = ["CLAUDE.md"] }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithCommits(commits)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Origin == RunStepOrigin.LockedFiles);

            waiting.Steps[decideAt - 1].Kind.ShouldBe(RunStepKind.Edit);
            commits.Pushed.ShouldNotBeEmpty();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DropBeforeLand_AddsACheckAndThenLands()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var landing = new PretendLanding();
            var locked = new UnallowedFiles(["CLAUDE.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLanding(landing)
                .WithLockedFiles(locked)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            locked.Files.Clear();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Drop))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            steps.Ran.Count(step => step == "Check").ShouldBeGreaterThanOrEqualTo(2);
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnEarlierAllowNoLongerApplies_SaysSoAtTheDecision()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles(["CLAUDE.md"]) { Lapsed = true };

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(locked)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decide = waiting.Steps.Single(step => step.Origin == RunStepOrigin.LockedFiles);

            decide.Detail!.ShouldContain(
                "The change you allowed to `CLAUDE.md` does not apply to the newer base, so the earlier Allow no longer counts.",
                Case.Sensitive);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_LockedFileChecksAfterTheWalk_SeeTheCardsWordsNotOnlyItsTitle()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithBriefs(new PretendBriefs("This card names start.cmd."))
                .WithLockedFiles(locked)
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            locked.Cards.ShouldNotBeEmpty();
            locked.Cards.ShouldAllBe(card => card.Contains("This card names start.cmd."));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_TheDraftRebuiltAfterAnAnswer_SeesTheCardsWordsNotOnlyItsTitle()
    {
        // The draft and Land's check must judge the same text, or the draft lists a file as waiting
        // that the card is allowed to change.
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles(["CLAUDE.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithBriefs(new PretendBriefs("This card names start.cmd."))
                .WithLockedFiles(locked)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            locked.Files.Clear();
            locked.Cards.Clear();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            locked.Cards.ShouldNotBeEmpty();
            locked.Cards.ShouldAllBe(card => card.Contains("This card names start.cmd."));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TheDraftRefreshedWhenAStepStops_SeesTheCardsWordsNotOnlyItsTitle()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);
            var events = new PretendEventHub();

            // The Review is the step that stops: the draft opens at the first Review, after the block's Check.
            var steps = new PretendSteps(step => step == "Review"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithBriefs(new PretendBriefs("This card names start.cmd."))
                .WithLockedFiles(locked)
                .WithEvents(events)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id));
            await WaitUntilNoPassUnderWay(coordinator);

            locked.Cards.ShouldNotBeEmpty();
            locked.Cards.ShouldAllBe(card => card.Contains("This card names start.cmd."));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    /// <summary>A step that seals and pushes its commit as the agent runner does, so a held commit reaches the remote.</summary>
    private sealed class PushingSteps(PretendCommits commits, Func<string, AgentStepResult> answer) : IAgentStepRunner
    {
        public Task<AgentStepResult> RunAsync(
            Run run,
            int position,
            TaskBrief brief,
            CancellationToken cancellationToken = default,
            CancellationToken stoppingToken = default)
        {
            var result = answer(run.Steps[position].Name);

            if (result.Commit is not null && run.Branch is { Length: > 0 } branch)
            {
                commits.PushAsync(run.Directory!, branch);
            }

            return Task.FromResult(result);
        }

        public Task<string?> RecordCancelAsync(
            Run run, int position, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    /// <summary>A guard whose unallowed files the test moves by hand.</summary>
    private sealed class UnallowedFiles(IReadOnlyList<string> files) : ILockedFilesGuard
    {
        public List<string> Files { get; } = [.. files];

        /// <summary>Every card text a whole-change check was handed.</summary>
        public List<string> Cards { get; } = [];

        public bool Lapsed { get; init; }

        public Task<IReadOnlyList<string>> HeldAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<IReadOnlyList<string>> HeldByAsync(
            string directory,
            string commit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<AllowedVersion> AllowedVersionAsync(
            string directory,
            Run run,
            string path,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AllowedVersion(null, Lapsed && Files.Contains(path)));

        public Task<IReadOnlyList<string>> UnallowedAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default)
        {
            Cards.Add(card);

            return Task.FromResult<IReadOnlyList<string>>(Files);
        }

        public Task RestoreAllowedAsync(
            string directory,
            Run run,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task PutBackAsync(
            string directory,
            string revision,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    [Fact]
    public async Task AnswerAsync_AllowAtALockedFilesDecision_CarriesOnAndLands()
    {
        // The Edit's commit held a locked file, so the run waits at Allow or Drop before its Review
        // (ADR-010, addendum of 2026-10-13); a loop's choice is refused there.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Edit"
                ? PretendSteps.Fine(step) with { Held = ["CLAUDE.md"] }
                : PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass });
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            waiting.Steps[decideAt].Origin.ShouldBe(RunStepOrigin.LockedFiles);
            waiting.Steps[decideAt - 1].Kind.ShouldBe(RunStepKind.Edit);
            steps.Ran.ShouldNotContain("Review");

            var refused = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            refused!.Succeeded.ShouldBeFalse();

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Allow);

            answer!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[decideAt].Decision.ShouldBe(DecideAnswer.Allow);
            finished.Steps[decideAt].Detail.ShouldEndWith(LoopRules.AllowEnding, Case.Sensitive);
            steps.Ran.ShouldContain("Review");
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
