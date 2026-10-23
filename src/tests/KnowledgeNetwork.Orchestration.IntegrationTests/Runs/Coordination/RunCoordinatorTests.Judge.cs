using System.Collections.Concurrent;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

public sealed partial class RunCoordinatorTests
{
    /// <summary>A judge that records every call a run makes and does nothing else.</summary>
    private sealed class RecordingJudge(
        Func<string, JudgeMoment, int, Task>? onRun = null,
        IReadOnlyList<JudgeQuestion>? asked = null,
        JudgeMoment? askAt = null,
        bool askOnce = false,
        int? askWhenFollowed = null,
        Func<string, int, AnswerReading>? reading = null) : IConflictJudge
    {
        private bool _askedOnce;

        public ConcurrentQueue<(string RunId, JudgeMoment Moment, int Followed, RunStepOrigin? Loop, int? Round)> Calls { get; } = new();

        /// <summary>The position of every decision whose answer the run asked to have read.</summary>
        public ConcurrentQueue<int> Readings { get; } = new();

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default)
        {
            Readings.Enqueue(decisionPosition);

            return Task.FromResult(reading?.Invoke(runId, decisionPosition) ?? AnswerReading.NotRead);
        }

        public async Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default)
        {
            Calls.Enqueue((runId, moment, followedPosition, round?.Loop, round?.Round));

            if (onRun is not null)
            {
                await onRun(runId, moment, followedPosition);
            }

            if (asked is null
                || (askAt is not null && moment != askAt)
                || (askWhenFollowed is not null && followedPosition != askWhenFollowed)
                || (askOnce && _askedOnce))
            {
                return [];
            }

            _askedOnce = true;

            return asked;
        }

        public void RemoveLeftoverFolders()
        {
        }
    }

    /// <summary>A judge that holds the session at one moment open until the test or a stopped token lets it go.</summary>
    /// <remarks>
    /// <paramref name="afterCancel"/> gives what a reading hands back when a stopped token cut it short,
    /// as a session that had already pressed its questions would; none means the token's exception.
    /// </remarks>
    private sealed class GatedJudge(
        JudgeMoment gateAt, Func<string, int, AnswerReading>? afterCancel = null) : IConflictJudge
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Started => _started.Task;

        public bool Cancelled { get; private set; }

        public void Release() => _release.TrySetResult();

        public async Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default)
        {
            if (gateAt != JudgeMoment.AfterAnswer)
            {
                return AnswerReading.NotRead;
            }

            _started.TrySetResult();

            try
            {
                await _release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;

                return afterCancel?.Invoke(runId, decisionPosition)
                    ?? throw new OperationCanceledException(cancellationToken);
            }

            return AnswerReading.NotRead;
        }

        public async Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default)
        {
            if (moment != gateAt)
            {
                return [];
            }

            _started.TrySetResult();

            try
            {
                await _release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;

                throw;
            }

            return [];
        }

        public void RemoveLeftoverFolders()
        {
        }
    }

    /// <summary>A judge that fails every session it is told to, and asks nothing everywhere else.</summary>
    private sealed class ThrowingJudge(JudgeMoment? throwAt = null, RunStepOrigin? loop = null) : IConflictJudge
    {
        public Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default)
        {
            if (throwAt is null
                || (moment == throwAt && (loop is null || round?.Loop == loop)))
            {
                throw new InvalidOperationException("The judge broke.");
            }

            return Task.FromResult<IReadOnlyList<JudgeQuestion>>([]);
        }

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default) =>
            throwAt is null || throwAt == JudgeMoment.AfterAnswer
                ? throw new InvalidOperationException("The judge broke.")
                : Task.FromResult(AnswerReading.NotRead);

        public void RemoveLeftoverFolders()
        {
        }
    }

    /// <summary>A judge that asks one new question at each round it is asked about.</summary>
    private sealed class AskingJudge : IConflictJudge
    {
        private int _asked;

        public Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default)
        {
            if (moment != JudgeMoment.AfterRound)
            {
                return Task.FromResult<IReadOnlyList<JudgeQuestion>>([]);
            }

            var number = Interlocked.Increment(ref _asked);

            return Task.FromResult<IReadOnlyList<JudgeQuestion>>([Question(number, number)]);
        }

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AnswerReading.NotRead);

        public void RemoveLeftoverFolders()
        {
        }
    }

    private static FixedOptions<JudgeOptions> Judging() =>
        new(new JudgeOptions { Agent = "claude", Model = "haiku" });

    /// <summary>
    /// The real judge, on the coordinator's own store, so its never-twice check reads the sessions
    /// the run actually wrote. Its agent presses done and nothing else.
    /// </summary>
    private static ConflictJudge RealJudge(SqliteRunStore store, TempFolder folder, IStepCommits? commits = null)
    {
        var server = new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };

        return new ConflictJudge(
            store,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            new PretendBriefs(),
            commits ?? new PretendCommits(),
            new PretendLockedFiles(),
            store,
            new TestAgentRegistry(ScriptedAgent.Judging(server, [])),
            new PretendAgentModels(PretendAgentModels.Claude, PretendAgentModels.Opencode),
            server,
            new FixedOptions<JudgeOptions>(new JudgeOptions { Agent = "claude", TimeLimitMinutes = 15 }),
            DataFolder.Resolve(folder.Path),
            TimeProvider.System,
            NullLogger<ConflictJudge>.Instance);
    }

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
                .WithJudgeOptions(Judging())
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
                .WithJudgeOptions(new FixedOptions<JudgeOptions>(new JudgeOptions { Agent = "" }))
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
                .WithJudgeOptions(new FixedOptions<JudgeOptions>(
                    new JudgeOptions { Agent = "claude", Model = "haiku" }))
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
                .WithJudgeOptions(new FixedOptions<JudgeOptions>(
                    new JudgeOptions { Agent = "claude", Model = "haiku", Effort = "high" }))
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
                .WithJudgeOptions(new FixedOptions<JudgeOptions>(
                    new JudgeOptions { Agent = "no-such-agent" }))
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
                .WithJudgeOptions(Judging())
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
                .WithJudgeOptions(Judging())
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
                .WithJudgeOptions(Judging())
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
    public async Task StartAsync_HeldLockedFile_JoinsTheRoundsPauseAfterItsSession()
    {
        await WithFreshStore(async store =>
        {
            var decideReached = false;
            var locked = new UnallowedFiles([]);

            var judge = new RecordingJudge((id, moment, followed) =>
            {
                if (moment == JudgeMoment.AfterRound && followed == 3)
                {
                    locked.Files.Add("CLAUDE.md");
                }

                if (moment == JudgeMoment.AfterRound)
                {
                    decideReached |= store.Find(id)!.Steps
                        .Any(step => step.Origin == RunStepOrigin.LockedFiles && step.StartedAt is not null);
                }

                return Task.CompletedTask;
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            var waiting = await WaitForDecide(store, started.Id);

            decideReached.ShouldBeFalse();
            judge.Calls.ShouldContain(call =>
                call.Moment == JudgeMoment.AfterRound && call.Followed == 3);
            waiting.Steps[waiting.CurrentPosition!.Value].Concerns!
                .ShouldContain(concern => concern.Kind == PauseConcernKind.LockedFiles
                    && concern.File == "CLAUDE.md");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AHeldFileAndAnAsk_AreOnePause()
    {
        await WithFreshStore(async store =>
        {
            var locked = new UnallowedFiles([]);

            var judge = new RecordingJudge(
                (id, moment, followed) =>
                {
                    if (moment == JudgeMoment.AfterRound && followed == 3)
                    {
                        locked.Files.Add("CLAUDE.md");
                    }

                    return Task.CompletedTask;
                },
                asked: [Question()],
                askAt: JudgeMoment.AfterRound,
                askOnce: true,
                askWhenFollowed: 3);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Origin.ShouldBe(RunStepOrigin.ConflictJudge);
            decision.Concerns!.Count.ShouldBe(2);
            decision.Concerns.ShouldContain(concern => concern.Kind == PauseConcernKind.JudgeQuestion);
            decision.Concerns.ShouldContain(concern => concern.Kind == PauseConcernKind.LockedFiles
                && concern.File == "CLAUDE.md");

            locked.Files.Clear();

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                [new HeldFileAnswer { File = "CLAUDE.md", Answer = DecideAnswer.Allow }]))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_JudgeThatFails_StillPausesForAHeldFile()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .WithJudge(new ThrowingJudge())
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.File == "CLAUDE.md");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TwoStepsChangingTheSameLockedFile_GiveOneConcern()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step is "Edit" or "Check"
                ? PretendSteps.Fine(step) with { Held = ["CLAUDE.md"] }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Concerns!.Count(concern => concern.Kind == PauseConcernKind.LockedFiles)
                .ShouldBe(1);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewFlagAndAQuestionAndAHeldFile_JoinOneDecisionWithThreeConcerns()
    {
        await WithFreshStore(async store =>
        {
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
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithLockedFiles(locked)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps[waiting.CurrentPosition!.Value];

            decision.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
            decision.Concerns!.Count.ShouldBe(3);
            decision.Concerns[0].Kind.ShouldBe(PauseConcernKind.ReviewerQuestion);
            decision.Concerns[0].Id.ShouldBe($"{decision.Id}.1");
            decision.Concerns[1].Kind.ShouldBe(PauseConcernKind.JudgeQuestion);
            decision.Concerns[1].Id.ShouldBe($"{decision.Id}.2");
            decision.Concerns[2].Kind.ShouldBe(PauseConcernKind.LockedFiles);
            decision.Concerns[2].Id.ShouldBe($"{decision.Id}.3");
            decision.Concerns[2].File.ShouldBe("CLAUDE.md");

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
                .WithRunOptions(new FixedOptions<RunOptions>(new RunOptions { ConflictRounds = 0 }))
                .WithBaseMerge(new PretendBaseMerge(["README.md"]))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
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

    [Fact]
    public async Task StartAsync_AtLandAHeldFileAndAResolveWithTriesLeft_PauseDirectlyBeforeTheResolveAfterTheSession()
    {
        await WithFreshStore(async store =>
        {
            var resolveWritten = false;
            var pauseWritten = false;

            var judge = new RecordingJudge((id, moment, _) =>
            {
                if (moment == JudgeMoment.AfterRound)
                {
                    var current = store.Find(id)!;

                    resolveWritten = current.Steps.Any(step =>
                        step.Name == "Resolve" && step.Origin == RunStepOrigin.LandLoop);
                    pauseWritten = current.Steps.Any(step =>
                        step.Origin == RunStepOrigin.LockedFiles && step.State == RunStepState.Waiting);
                }

                return Task.CompletedTask;
            });

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoBlockList())
                .WithBaseMerge(new PretendBaseMerge(["README.md"], []))
                .WithLockedFiles(new UnallowedFiles(["CLAUDE.md"]))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var at = waiting.CurrentPosition!.Value;
            var decision = waiting.Steps[at];

            decision.Origin.ShouldBe(RunStepOrigin.LockedFiles);
            decision.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.LockedFiles && concern.File == "CLAUDE.md");
            waiting.Steps[at + 1].Name.ShouldBe("Resolve");
            waiting.Steps[at + 1].Origin.ShouldBe(RunStepOrigin.LandLoop);
            resolveWritten.ShouldBeTrue();
            pauseWritten.ShouldBeFalse();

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
            judgeOptions: Judging());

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
            judgeOptions: Judging());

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
                .WithJudgeOptions(Judging())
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
                .WithJudgeOptions(Judging())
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
            judgeOptions: Judging());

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
            judgeOptions: Judging());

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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Holding.WaitAsync(TimeSpan.FromSeconds(10));

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            steps.Release();

            await WaitForEnd(store, started.Id);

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
                .WithJudgeOptions(Judging())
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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Waiting.WaitAsync(TimeSpan.FromSeconds(10));

            coordinator.Dispose();

            var stopped = await WaitUntil(store, started.Id, run => run.State.IsEnded());

            stopped.State.ShouldBe(RunState.Interrupted);
            judge.Calls.ShouldNotContain(call => call.Moment == JudgeMoment.AfterFailure);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_SilentStepStopped_RunsNoJudgeSession()
    {
        await WithFreshStore(async store =>
        {
            var events = new PretendEventHub();
            var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await steps.Running.WaitAsync(TimeSpan.FromSeconds(10));

            power.Pass(TimeSpan.FromMinutes(2));

            var stopped = await WaitUntil(store, started.Id, run => events.Closed.Contains(run.Id), clock);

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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            var stopped = await WaitUntil(store, started.Id, run => run.State.IsEnded());

            stopped.State.ShouldBe(RunState.Interrupted);
            judge.Calls.ShouldNotContain(call => call.Moment == JudgeMoment.AfterFailure);

            await coordinator.DiscardAsync(started.Id);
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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            var failed = await WaitUntil(store, started.Id, run => run.State == RunState.Failed);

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
            judgeOptions: Judging());

        run.State.ShouldBe(RunState.Finished);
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

    [Fact]
    public async Task StartAsync_RoundEndingAtTheWalkAndAtTheTrialMerge_WriteTheSamePauseShape()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoReviewList())
                .WithBaseMerge(new PretendBaseMerge(["README.md"], []))
                .WithJudge(new AskingJudge())
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var atTheWalk = await WaitForDecide(store, started.Id);
            var walkDecision = atTheWalk.Steps[atTheWalk.CurrentPosition!.Value];

            // The question reaches the pull request only when the pause is reached, so an update
            // carrying it is the one for this pause.
            pullRequests.Updated.ShouldNotBeEmpty();
            pullRequests.Updated[^1].Body.ShouldContain(Question().Question);

            var walkUpdates = pullRequests.Updated.Count;

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var atTheTrial = await WaitUntil(store, started.Id, run =>
                run.CurrentPosition is { } position
                && run.Steps[position].Name == LoopRules.DecisionName
                && run.Steps[position].Origin == RunStepOrigin.ConflictJudge
                && run.Steps[position].Id != walkDecision.Id
                && run.Steps[position].StartedAt is not null);

            var trialDecision = atTheTrial.Steps[atTheTrial.CurrentPosition!.Value];

            pullRequests.Updated.Count.ShouldBeGreaterThan(walkUpdates);
            pullRequests.Updated[^1].Body.ShouldContain(Question().Question);

            foreach (var decision in new[] { walkDecision, trialDecision })
            {
                decision.Origin.ShouldBe(RunStepOrigin.ConflictJudge);
                decision.StartedAt.ShouldNotBeNull();

                var concern = decision.Concerns!.ShouldHaveSingleItem();

                concern.Kind.ShouldBe(PauseConcernKind.JudgeQuestion);
                concern.Sentence.ShouldBe(Question().Question);
            }

            walkDecision.Concerns![0].Session.ShouldNotBe(trialDecision.Concerns![0].Session);
            walkDecision.Concerns[0].Place.ShouldNotBe(trialDecision.Concerns[0].Place);

            await Cleared(coordinator, started.Id);
        });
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
                .WithJudgeOptions(Judging());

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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await judge.Started.WaitAsync(TimeSpan.FromSeconds(10));

            (await coordinator.CancelAsync(started.Id))!.Succeeded.ShouldBeTrue();

            var cancelled = await WaitUntil(store, started.Id, run => run.State.IsEnded());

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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Failed);
            await judge.Started.WaitAsync(TimeSpan.FromSeconds(10));

            var retried = await coordinator.RetryAsync(started.Id);

            retried!.Succeeded.ShouldBeTrue(retried.Detail);
            judge.Cancelled.ShouldBeTrue();

            judge.Release();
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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Finished);
            await judge.Started.WaitAsync(TimeSpan.FromSeconds(10));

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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Finished);
            await judge.Started.WaitAsync(TimeSpan.FromSeconds(10));

            (await coordinator.MergeAsync(started.Id))!.Succeeded.ShouldBeTrue();

            judge.Cancelled.ShouldBeTrue();
            store.Find(started.Id).ShouldBeNull();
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
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());

            await WaitUntil(store, started.Id, run => run.State == RunState.Finished);
            await judge.Started.WaitAsync(TimeSpan.FromSeconds(10));

            var refused = await coordinator.CancelAsync(started.Id);

            refused!.Succeeded.ShouldBeFalse();

            (await coordinator.DiscardAsync(started.Id))!.Succeeded.ShouldBeTrue();
            judge.Cancelled.ShouldBeTrue();
        });
    }

    private static JudgeQuestion Question(int session = 1, int place = 0) => new()
    {
        Session = session,
        Place = place,
        Question = "Should the run go on?",
        Reason = "rule-gap",
        Seen = "The change ignores the card.",
        Evidence = "card.md:1",
    };

    [Fact]
    public async Task StartAsync_ReviewAsksForAnotherRound_AskPersonAddsADecisionBeforeTheFix()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);
            var at = waiting.Steps.ToList().IndexOf(decision);

            waiting.Steps[at + 1].Name.ShouldBe("Fix");
            decision.BlockPart.ShouldBe(RunStepBlockPart.Reviews);
            decision.Concerns.ShouldNotBeNull();
            decision.Concerns!.ShouldHaveSingleItem().Kind.ShouldBe(PauseConcernKind.JudgeQuestion);
            decision.Concerns![0].Id.ShouldBe($"{decision.Id}.1");
            decision.Concerns[0].Sentence.ShouldBe("Should the run go on?");

            (await coordinator.AnswerAsync(started.Id, "Carry on.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FailingCheckAndAnAsk_TheDecisionBeforeTheTestFixCarriesTheTestsPart()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 3);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Fail, CheckVerdict.Pass))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);
            var at = waiting.Steps.ToList().IndexOf(decision);

            waiting.Steps[at + 1].Name.ShouldBe("Fix");
            waiting.Steps[at + 1].Origin.ShouldBe(RunStepOrigin.ReviewLoop);
            decision.BlockPart.ShouldBe(RunStepBlockPart.Tests);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_PassingCheckAndAnAsk_TheDecisionBeforeTheWorkflowReviewCarriesNoPart()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 3);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Checking(CheckVerdict.Pass))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);
            var at = waiting.Steps.ToList().IndexOf(decision);

            waiting.Steps[at + 1].Kind.ShouldBe(RunStepKind.Review);
            waiting.Steps[at + 1].Origin.ShouldBe(RunStepOrigin.Workflow);
            decision.BlockPart.ShouldBeNull();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ReviewFlagAndAskPerson_JoinOneDecisionWithTwoConcerns()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(FlaggingOnce())
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ReviewLoop);

            decision.Concerns.ShouldNotBeNull();
            decision.Concerns!.Count.ShouldBe(2);
            decision.Concerns[0].Kind.ShouldBe(PauseConcernKind.ReviewerQuestion);
            decision.Concerns[0].Id.ShouldBe($"{decision.Id}.1");
            decision.Concerns[1].Kind.ShouldBe(PauseConcernKind.JudgeQuestion);
            decision.Concerns[1].Id.ShouldBe($"{decision.Id}.2");

            (await coordinator.AnswerAsync(started.Id, "Both answered.", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_BeforeLandAskPerson_AddsADecisionDirectlyBeforeLand()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(asked: [Question()], askAt: JudgeMoment.BeforeLand, askOnce: true);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);
            var at = waiting.Steps.ToList().IndexOf(decision);

            waiting.Steps[at + 1].Kind.ShouldBe(RunStepKind.Land);
            waiting.State.ShouldBe(RunState.Idle);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AskPersonBeforeAWorkflowStep_ContinueWithoutResolutionRunsIt()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(asked: [Question()], askAt: JudgeMoment.BeforeLand, askOnce: true);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.Last().Kind.ShouldBe(RunStepKind.Land);
            finished.Steps.Last().State.ShouldBe(RunStepState.Succeeded);

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AskPersonBeforeAReviewLoopFix_ContinueWithoutResolutionEndsTheLoop()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()], askAt: JudgeMoment.AfterRound, askOnce: true, askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);

            var answered = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution);

            answered!.Succeeded.ShouldBeTrue(answered.Detail);

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ReviewLoop);
            finished.Steps.Single(step => step.Id == decision.Id).EndedLoop.ShouldBe(RunStepOrigin.ReviewLoop);

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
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
                .WithJudgeOptions(Judging())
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
    public async Task StartAsync_JudgeThatThrows_AddsNoPause()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(new ThrowingJudge())
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_ARoundWithAStoredQuestion_AddsThePauseAStoppedToolNeverWrote()
    {
        await WithFreshStore(async store =>
        {
            var sessions = new StoredQuestions([AskedSession()]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(Reviewing(ReviewVerdict.Revise, ReviewVerdict.Pass))
                .WithJudge(new RecordingJudge())
                .WithJudgeSessions(sessions)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);

            decision.Concerns.ShouldNotBeNull();
            decision.Concerns!.ShouldHaveSingleItem().Kind.ShouldBe(PauseConcernKind.JudgeQuestion);
            decision.Concerns[0].Sentence.ShouldBe(Question().Question);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AtLandWithAStoredQuestion_AddsThePauseBeforeLand()
    {
        await WithFreshStore(async store =>
        {
            var sessions = new StoredQuestions([AskedSession()]);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoBlockList())
                .WithJudge(new RecordingJudge())
                .WithJudgeSessions(sessions)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);
            var at = waiting.Steps.ToList().IndexOf(decision);

            waiting.Steps[at + 1].Kind.ShouldBe(RunStepKind.Land);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);
            await WaitUntilNoPassUnderWay(coordinator);

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AfterSuccess_AskPersonAddsNoPause()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(asked: [Question()], askAt: JudgeMoment.AfterSuccess);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AfterFailure_AskPersonAddsNoPause()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(asked: [Question()], askAt: JudgeMoment.AfterFailure);

            var steps = new PretendSteps(step => step == "Edit"
                ? new AgentStepResult
                {
                    Succeeded = false,
                    Detail = "The edit step failed: the agent said nothing.",
                }
                : PretendSteps.Fine(step));

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var failed = await WaitForEnd(store, started.Id);

            failed.State.ShouldBe(RunState.Failed);
            failed.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.ConflictJudge);

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_AConflictingTrialAndAnAsk_PutsTheDecisionBeforeTheResolve()
    {
        await WithFreshStore(async store =>
        {
            var judge = new RecordingJudge(
                asked: [Question()],
                askAt: JudgeMoment.AfterRound,
                askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(step => step == "Check"
                    ? PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass }
                    : step == "Review"
                        ? PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass }
                        : PretendSteps.Fine(step)))
                .WithBaseMerge(new PretendBaseMerge(["README.md"], []))
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);
            var at = waiting.Steps.ToList().IndexOf(decision);

            waiting.Steps[at + 1].Name.ShouldBe("Resolve");
            waiting.Steps[at + 1].Origin.ShouldBe(RunStepOrigin.LandLoop);
            waiting.CurrentPosition.ShouldBe(at);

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
                .WithJudgeOptions(Judging())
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
                .WithJudgeOptions(Judging())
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
                .WithJudgeOptions(Judging())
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

    [Fact]
    public async Task StartAsync_ConflictBeforeLand_ContinueWithoutResolutionLandsWithAConflict()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var judge = new RecordingJudge(
                asked: [Question()],
                askAt: JudgeMoment.AfterRound,
                askWhenFollowed: 4);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(step => step == "Check"
                    ? PretendSteps.Fine(step) with { CheckVerdict = CheckVerdict.Pass }
                    : step == "Review"
                        ? PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass }
                        : PretendSteps.Fine(step)))
                .WithBaseMerge(new PretendBaseMerge(["README.md"], []))
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            pullRequests.Updated.Select(update => update.Body).Any(body =>
                body.Contains("Landed with a conflict", StringComparison.Ordinal)).ShouldBeTrue();

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_FailingLandCheckAndAnAsk_ContinueWithoutResolutionContinuesWithoutAPassingCheck()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();
            var landChecks = 0;
            var steps = new ShapedSteps((run, position) =>
            {
                var step = run.Steps[position];

                if (step is { Kind: RunStepKind.Check, Origin: RunStepOrigin.LandLoop })
                {
                    landChecks++;

                    return landChecks == 1
                        ? new AgentStepResult
                        {
                            Succeeded = false,
                            Detail = "The check step failed: the resolution broke the build.",
                            Commit = "abcdef1234567890",
                            CheckVerdict = CheckVerdict.Fail,
                        }
                        : PretendSteps.Fine(step.Name) with { CheckVerdict = CheckVerdict.Pass };
                }

                return step.Kind == RunStepKind.Check
                    ? PretendSteps.Fine(step.Name) with { CheckVerdict = CheckVerdict.Pass }
                    : PretendSteps.Fine(step.Name);
            });

            var judge = new RecordingJudge(
                asked: [Question()],
                askAt: JudgeMoment.AfterRound,
                askWhenFollowed: 6);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithBaseMerge(new PretendBaseMerge(["README.md"], []))
                .WithPullRequests(pullRequests)
                .WithJudge(judge)
                .WithJudgeSessions(store)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decision = waiting.Steps.Single(step => step.Origin == RunStepOrigin.ConflictJudge);
            decision.ForACheck.ShouldBeNull();

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithoutResolution))!
                .Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);

            pullRequests.Updated.Select(update => update.Body).Any(body =>
                body.Contains("Continued without a passing check", StringComparison.Ordinal)).ShouldBeTrue();

            await WaitUntilNoPassUnderWay(coordinator);
            await Cleared(coordinator, started.Id);
        });
    }

    private static JudgeSession AskedSession(int number = 1) => new()
    {
        RunId = "stored",
        Number = number,
        Moment = JudgeMoment.AfterRound,
        StepId = 1,
        StepAttempt = 1,
        StartedAt = DateTimeOffset.UnixEpoch,
        Agent = "claude",
        Outcome = JudgeSessionOutcome.Done,
        Situations =
        [
            new JudgeSituation
            {
                Criterion = Question().Reason,
                Seen = Question().Seen,
                Evidence = Question().Evidence,
                WrittenBy = "judge",
                Asked = true,
                Question = Question().Question,
            },
        ],
    };

    /// <summary>The stored sessions a tool stopped before writing its pause left behind.</summary>
    private sealed class StoredQuestions(IReadOnlyList<JudgeSession> sessions) : IJudgeSessions
    {
        public int Begin(JudgeSessionStart start) => throw new NotSupportedException();

        public void Complete(string runId, int number, JudgeSessionEnd end) => throw new NotSupportedException();

        public bool Has(string runId, JudgeMoment moment, int stepId, int attempt) => false;

        public IReadOnlyList<JudgeSession> Of(string runId) => sessions;

        public void DropUnfinished()
        {
        }
    }
}
