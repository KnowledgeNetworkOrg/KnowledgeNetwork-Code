using System.Collections.Concurrent;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class RunCoordinatorJudgeTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_LockedFileHeldBeforeLand_RunsNoBeforeLandSessionUntilAllowed()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles(["CLAUDE.md"]);
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.Steps.Any(step => step.Origin == RunStepOrigin.LockedFiles).ShouldBeTrue();

            // The pause that asks for the file comes before Land, so its moment has not come.
            judge.Calls.ShouldNotContain(call => call.Moment == JudgeMoment.BeforeLand);

            locked.Files.Clear();

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow }]))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Calls.Count(call => call.Moment == JudgeMoment.BeforeLand).ShouldBe(1);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_RunWithNoJudgePick_RunsNoJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge();

            var coordinator = new RunCoordinatorBuilder(store)
                .WithJudge(judge)
                .WithHowARunGoes(HowARunGoesSource(HowARunGoes.ShippedDefault with { Judge = null }))
                .Build();

            var run = await coordinator.StartAsync(Request());

            await WaitUntilNoPassUnderWay(coordinator);

            judge.Calls.ShouldBeEmpty();
            store.Find(run.Id)!.Judge.ShouldBeNull();
        });
    }

    [Fact]
    public async Task StartAsync_RunWithAJudge_RecordsThePickAndJudgesAtLandAndSuccess()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge();

            var coordinator = new RunCoordinatorBuilder(store)
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var run = await coordinator.StartAsync(Request());

            await WaitUntilNoPassUnderWay(coordinator);

            var stored = store.Find(run.Id)!;

            stored.Judge.ShouldNotBeNull();
            stored.Judge!.Agent.ShouldBe("claude");
            stored.Judge.Model.ShouldBe("haiku");

            judge.Calls.Any(call =>
                call.RunId == run.Id && call.Moment == JudgeMoment.BeforeLand).ShouldBeTrue();
            judge.Calls.Any(call =>
                call.RunId == run.Id && call.Moment == JudgeMoment.AfterSuccess).ShouldBeTrue();
        });
    }

    [Fact]
    public async Task StartAsync_RunWithAJudgeEffort_StoresTheEffortOnTheRun()
    {
        await WithFreshStore(async store =>
        {
            var coordinator = new RunCoordinatorBuilder(store)
                .WithJudge(new RecordingJudge())
                .WithHowARunGoes(HowARunGoesSource(HowARunGoes.ShippedDefault with
                {
                    Judge = new RolePick { Agent = "claude", Model = "haiku", Effort = "high" },
                }))
                .Build();

            var run = await coordinator.StartAsync(Request());

            await WaitUntilNoPassUnderWay(coordinator);

            store.Find(run.Id)!.Judge!.Effort.ShouldBe("high");
        });
    }

    [Fact]
    public async Task StartAsync_AnAgentThisToolCannotRun_StoresNoJudgeAndStillStarts()
    {
        await WithFreshStore(async store =>
        {
            var coordinator = new RunCoordinatorBuilder(store)
                .WithJudge(new RecordingJudge())
                .WithHowARunGoes(HowARunGoesSource(HowARunGoes.ShippedDefault with
                {
                    Judge = new RolePick { Agent = "no-such-agent" },
                }))
                .Build();

            var run = await coordinator.StartAsync(Request());

            await WaitUntilNoPassUnderWay(coordinator);

            run.Judge.ShouldBeNull();
            store.Find(run.Id)!.Judge.ShouldBeNull();
        });
    }

    [Fact]
    public async Task StartAsync_ReviewAsksForAnotherRound_RunsOneSessionBeforeTheFix()
    {
        await WithFreshStore(async store =>
        {
            var nextStarted = new ConcurrentQueue<(int Followed, bool Started)>();

            var judge = new RecordingJudge((id, moment, followed) =>
            {
                if (moment == JudgeMoment.AfterRound)
                {
                    var current = store.Find(id)!;

                    nextStarted.Enqueue((
                        followed,
                        followed + 1 < current.Steps.Count
                            && current.Steps[followed + 1].StartedAt is not null));
                }

                return Task.CompletedTask;
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Calls.ShouldContain(call =>
                call.Moment == JudgeMoment.AfterRound && call.Followed == 4 && call.Loop == RunStepOrigin.ReviewLoop);

            nextStarted.ShouldContain(entry => entry.Followed == 4 && !entry.Started);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewAsksThePerson_RunsOneSessionBeforeTheDecisionIsReached()
    {
        await WithFreshStore(async store =>
        {
            var decideReached = false;

            var judge = new RecordingJudge((id, moment, _) =>
            {
                if (moment == JudgeMoment.AfterRound)
                {
                    decideReached |= store.Find(id)!.Steps
                        .Any(step => step.Name == "Decide" && step.StartedAt is not null);
                }

                return Task.CompletedTask;
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            decideReached.ShouldBeFalse();
            judge.Calls.ShouldContain(call =>
                call.Moment == JudgeMoment.AfterRound && call.Followed == 4);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_CheckAsksForAFix_RunsOneSessionBeforeTheFix()
    {
        await WithFreshStore(async store =>
        {
            var startedBeforeJudge = false;

            var judge = new RecordingJudge((id, moment, followed) =>
            {
                if (moment == JudgeMoment.AfterRound && followed == 3)
                {
                    var current = store.Find(id)!;

                    startedBeforeJudge = followed + 1 < current.Steps.Count
                        && current.Steps[followed + 1].StartedAt is not null;
                }

                return Task.CompletedTask;
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail, CheckVerdict.Pass))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Calls.ShouldContain(call =>
                call.Moment == JudgeMoment.AfterRound && call.Followed == 3);
            startedBeforeJudge.ShouldBeFalse();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_PlanEditAndPlanReviewWithoutABound_RunNoSessionAfterARound()
    {
        var judge = new RecordingJudge();

        var run = await RunToCompletion(
            Reviewing(ReviewVerdict.Pass),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Review, Name = "Review", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
            judge: judge,
            howARunGoes: Judging());

        run.State.ShouldBe(RunState.Finished);
        judge.Calls.ShouldNotContain(call => call.Moment == JudgeMoment.AfterRound);
    }

    [Fact]
    public async Task StartAsync_ReviewPassesDirectlyBeforeLand_RunsNoRoundSessionAfterItAndOneBeforeLand()
    {
        // The Check before it ended a round of its own, and the Review changed nothing with Land next,
        // so the session before Land is its round.
        var judge = new RecordingJudge();

        var run = await RunToCompletion(
            Reviewing(ReviewVerdict.Pass),
            workflows: new ListSource(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new() { Kind = RunStepKind.Plan, Name = "Plan", Performer = RunPerformer.Agent },
                new() { Kind = RunStepKind.Edit, Name = "Edit", Performer = RunPerformer.Agent },
                new()
                {
                    Kind = RunStepKind.Review,
                    Name = "Review",
                    Performer = RunPerformer.Agent,
                    MaxFixes = Workflow.DefaultMaxFixes,
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
            judge: judge,
            howARunGoes: Judging());

        run.State.ShouldBe(RunState.Finished);
        judge.Calls.Where(call => call.Moment == JudgeMoment.AfterRound).Select(call => call.Followed).ShouldBe([3]);
        judge.Calls.Count(call => call.Moment == JudgeMoment.BeforeLand).ShouldBe(1);
    }

    [Fact]
    public async Task StartAsync_ConflictingTrial_RunsOneLandRoundSessionAfterItsChangeIsWritten()
    {
        await WithFreshStore(async store =>
        {
            var resolveWasWritten = false;

            var judge = new RecordingJudge((id, moment, followed) =>
            {
                if (moment == JudgeMoment.AfterRound && followed == 4)
                {
                    var current = store.Find(id)!;

                    resolveWasWritten = current.Steps
                        .Any(step => step.Name == "Resolve" && step.Origin == RunStepOrigin.LandLoop);
                }

                return Task.CompletedTask;
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(step => step == "Check"
                    ? PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass }
                    : step == "Review"
                        ? PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass }
                        : PretendSteps.Fine(step)))
                .WithBaseMerge(new PretendBaseMerge(["README.md"], []))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            var trial = judge.Calls.Single(call => call.Moment == JudgeMoment.AfterRound && call.Followed == 4);

            // The trial is the Land loop's first round, whatever round the step before it was in.
            trial.Loop.ShouldBe(RunStepOrigin.LandLoop);
            trial.Round.ShouldBe(1);
            resolveWasWritten.ShouldBeTrue();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_LandContinuedWithoutResolution_RunsOneBeforeLandSessionAndNoTrial()
    {
        await WithFreshStore(async store =>
        {
            var baseMerge = new PretendBaseMerge(["README.md"]);
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithBaseMerge(baseMerge)
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);

            var trials = baseMerge.Trials;

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            baseMerge.Trials.ShouldBe(trials);
            judge.Calls.Count(call => call.Moment == JudgeMoment.BeforeLand).ShouldBe(1);

            await Discarded(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_StepFails_RunsOneAfterFailureSession()
    {
        var judge = new RecordingJudge();

        var run = await RunToCompletion(
            new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The edit step failed: the agent said nothing.",
                }
                : PretendSteps.Fine(step)),
            judge: judge,
            howARunGoes: Judging());

        run.State.ShouldBe(RunState.Failed);
        judge.Calls.ShouldContain(call =>
            call.Moment == JudgeMoment.AfterFailure && call.Followed == 2);
        judge.Calls.Count(call => call.Moment == JudgeMoment.AfterFailure).ShouldBe(1);
    }

    [Fact]
    public async Task StartAsync_LandCouldNotPublish_RunsOneAfterFailureSession()
    {
        var judge = new RecordingJudge();

        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            new PretendLanding(new LandingResult
            {
                Succeeded = false,
                Detail = "The work could not be published.",
            }),
            judge: judge,
            howARunGoes: Judging());

        run.State.ShouldBe(RunState.Failed);
        judge.Calls.ShouldContain(call =>
            call.Moment == JudgeMoment.AfterFailure && call.Followed == run.Steps.Count - 1);
    }

    [Fact]
    public async Task StartAsync_CancelledRun_RunsNoJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var steps = new HeldSteps("Edit");
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            steps.Release();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Calls.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_DiscardedRun_RunsNoEndOfRunJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitForDecide(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);

            judge.Calls.ShouldNotContain(call =>
                call.Moment == JudgeMoment.AfterSuccess || call.Moment == JudgeMoment.AfterFailure);
        });
    }

    [Fact]
    public async Task StartAsync_InterruptedRun_RunsNoJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var steps = new WaitingSteps(store, "Edit");
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TestWaits.StuckAfter);

            coordinator.Dispose();

            var stopped = await WaitUntil(store, started.Id, run => run.State.IsEnded());

            stopped.State.ShouldBe(RunState.Interrupted);
            judge.Calls.ShouldNotContain(call => call.Moment == JudgeMoment.AfterFailure);

            await Rested(store.AllWorkUnderWay());
        });
    }

    [Fact]
    public async Task StartAsync_SilentStepStopped_RunsNoJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var clock = new WaitedOnClock();
            var power = new PretendMachinePower();
            var steps = new SilentSteps(events, silent: "Edit");
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithEvents(events)
                .WithRunOptions(Silence(note: 1, stop: 2))
                .WithPower(power)
                .WithTime(clock)
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Running.WaitAsync(TestWaits.StuckAfter);

            power.Pass(TimeSpan.FromMinutes(2));

            var stopped = await WaitForClose(store, started.Id, events, clock);

            stopped.State.ShouldBe(RunState.Interrupted);
            judge.Calls.ShouldNotContain(call => call.Moment == JudgeMoment.AfterFailure);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AllowanceEnding_RunsNoJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge();

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "Interrupted because the account's allowance ran out.",
                    Outcome = AgentOutcome.OutOfAllowance,
                }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoReviewList())
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => run.State.IsEnded());

            stopped.State.ShouldBe(RunState.Interrupted);
            judge.Calls.ShouldNotContain(call => call.Moment == JudgeMoment.AfterFailure);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FailureAtPrepare_RunsNoJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithWorkspaces(new RefusingWorkspaces("The repository could not be copied."))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            var failed = await WaitForEnd(store, started.Id);

            failed.State.ShouldBe(RunState.Failed);
            judge.Calls.ShouldBeEmpty();
        });
    }

    [Fact]
    public async Task StartAsync_JudgeThatThrows_TheRunStillFinishes()
    {
        var run = await RunToCompletion(
            new PretendSteps(PretendSteps.Fine),
            judge: new ThrowingJudge(),
            howARunGoes: Judging());

        run.State.ShouldBe(RunState.Finished);
    }

    [Fact]
    public async Task StartAsync_JudgeThatFails_StillPausesForAHeldFile()
    {
        await WithFreshStore(async store =>
        {
            var judge = new ThrowingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.File == "CLAUDE.md");
            judge.Throws.ShouldBeGreaterThan(0);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AtLandAConflictingTrialAQuestionAndAHeldFile_AreOnePause()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoBlockList())
                .WithBaseMerge(new PretendBaseMerge(["README.md"]))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithHowARunGoes(HowARunGoesSource(HowARunGoes.ShippedDefault with
                {
                    Judge = new RolePick { Agent = "claude", Model = "haiku" },
                    ConflictRounds = 0,
                }))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Concerns!.Count.ShouldBe(3);
            decision.Concerns.ShouldContain(concern => concern.Kind == PauseConcernKind.LoopReason);
            decision.Concerns.ShouldContain(concern => concern.Kind == PauseConcernKind.JudgeQuestion);
            decision.Concerns.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.File == "CLAUDE.md");

            await Cleared(coordinator, started.Id);
        });
    }

    [Theory]
    [InlineData(JudgeMoment.AfterRound, RunStepOrigin.ReviewLoop)]
    [InlineData(JudgeMoment.AfterRound, RunStepOrigin.LandLoop)]
    [InlineData(JudgeMoment.BeforeLand, null)]
    [InlineData(JudgeMoment.AfterSuccess, null)]
    [InlineData(JudgeMoment.AfterFailure, null)]
    public async Task StartAsync_JudgeThatThrowsAtEachMoment_TheRunCarriesOnAsWithoutAJudge(
        JudgeMoment moment, RunStepOrigin? loop)
    {
        var (withThrow, warnings) = await RunJourney(
            moment, loop, new ThrowingJudge(moment, loop), new RecordingLoggerFactory());
        var (withoutThrow, _) = await RunJourney(moment, loop, null, new RecordingLoggerFactory());

        withThrow.State.ShouldBe(withoutThrow.State);
        withThrow.Steps.Select(step => step.Kind).ShouldBe(withoutThrow.Steps.Select(step => step.Kind));

        warnings.ShouldContain(message => message.Contains($"at {moment}", StringComparison.Ordinal));

        foreach (var other in Enum.GetValues<JudgeMoment>().Where(one => one != moment))
        {
            warnings.ShouldNotContain(message => message.Contains($"at {other}", StringComparison.Ordinal));
        }
    }

    private static RunCoordinatorBuilder JourneyBuilder(
        RunCoordinatorBuilder builder, JudgeMoment moment, RunStepOrigin? loop)
    {
        if (moment == JudgeMoment.AfterFailure)
        {
            return builder.WithAgentSteps(new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The edit step failed: the agent said nothing.",
                }
                : PretendSteps.Fine(step)));
        }

        if (moment == JudgeMoment.AfterRound && loop == RunStepOrigin.LandLoop)
        {
            return builder
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoBlockList())
                .WithBaseMerge(new PretendBaseMerge(["README.md"], []));
        }

        return moment == JudgeMoment.AfterRound
            ? builder.WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
            : builder.WithAgentSteps(new PretendSteps(PretendSteps.Fine));
    }

    private static async Task<(Run Run, IReadOnlyList<string> Warnings)> RunJourney(
        JudgeMoment moment, RunStepOrigin? loop, IConflictJudge? judge, RecordingLoggerFactory factory)
    {
        Run? run = null;

        await WithFreshStore(async store =>
        {
            var builder = JourneyBuilder(
                    new RunCoordinatorBuilder(store).WithLoggerFactory(factory),
                    moment,
                    loop)
                .WithHowARunGoes(Judging());

            if (judge is not null)
            {
                builder = builder.WithJudge(judge);
            }

            using var coordinator = builder.Build();
            var started = await coordinator.StartAsync(Request());

            run = await WaitForEnd(store, started.Id);
        });

        return (
            run!,
            [.. factory.Entries
                .Where(entry => entry.Level == LogLevel.Warning
                    && entry.Message.Contains("could not run its conflict judge at", StringComparison.Ordinal))
                .Select(entry => entry.Message)]);
    }

    [Fact]
    public async Task CancelAsync_DuringARoundSession_StopsTheSessionAndCancelsTheRun()
    {
        await WithFreshStore(async store =>
        {
            var judge = new GatedJudge(JudgeMoment.AfterRound);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Pass))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await judge.Started.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            cancelled.State.ShouldBe(RunState.Cancelled);
            judge.Cancelled.ShouldBeTrue();
        });
    }

    [Fact]
    public async Task RetryAsync_DuringAnAfterFailureSession_StopsItAndRetries()
    {
        await WithFreshStore(async store =>
        {
            var judge = new GatedJudge(JudgeMoment.AfterFailure);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(step => step == "Edit"
                    ? new AgentStepResult
                    {
                        Succeeded = false,
                        Detail = "The edit step failed: the agent said nothing.",
                    }
                    : PretendSteps.Fine(step)))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Failed);
            await judge.Started.WaitAsync(TestWaits.StuckAfter);

            var retried = await coordinator.RetryAsync(started.Id);

            retried!.Succeeded.ShouldBeTrue(retried.Detail);
            judge.Cancelled.ShouldBeTrue();

            judge.Release();

            await Rested(store.AllWorkUnderWay());
        });
    }

    [Fact]
    public async Task DiscardAsync_DuringAnAfterSuccessSession_StopsItAndDiscards()
    {
        await WithFreshStore(async store =>
        {
            var judge = new GatedJudge(JudgeMoment.AfterSuccess);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Finished);
            await judge.Started.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.DiscardAsync(started.Id))!.Succeeded.ShouldBeTrue();

            judge.Cancelled.ShouldBeTrue();
            store.Find(started.Id).ShouldBeNull();
        });
    }

    [Fact]
    public async Task MergeAsync_DuringAnAfterSuccessSession_StopsItAndMerges()
    {
        await WithFreshStore(async store =>
        {
            var judge = new GatedJudge(JudgeMoment.AfterSuccess);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Finished);
            await judge.Started.WaitAsync(TestWaits.StuckAfter);

            (await coordinator.MergeAsync(started.Id))!.Succeeded.ShouldBeTrue();

            judge.Cancelled.ShouldBeTrue();
            store.Find(started.Id).ShouldBeNull();

            await Rested(store.AllWorkUnderWay());
        });
    }

    [Fact]
    public async Task CancelAsync_DuringAnAfterSuccessSession_IsRefused()
    {
        await WithFreshStore(async store =>
        {
            var judge = new GatedJudge(JudgeMoment.AfterSuccess);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Finished);
            await judge.Started.WaitAsync(TestWaits.StuckAfter);

            var refused = await coordinator.CancelAsync(started.Id);

            refused!.Succeeded.ShouldBeFalse();

            (await coordinator.DiscardAsync(started.Id))!.Succeeded.ShouldBeTrue();
            judge.Cancelled.ShouldBeTrue();
        });
    }

    [Fact]
    public async Task StartAsync_AskPersonPauseThenResume_BringsTheSamePauseBack()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Pause))!.Succeeded.ShouldBeTrue();

            store.Find(started.Id)!.State.ShouldBe(RunState.Paused);

            (await coordinator.ResumeAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var resumed = store.Find(started.Id)!;

            resumed.State.ShouldBe(RunState.Idle);
            resumed.Steps.Single(step => step.Id == decision.Id).State.ShouldBe(RunStepState.Waiting);
            resumed.Steps.Single(step => step.Id == decision.Id).Concerns.ShouldNotBeNull();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AnAnsweredPauseBeforeLand_RunsTheBeforeLandSessionAgain()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.BeforeLand, askOnce: true);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            judge.Calls.Count(call => call.Moment == JudgeMoment.BeforeLand).ShouldBe(2);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_JudgeDecisionOverAReviewFix_ContinueWithoutResolutionNamesTheLeftFindings()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var commits = new WordsCommits((_, path) => path.Contains("review", StringComparison.OrdinalIgnoreCase)
                ? "Must fix:\n1. src/Reader.cs:2 does not buffer."
                : "");
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithCommits(commits)
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            pullRequests.Updated.Select(update => update.Body).Any(body =>
                body.Contains("Continued with open findings", StringComparison.Ordinal)
                && body.Contains("does not buffer", StringComparison.Ordinal)).ShouldBeTrue();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewHeldALockedFileAndAsked_ContinueWithoutResolutionEndsTheReviewLoop()
    {
        await WithFreshStore(async store =>
        {
            var reviews = 0;
            var steps = new PretendSteps(step => step == "Review"
                ? reviews++ == 0
                    ? PretendSteps.Fine(step) with
                    {
                        Verdict = ReviewVerdict.Revise,
                        Held = ["CLAUDE.md"],
                    }
                    : PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass }
                : PretendSteps.Fine(step));

            var locked = new UnallowedFiles([]);

            var judge = new RecordingJudge(
                (id, moment, followed) =>
                {
                    if (moment == JudgeMoment.AfterRound && followed == 4)
                    {
                        locked.Files.Add("CLAUDE.md");
                    }

                    return Task.CompletedTask;
                },
                asked: [Question()],
                askAt: JudgeMoment.AfterRound,
                askOnce: true,
                askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.File == "CLAUDE.md");

            locked.Files.Clear();

            var answered = await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithoutResolution,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow }]);

            answered!.Succeeded.ShouldBeTrue(answered.Detail);

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ReviewLoop);
            finished.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge)
                .EndedLoop.ShouldBe(RunStepOrigin.ReviewLoop);

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

}
