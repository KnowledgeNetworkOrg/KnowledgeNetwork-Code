using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorAnswerAsyncLockedFilesTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task AnswerAsync_ALockedFileHeldAtARoundEnd_AsksInThatPauseAndPublishesNothing()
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

            var decide = waiting.Steps[waiting.CurrentPosition!.Value];

            decide.Origin.ShouldBe(RunStepOrigin.LockedFiles);
            decide.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.File == "CLAUDE.md");
            landing.WasAsked.ShouldBeFalse();

            // The pause comes before the trial merge, so nothing is asked of the base while it waits.
            baseMerge.Trials.ShouldBe(0);

            locked.Files.Clear();

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow }]))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            landing.WasAsked.ShouldBeTrue();
            baseMerge.Trials.ShouldBe(1);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AStepThatHoldsALockedFile_PushesItAndDoesNotStopAfterTheStep()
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
            var finished = await WaitForEnd(store, started.Id);

            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.LockedFiles);
            finished.Steps.ShouldContain(step => step.Kind == RunStepKind.Check);
            commits.Pushed.ShouldNotBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DropOfAHeldFile_RestoresItInTheAnswersCommitAndThenLands()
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

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Drop }]))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldContain(step => step.Concerns != null
                && step.Concerns.Any(concern => concern.File == "CLAUDE.md" && concern.Answer == DecideAnswer.Drop));
            landing.WasAsked.ShouldBeTrue();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AllowForOneHeldFileAndDropForAnother_DropsOnlyTheDroppedFile()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles(["CLAUDE.md", "docs/ADR-099.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(locked)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            locked.Files.Clear();

            var answered = await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [
                    new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow },
                    new HeldFileAnswer { File = "docs/ADR-099.md", Answer = DecideAnswer.Drop },
                ]);

            answered!.Succeeded.ShouldBeTrue(answered.Detail);

            var finished = await WaitForEnd(store, started.Id);
            var decision = finished.Steps.Single(step => step.Origin == RunStepOrigin.LockedFiles);

            decision.Concerns!.ShouldContain(concern =>
                concern.File == "CLAUDE.md" && concern.Answer == DecideAnswer.Allow);
            decision.Concerns!.ShouldContain(concern =>
                concern.File == "docs/ADR-099.md" && concern.Answer == DecideAnswer.Drop);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnEarlierAllowNoLongerApplies_SaysSoOnItsConcern()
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

            decide.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles
                && concern.File == "CLAUDE.md"
                && concern.EarlierAllowNoLongerApplies);

            await Cleared(coordinator, started.Id);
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

            await Cleared(coordinator, started.Id);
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

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow }]))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            locked.Cards.ShouldNotBeEmpty();
            locked.Cards.ShouldAllBe(card => card.Contains("This card names start.cmd."));

            await Cleared(coordinator, started.Id);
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
            await WaitForClose(store, started.Id, events);
            await WaitUntilNoPassUnderWay(coordinator);

            locked.Cards.ShouldNotBeEmpty();
            locked.Cards.ShouldAllBe(card => card.Contains("This card names start.cmd."));

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithoutResolutionWithAHeldFileUnanswered_RefusesAndNamesIt()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var refused = await coordinator.AnswerAsync(
                started.Id, "", DecideAnswer.ContinueWithoutResolution);

            refused!.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldBe(
                "Continue anyway is refused while `CLAUDE.md` has neither Allow nor Drop: "
                    + "a held file is never published unanswered.");
            store.Find(started.Id)!.CurrentPosition.ShouldBe(waiting.CurrentPosition);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackWithAHeldFileUnanswered_AsksItAgainDirectlyAfter()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var first = waiting.Steps[waiting.CurrentPosition!.Value].Concerns!
                .ShouldHaveSingleItem();

            (await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitUntil(store, started.Id, run =>
                run.Steps.Any(step => step.Origin == RunStepOrigin.LockedFiles
                    && step.State == RunStepState.Waiting));

            var second = again.Steps[again.CurrentPosition!.Value].Concerns!.ShouldHaveSingleItem();

            second.Id.ShouldBe(first.Id);
            second.File.ShouldBe("CLAUDE.md");
            second.Answer.ShouldBeNull();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_PauseAtAPauseCarryingOnlyHeldFiles_KeepsTheFilesUnansweredUntilResume()
    {
        // Pause writes nothing but the pause, whatever else was sent, a file the pause does not
        // carry included; Resume brings the same pause back with the file unanswered.
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.Pause,
                [
                    new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow },
                    new HeldFileAnswer { File = "not-held.md", Answer = DecideAnswer.Drop },
                ]))!
                .Succeeded.ShouldBeTrue();

            var paused = store.Find(started.Id)!;

            paused.State.ShouldBe(RunState.Paused);
            paused.Steps[paused.CurrentPosition!.Value].Concerns!
                .ShouldContain(concern => concern.File == "CLAUDE.md" && concern.Answer == null);

            (await coordinator.ResumeAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var resumed = store.Find(started.Id)!;
            var again = resumed.Steps.Single(step => step.Id == decision.Id);

            resumed.CurrentPosition.ShouldBe(waiting.CurrentPosition);
            again.State.ShouldBe(RunStepState.Waiting);
            again.Concerns!.ShouldContain(concern => concern.File == "CLAUDE.md" && concern.Answer == null);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnUnknownOrRepeatedHeldFile_IsRefusedBeforeAnythingIsCommitted()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            var unknown = await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "OTHER.md", Answer = DecideAnswer.Allow }]);

            unknown!.Succeeded.ShouldBeFalse();
            unknown.Detail.ShouldContain("OTHER.md");

            var repeated = await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [
                    new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow },
                    new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Drop },
                ]);

            repeated!.Succeeded.ShouldBeFalse();
            repeated.Detail.ShouldContain("CLAUDE.md");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LockedFilesUnreadableAtTheEndOfARound_PausesWithoutThemAndLandStillStops()
    {
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLanding(landing)
                .WithLockedFiles(new UnreadableLockedFiles(
                    new GitCommandException("git status exited with code 128", GitFailure.NetworkUnreachable)))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
            decision.ReviewerQuestion.ShouldBeTrue();
            decision.Concerns.ShouldBeNull();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var stopped = await WaitForEnd(store, started.Id);

            stopped.State.ShouldBe(RunState.Failed);
            Step(stopped, "Land").Detail.ShouldNotBeNull().ShouldContain(
                "could not be checked, so nothing was published", Case.Sensitive);
            landing.WasAsked.ShouldBeFalse();
        });
    }

    [Fact]
    public async Task StartAsync_LockedFilesUnreadableBeforeTheTrialMerge_StopsAtLandWithoutTryingTheMerge()
    {
        // Land reads the locked files once, before its trial merge, and the trial merge's round end
        // is handed that read. A branch that would conflict is never tried, so no Resolve is added.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();
            var baseMerge = new PretendBaseMerge(["README.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithLanding(landing)
                .WithBaseMerge(baseMerge)
                .WithLockedFiles(new UnreadableLockedFiles(
                    new GitCommandException("git status exited with code 128", GitFailure.NetworkUnreachable)))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitForEnd(store, started.Id);

            stopped.State.ShouldBe(RunState.Failed);
            Step(stopped, "Land").Detail.ShouldNotBeNull().ShouldContain(
                "could not be checked, so nothing was published", Case.Sensitive);
            baseMerge.Trials.ShouldBe(0);
            stopped.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.LandLoop);
            landing.WasAsked.ShouldBeFalse();
        });
    }

    [Fact]
    public async Task StartAsync_AllowedVersionUnreadableForAGitReason_StillAsksForTheFile()
    {
        // A git failure reading one file's allowed version leaves the file held, so it is asked
        // about with no earlier Allow said to lapse; only a failure of another kind stops Land.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithLanding(landing)
                .WithLockedFiles(new UnreadableLockedFiles(
                    new GitCommandException("git show exited with code 128", GitFailure.NetworkUnreachable),
                    atTheAllowedVersion: true))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decide = waiting.Steps[waiting.CurrentPosition!.Value];

            decide.Origin.ShouldBe(RunStepOrigin.LockedFiles);
            decide.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles
                && concern.File == "CLAUDE.md"
                && !concern.EarlierAllowNoLongerApplies);
            landing.WasAsked.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AllowedVersionUnreadableForAnotherReason_StopsAtLandWithTheSentence()
    {
        // The walk's round end logs the failure and carries on; only Land stops on it.
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithLanding(landing)
                .WithLockedFiles(new UnreadableLockedFiles(
                    new IOException("The allowed version went away."), atTheAllowedVersion: true))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitForEnd(store, started.Id);
            var detail = Step(stopped, "Land").Detail;

            stopped.State.ShouldBe(RunState.Failed);
            detail.ShouldNotBeNull();
            detail.ShouldContain("could not be checked, so nothing was published", Case.Sensitive);
            detail.ShouldContain("The allowed version went away.", Case.Sensitive);
            detail.ShouldNotContain("between its steps", Case.Sensitive);
            landing.WasAsked.ShouldBeFalse();
        });
    }

    [Fact]
    public async Task StartAsync_LockedFilesReadThrowsSomethingElseBeforeLand_StopsAtLandWithTheSentence()
    {
        await WithFreshStore(async store =>
        {
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithLanding(landing)
                .WithLockedFiles(new UnreadableLockedFiles(new IOException("The disk went away.")))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var stopped = await WaitForEnd(store, started.Id);
            var detail = Step(stopped, "Land").Detail;

            stopped.State.ShouldBe(RunState.Failed);
            detail.ShouldNotBeNull();
            detail.ShouldContain("could not be checked, so nothing was published", Case.Sensitive);
            detail.ShouldContain("The disk went away.", Case.Sensitive);
            detail.ShouldNotContain("between its steps", Case.Sensitive);
            landing.WasAsked.ShouldBeFalse();
        });
    }

    /// <summary>
    /// A guard whose locked-files read always fails, or, at the allowed version, which lists
    /// <c>CLAUDE.md</c> as unallowed and then fails to read the version the person allowed.
    /// </summary>
    private sealed class UnreadableLockedFiles(Exception failure, bool atTheAllowedVersion = false) : ILockedFilesGuard
    {
        public Task<IReadOnlyList<string>> HeldAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<AllowedVersion> AllowedVersionAsync(
            string directory,
            Run run,
            string path,
            CancellationToken cancellationToken = default) =>
            atTheAllowedVersion ? throw failure : Task.FromResult(new AllowedVersion(null, false));

        public Task<IReadOnlyList<string>> UnallowedAsync(
            string directory,
            Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            atTheAllowedVersion ? Task.FromResult<IReadOnlyList<string>>(["CLAUDE.md"]) : throw failure;

        public Task RestoreAllowedAsync(
            string directory,
            Run run,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<string>> HeldByAsync(
            string directory,
            string commit,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task PutBackAsync(
            string directory,
            string revision,
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    [Fact]
    public async Task AnswerAsync_AllowForAHeldFileAtItsPause_CarriesOnAndLands()
    {
        // The Edit's commit held a locked file, and the end of the Check's round asks for it before
        // the Review runs; a loop's choice alone does not answer the file.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Edit"
                ? PretendSteps.Fine(step) with { Held = ["CLAUDE.md"] }
                : PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass });
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();
            var locked = new UnallowedFiles(["CLAUDE.md"]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .WithLockedFiles(locked)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decideAt = waiting.CurrentPosition!.Value;

            waiting.Steps[decideAt].Origin.ShouldBe(RunStepOrigin.LockedFiles);
            waiting.Steps[decideAt - 1].Kind.ShouldBe(RunStepKind.Check);
            steps.Ran.ShouldNotContain("Review");

            var refused = await coordinator.AnswerAsync(
                started.Id, "Go on.", DecideAnswer.ContinueWithoutResolution);

            refused!.Succeeded.ShouldBeFalse();

            locked.Files.Clear();

            var answer = await coordinator.AnswerAsync(
                started.Id,
                "Go on.",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow }]);

            answer!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[decideAt].Decision.ShouldBe(DecideAnswer.ContinueWithFeedback);
            finished.Steps[decideAt].Concerns!.ShouldContain(concern =>
                concern.File == "CLAUDE.md" && concern.Answer == DecideAnswer.Allow);
            steps.Ran.ShouldContain("Review");
            landing.WasAsked.ShouldBeTrue();

            await Cleared(coordinator, started.Id);
        });
    }
}
