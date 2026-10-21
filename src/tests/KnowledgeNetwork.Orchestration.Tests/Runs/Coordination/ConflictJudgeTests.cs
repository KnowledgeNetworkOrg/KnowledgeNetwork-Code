using System.Text.Json;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Buttons;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.Settings;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

public sealed class ConflictJudgeTests
{
    [Fact]
    public async Task RunAsync_ASessionDone_WritesAReportFileAndCompletesItsRow()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, server, _) = Make(folder, buttons => ScriptedAgent.Judging(
            buttons,
            [("claimed-fixed", "A fix said fixed and the finding returned.", "words/003-fix.md", null)]));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var report = SingleReport(folder);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(report));

        json.RootElement.GetProperty("formatVersion").GetInt32().ShouldBe(1);
        json.RootElement.GetProperty("runId").GetString().ShouldBe(run.Id);
        json.RootElement.GetProperty("moment").GetString().ShouldBe("afterRound");
        json.RootElement.GetProperty("outcome").GetString().ShouldBe("done");
        json.RootElement.GetProperty("numbers").GetProperty("openFindings").ValueKind.ShouldBe(JsonValueKind.Null);

        var situations = json.RootElement.GetProperty("situations");

        situations.GetArrayLength().ShouldBe(1);
        situations[0].GetProperty("criterion").GetString().ShouldBe("claimed-fixed");
        situations[0].GetProperty("writtenBy").GetString().ShouldBe("judge");
        situations[0].GetProperty("asked").GetBoolean().ShouldBeFalse();

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Outcome.ShouldBe(JudgeSessionOutcome.Done);
        row.Situations.ShouldHaveSingleItem().Criterion.ShouldBe("claimed-fixed");

        // Each session's cost is #440's, so the row leaves it empty even when the agent reported one.
        row.Turns.ShouldBeNull();
        row.DurationMs.ShouldBeNull();
        row.SizeInDollars.ShouldBeNull();
        row.InputTokens.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_SessionThatNeverPressedDone_KeepsWhatItPressedAndWritesDidNotRun()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(
            buttons,
            [("flag-again", "The same flag returned.", "words/004-review.md", null)],
            done: false));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Outcome.ShouldBe(JudgeSessionOutcome.DidNotRun);
        row.Situations.Select(situation => situation.Criterion)
            .ShouldBe(["flag-again", JudgeCriteria.DidNotRun]);
        row.Situations.Last().Seen.ShouldBe("The session ended without pressing done.");
    }

    [Fact]
    public async Task RunAsync_ASessionThatFails_WritesTheReason()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, _ => ScriptedAgent.ThatCannotStart("no cli"));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var situation = store.Of(run.Id).ShouldHaveSingleItem().Situations.ShouldHaveSingleItem();

        situation.Criterion.ShouldBe(JudgeCriteria.DidNotRun);
        situation.Seen.ShouldContain("The session failed:", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_ASessionAlreadyRun_DoesNotRunAgain()
    {
        using var folder = new TempFolder("kn-judge-");
        var calls = 0;
        var (judge, store, _, _) = Make(folder, buttons =>
        {
            calls++;

            return ScriptedAgent.Judging(buttons, []);
        });
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);
        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        calls.ShouldBe(1);
        store.Of(run.Id).Count.ShouldBe(1);
    }

    [Fact]
    public async Task RunAsync_SessionThatLeavesFiles_CommitsThemApartAndNamesTheLockedOne()
    {
        using var folder = new TempFolder("kn-judge-");
        var commits = new LeftFiles();
        var guard = new HeldFiles(["CLAUDE.md"]);
        var (judge, store, _, _) = Make(
            folder,
            buttons => ScriptedAgent.Judging(buttons, []),
            commits,
            guard);
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        commits.Written.ShouldNotBeNull();
        commits.Written!.Subject.ShouldContain("Left by the conflict judge, session 1", Case.Sensitive);
        commits.Written.Trailers.ShouldContain(pair => pair.Key == "Judge-Session" && pair.Value == "1");
        commits.Written.Trailers.ShouldNotContain(pair => pair.Key == "Step-Id");
        guard.PutBack.ShouldBe(["CLAUDE.md"]);

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.FilesLeft.ShouldBe(["src/A.cs"]);
        row.FilesPutBack.ShouldBe(["CLAUDE.md"]);
        row.Situations.ShouldContain(situation => situation.Criterion == "reader-edited");
    }

    [Fact]
    public async Task RunAsync_TheJudgeFolder_HoldsThePageWordsCardAndChangeAndIsRemoved()
    {
        using var folder = new TempFolder("kn-judge-");
        var held = new List<string>();

        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            held = [.. Directory.EnumerateFiles(request.WorkingDirectory, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(request.WorkingDirectory, file))];

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        held.ShouldContain("card.md");
        held.ShouldContain("change.diff");
        held.Any(path => path.StartsWith(Path.Combine(".kncode", "runs"), StringComparison.OrdinalIgnoreCase))
            .ShouldBeTrue();
        held.Any(path => path.EndsWith("003-fix-claude.md", StringComparison.OrdinalIgnoreCase)).ShouldBeTrue();

        var runFolder = Path.Combine(folder.Path, "judge", run.Id);

        (!Directory.Exists(runFolder) || !Directory.EnumerateDirectories(runFolder).Any()).ShouldBeTrue();
    }

    [Fact]
    public async Task RunAsync_ALaunchedSession_IsGivenTheFolderPromptModelTimeLimitAndButtons()
    {
        using var folder = new TempFolder("kn-judge-");
        AgentRunRequest? asked = null;

        var (judge, store, _, _) = Make(folder, buttons => new ScriptedAgent(request =>
        {
            asked = request;

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        asked.ShouldNotBeNull();
        asked.WorkingDirectory.ShouldBe(Path.Combine(folder.Path, "judge", run.Id, "1"));
        asked.Model.ShouldBe("haiku");
        asked.Timeout.ShouldBe(TimeSpan.FromMinutes(15));
        asked.ButtonsAddress.ShouldNotBeNullOrWhiteSpace();
        asked.Prompt.ShouldContain("not one of the run's steps", Case.Sensitive);
        asked.Prompt.ShouldNotContain("Your task is", Case.Sensitive);
        asked.Prompt.ShouldContain(JudgeButtons.ReportSituation, Case.Sensitive);
        asked.Prompt.ShouldContain(JudgeButtons.Done, Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_TwoReportsAndDone_WritesBothSituationsAndMarksThemUnasked()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(
            buttons,
            [
                ("claimed-fixed", "A fix said fixed and the finding returned.", "words/003-fix.md", null),
                ("flag-again", "The same flag returned.", "words/004-review.md", null),
            ]));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Situations.Select(situation => situation.Criterion).ShouldBe(["claimed-fixed", "flag-again"]);
        row.Situations.ShouldAllBe(situation => situation.WrittenBy == "judge" && !situation.Asked);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        json.RootElement.GetProperty("situations").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public async Task RunAsync_ASessionThatNamedNothing_StillWritesAFile()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        json.RootElement.GetProperty("outcome").GetString().ShouldBe("done");
        json.RootElement.GetProperty("situations").GetArrayLength().ShouldBe(0);
        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Done);
    }

    [Fact]
    public async Task RunAsync_ASessionThatThrows_WritesTheReason()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(
            _ => throw new InvalidOperationException("The agent broke.")));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var situation = store.Of(run.Id).ShouldHaveSingleItem().Situations.ShouldHaveSingleItem();

        situation.Criterion.ShouldBe(JudgeCriteria.DidNotRun);
        situation.Seen.ShouldBe("The session failed: The agent broke.");
    }

    [Fact]
    public async Task RunAsync_ASessionThatTimesOut_WritesTheTimeLimitReason()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(_ =>
            Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.TimedOut, "timed out", TimeSpan.FromMinutes(15), 1, 0.1m, "session")])));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var situation = store.Of(run.Id).ShouldHaveSingleItem().Situations.ShouldHaveSingleItem();

        situation.Criterion.ShouldBe(JudgeCriteria.DidNotRun);
        situation.Seen.ShouldBe("The session ran past its time limit of 15 minutes and was stopped.");
    }

    [Fact]
    public async Task RunAsync_ACompletedReport_HoldsEverySectionOfTheSchema()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));
        var root = json.RootElement;

        root.GetProperty("formatVersion").GetInt32().ShouldBe(1);
        root.GetProperty("writtenAt").GetString().ShouldNotBeNullOrWhiteSpace();
        root.GetProperty("repository").GetString().ShouldBe(run.Repository);
        root.GetProperty("cardNumber").GetInt32().ShouldBe(run.CardNumber!.Value);
        root.GetProperty("cardTitle").GetString().ShouldBe(run.CardTitle);
        root.GetProperty("runId").GetString().ShouldBe(run.Id);
        root.GetProperty("session").GetInt32().ShouldBe(1);
        root.GetProperty("judge").GetProperty("agent").GetString().ShouldBe("claude");
        root.GetProperty("judge").GetProperty("model").GetString().ShouldBe("haiku");
        root.GetProperty("judge").GetProperty("effort").ValueKind.ShouldBe(JsonValueKind.Null);
        root.GetProperty("moment").GetString().ShouldBe("afterRound");
        root.GetProperty("followed").GetProperty("id").GetInt32().ShouldBe(run.Steps[3].Id);
        root.GetProperty("followed").GetProperty("attempt").GetInt32().ShouldBe(run.Steps[3].Attempt);
        root.GetProperty("followed").GetProperty("name").GetString().ShouldBe(run.Steps[3].Name);
        root.GetProperty("followed").GetProperty("kind").GetString().ShouldBe("review");
        root.GetProperty("loop").GetString().ShouldBe("review");
        root.GetProperty("round").ValueKind.ShouldBe(JsonValueKind.Null);
        root.GetProperty("level").ValueKind.ShouldBe(JsonValueKind.Null);
        root.GetProperty("picks").GetProperty("secondReviewer").ValueKind.ShouldBe(JsonValueKind.Null);
        root.GetProperty("numbers").EnumerateObject()
            .ShouldAllBe(number => number.Value.ValueKind == JsonValueKind.Null);
        root.GetProperty("outcome").GetString().ShouldBe("done");
    }

    [Fact]
    public async Task RunAsync_WorkflowCheck_RecordsTheCheckLoop()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));

        var run = RunBuilder.WithSteps(
                StepBuilder.Of(RunStepKind.Prepare),
                StepBuilder.Of(RunStepKind.Plan),
                StepBuilder.Of(RunStepKind.Edit),
                StepBuilder.Of(RunStepKind.Check),
                StepBuilder.Of(RunStepKind.Review),
                StepBuilder.Of(RunStepKind.Land))
            .Identified("a3f21b9c")
            .JudgedBy("claude", "haiku")
            .Build();

        store.Add(run);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        store.Of(run.Id).ShouldHaveSingleItem().Loop.ShouldBe(RunStepOrigin.CheckLoop);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        json.RootElement.GetProperty("loop").GetString().ShouldBe("check");
    }

    [Fact]
    public async Task RunAsync_ARoundThatEndsAtTheTrialMerge_RecordsTheLandLoop()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 4, new JudgeRound(RunStepOrigin.LandLoop, 1));

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Loop.ShouldBe(RunStepOrigin.LandLoop);
        row.Round.ShouldBe(1);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        json.RootElement.GetProperty("loop").GetString().ShouldBe("land");
        json.RootElement.GetProperty("round").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task RunAsync_ASessionDroppedForTheSameMomentStepAndAttempt_DoesNotRunAgain()
    {
        using var folder = new TempFolder("kn-judge-");
        var called = 0;

        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(_ =>
        {
            called++;

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));
        var run = StoredRun(store, folder);

        var number = store.Begin(new JudgeSessionStart
        {
            RunId = run.Id,
            Moment = JudgeMoment.AfterRound,
            StepId = run.Steps[3].Id,
            StepAttempt = run.Steps[3].Attempt,
            StartedAt = DateTimeOffset.UtcNow,
            Agent = "claude",
        });

        store.Complete(run.Id, number, new JudgeSessionEnd
        {
            FinishedAt = DateTimeOffset.UtcNow,
            Outcome = JudgeSessionOutcome.Dropped,
        });

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        called.ShouldBe(0);
        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Dropped);
        Directory.Exists(Path.Combine(folder.Path, "conflict-reports")).ShouldBeFalse();
    }

    [Fact]
    public async Task RunAsync_ABeforeLandSessionForTheSameStepAndAttempt_DoesNotRunAgain()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);
        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        store.Of(run.Id).ShouldHaveSingleItem();
        Directory.EnumerateFiles(Path.Combine(folder.Path, "conflict-reports"), "*.json").Count().ShouldBe(1);
    }

    [Fact]
    public async Task RunAsync_ASecondSession_NeverChangesTheFirstReport()
    {
        using var folder = new TempFolder("kn-judge-");
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var first = SingleReport(folder);
        var before = await File.ReadAllTextAsync(first);

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        Directory.EnumerateFiles(Path.Combine(folder.Path, "conflict-reports"), "*.json")
            .Count().ShouldBe(2);
        (await File.ReadAllTextAsync(first)).ShouldBe(before);
        store.Of(run.Id).Count.ShouldBe(2);
    }

    [Fact]
    public async Task RunAsync_ALockedFileOnly_IsPutBackAndNothingIsCommitted()
    {
        using var folder = new TempFolder("kn-judge-");
        var commits = new LeftFiles(["CLAUDE.md"]);
        var guard = new HeldFiles(["CLAUDE.md"]);
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []), commits, guard);
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        commits.Written.ShouldBeNull();
        guard.PutBack.ShouldBe(["CLAUDE.md"]);

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.FilesLeft.ShouldBeEmpty();
        row.FilesPutBack.ShouldBe(["CLAUDE.md"]);
        row.Situations.ShouldContain(situation => situation.Criterion == "reader-edited");
    }

    [Fact]
    public async Task RunAsync_AFileOnlyTheCardNames_IsPutBackAndNothingIsCommitted()
    {
        using var folder = new TempFolder("kn-judge-");
        var commits = new LeftFiles(["src/Named.cs"]);
        var guard = new HeldFiles(["src/Named.cs"]);
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []), commits, guard);
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        commits.Written.ShouldBeNull();
        guard.PutBack.ShouldBe(["src/Named.cs"]);
        store.Of(run.Id).ShouldHaveSingleItem().FilesPutBack.ShouldBe(["src/Named.cs"]);
    }

    [Fact]
    public async Task RunAsync_AfterTheRunSucceeded_OnlyRecordsTheChange()
    {
        using var folder = new TempFolder("kn-judge-");
        var commits = new LeftFiles(["src/A.cs", "CLAUDE.md"]);
        var guard = new HeldFiles(["CLAUDE.md"]);
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []), commits, guard);
        var run = StoredRun(store, folder, finished: true);

        await judge.RunAsync(run.Id, JudgeMoment.AfterSuccess, 5, null);

        commits.Written.ShouldBeNull();
        guard.PutBack.ShouldBeEmpty();

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.FilesLeft.ShouldBe(["src/A.cs", "CLAUDE.md"]);
        row.FilesPutBack.ShouldBeEmpty();
        row.Situations.ShouldContain(situation => situation.Criterion == "reader-edited");
    }

    [Fact]
    public async Task RunAsync_AFailedStepLeftFiles_TakesOnlyWhatTheSessionLeftAsTheJudges()
    {
        // A failed step can leave files in the working copy. They were there before the session,
        // so they are not the judge's to commit, blame or put back.
        using var folder = new TempFolder("kn-judge-");
        var commits = new LeftFiles(["src/Step.cs", "CLAUDE.md", "src/A.cs"], before: ["src/Step.cs", "CLAUDE.md"]);
        var guard = new HeldFiles(["CLAUDE.md"]);
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []), commits, guard);
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterFailure, 3, null);

        commits.Written.ShouldNotBeNull().AlsoStage.ShouldBe(["src/A.cs"]);
        guard.PutBack.ShouldBeEmpty();

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.FilesLeft.ShouldBe(["src/A.cs"]);
        row.FilesPutBack.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_SessionStopped_IsDroppedWithNoReportAndStillTakesWhatItLeft()
    {
        // A stopped session writes no report, but what it left is still committed apart or put
        // back, so a retry that follows never commits it as the failed step's.
        using var folder = new TempFolder("kn-judge-");
        using var stop = new CancellationTokenSource();
        var commits = new LeftFiles(["src/A.cs", "CLAUDE.md"]);
        var guard = new HeldFiles(["CLAUDE.md"]);
        var (judge, store, _, _) = Make(
            folder,
            _ => new ScriptedAgent(_ =>
            {
                stop.Cancel();

                throw new OperationCanceledException(stop.Token);
            }),
            commits,
            guard);
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterFailure, 3, null, stop.Token);

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Outcome.ShouldBe(JudgeSessionOutcome.Dropped);
        row.FilesLeft.ShouldBe(["src/A.cs"]);
        row.FilesPutBack.ShouldBe(["CLAUDE.md"]);
        commits.Written.ShouldNotBeNull().AlsoStage.ShouldBe(["src/A.cs"]);
        guard.PutBack.ShouldBe(["CLAUDE.md"]);

        var reports = Path.Combine(folder.Path, "conflict-reports");

        (Directory.Exists(reports) ? Directory.EnumerateFiles(reports) : []).ShouldBeEmpty();
    }

    private static Run StoredRun(SqliteRunStore store, TempFolder folder, bool finished = false)
    {
        var work = Path.Combine(folder.Path, "work");
        Directory.CreateDirectory(Path.Combine(work, ".kncode", "runs"));

        var run = RunBuilder.Usual()
            .Identified("a3f21b9c")
            .JudgedBy("claude", "haiku")
            .InDirectory(work)
            .CutFrom("main", "base1234")
            .Build();

        if (finished)
        {
            run = run with
            {
                Steps = [.. run.Steps.Select(step => step with { State = RunStepState.Succeeded })],
            };
        }

        var words = Path.Combine(work, ".kncode", "runs", run.Id);
        Directory.CreateDirectory(words);
        File.WriteAllText(Path.Combine(words, "003-fix-claude.md"), "Fixed it.");

        if (finished)
        {
            StoredRuns.AddWithMoves(store, run);
        }
        else
        {
            store.Add(run);
        }

        return run;
    }

    private static string SingleReport(TempFolder folder) =>
        Directory.EnumerateFiles(Path.Combine(folder.Path, "conflict-reports"), "*.json").ShouldHaveSingleItem();

    private static (ConflictJudge Judge, SqliteRunStore Store, ButtonServer Server, RecordingJudge Unused) Make(
        TempFolder folder,
        Func<ButtonServer, IAgentHarness> harness,
        IStepCommits? commits = null,
        ILockedFilesGuard? guard = null)
    {
        SqliteConnection.ClearAllPools();

        var store = new SqliteRunStore(
            Path.Combine(folder.Path, "runs.db"),
            NullLogger<SqliteRunStore>.Instance,
            TimeProvider.System);
        var server = new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };
        var data = DataFolder.Resolve(folder.Path);

        var judge = new ConflictJudge(
            store,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            new PretendBriefs(),
            commits ?? new PretendCommits(),
            guard ?? new HeldFiles([]),
            store,
            new TestAgentRegistry(harness(server)),
            server,
            new FixedOptions<JudgeOptions>(new JudgeOptions { Agent = "claude", TimeLimitMinutes = 15 }),
            data,
            TimeProvider.System,
            NullLogger<ConflictJudge>.Instance);

        return (judge, store, server, new RecordingJudge());
    }

    private sealed class RecordingJudge : IConflictJudge
    {
        public Task RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public void RemoveLeftoverFolders()
        {
        }
    }

    /// <summary>
    /// A working copy that held <paramref name="before"/> when the session began and
    /// <paramref name="changed"/> once it ended.
    /// </summary>
    private sealed class LeftFiles(IReadOnlyList<string>? changed = null, IReadOnlyList<string>? before = null)
        : DelegatingStepCommits(new PretendCommits())
    {
        private readonly IReadOnlyList<string> _changed = changed ?? ["src/A.cs", "CLAUDE.md"];

        private bool _asked;

        public StepCommitRequest? Written { get; private set; }

        public override Task<IReadOnlyList<string>> ChangedPathsAsync(
            string directory,
            CancellationToken cancellationToken = default)
        {
            var now = _asked ? _changed : before ?? [];
            _asked = true;

            return Task.FromResult(now);
        }

        public override Task<string> WriteAsync(
            StepCommitRequest request,
            CancellationToken cancellationToken = default)
        {
            Written = request;

            return Task.FromResult(PretendCommits.Head);
        }
    }

    private sealed class HeldFiles(IReadOnlyList<string> locked) : ILockedFilesGuard
    {
        public IReadOnlyList<string> PutBack { get; private set; } = [];

        public Task<IReadOnlyList<string>> HeldAsync(
            string directory,
            KnowledgeNetwork.Orchestration.Runs.RunModel.Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(locked);

        public Task<AllowedVersion> AllowedVersionAsync(
            string directory,
            KnowledgeNetwork.Orchestration.Runs.RunModel.Run run,
            string path,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AllowedVersion(null, false));

        public Task<IReadOnlyList<string>> UnallowedAsync(
            string directory,
            KnowledgeNetwork.Orchestration.Runs.RunModel.Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task RestoreAllowedAsync(
            string directory,
            KnowledgeNetwork.Orchestration.Runs.RunModel.Run run,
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
            CancellationToken cancellationToken = default)
        {
            PutBack = paths;

            return Task.CompletedTask;
        }
    }
}
