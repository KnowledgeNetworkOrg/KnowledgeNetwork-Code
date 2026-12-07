using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.TestSupport.Builders;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

public sealed class ConflictJudgeTests : IDisposable
{
    /// <summary>The test's folders, let go of and deleted once the test is done.</summary>
    private readonly List<TempFolder> _folders = [];

    /// <summary>
    /// Deleted here rather than by each test's <c>using</c>: the store's pooled connection holds
    /// <c>runs.db</c> until it is let go of, and Windows refuses to delete a file that is open.
    /// </summary>
    public void Dispose()
    {
        foreach (var folder in _folders)
        {
            SqliteFiles.LetGoOfDatabasesIn(folder.Path);

            folder.Dispose();
        }
    }

    private TempFolder NewFolder()
    {
        var folder = new TempFolder("kn-judge-");

        _folders.Add(folder);

        return folder;
    }

    [Fact]
    public async Task RunAsync_ASessionDone_WritesAReportFileAndCompletesItsRow()
    {
        var folder = NewFolder();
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
        json.RootElement.GetProperty("numbers").GetProperty("returnsToTheTests").ValueKind.ShouldBe(JsonValueKind.Null);

        var situations = json.RootElement.GetProperty("situations");

        situations.GetArrayLength().ShouldBe(1);
        situations[0].GetProperty("criterion").GetString().ShouldBe("claimed-fixed");
        situations[0].GetProperty("writtenBy").GetString().ShouldBe("judge");
        situations[0].GetProperty("asked").GetBoolean().ShouldBeFalse();

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Outcome.ShouldBe(JudgeSessionOutcome.Done);
        row.Situations.ShouldHaveSingleItem().Criterion.ShouldBe("claimed-fixed");
        row.Turns.ShouldBe(3);
        row.DurationMs.ShouldBe(2_000);
        row.SizeInDollars.ShouldBe(0.1m);
        row.Usage.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_ABeforeLandSessionThatWritesAParagraph_KeepsItWithTheSession()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(
            folder,
            buttons => ScriptedAgent.Judging(
                buttons,
                [],
                summary: "The reviews ended clean."));
        var work = Path.Combine(folder.Path, "work");
        Directory.CreateDirectory(Path.Combine(work, ".kncode", "runs"));

        var run = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Check().InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Land())
            .JudgedBy("claude", "haiku")
            .InDirectory(work)
            .CutFrom("main", "base1234")
            .Build();

        store.Add(run);

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        store.Of(run.Id).ShouldHaveSingleItem().Summary.ShouldBe("The reviews ended clean.");
    }

    [Fact]
    public async Task RunAsync_SessionThatNeverPressedDone_KeepsWhatItPressedAndWritesDidNotRun()
    {
        var folder = NewFolder();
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
        row.Turns.ShouldBe(3);
        row.SizeInDollars.ShouldBe(0.1m);
    }

    [Theory]
    [InlineData("cannot start", "The session failed: no cli", null)]
    [InlineData("throws", "The session failed: The agent broke.", null)]
    [InlineData("times out", "The session ran past its time limit of 15 minutes and was stopped.", 1)]
    public async Task RunAsync_ASessionThatFails_WritesTheReason(
        string kind, string reason, int? turns)
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, _ => kind switch
        {
            "cannot start" => ScriptedAgent.ThatCannotStart("no cli"),
            "throws" => new ScriptedAgent(_ => throw new InvalidOperationException("The agent broke.")),
            _ => new ScriptedAgent(_ => Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.TimedOut, "timed out", TimeSpan.FromMinutes(15), 1, 0.1m, "session")])),
        });
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var row = store.Of(run.Id).ShouldHaveSingleItem();
        var situation = row.Situations.ShouldHaveSingleItem();

        situation.Criterion.ShouldBe(JudgeCriteria.DidNotRun);

        situation.Seen.ShouldBe(reason);

        if (turns is { } recorded)
        {
            row.Turns.ShouldBe(recorded);
            row.DurationMs.ShouldBe(900_000);
            row.SizeInDollars.ShouldBe(0.1m);
        }
        else
        {
            row.Turns.ShouldBeNull();
            row.DurationMs.ShouldBeNull();
            row.SizeInDollars.ShouldBeNull();
        }

        row.Usage.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_ASessionAlreadyRun_DoesNotRunAgain()
    {
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        commits.Written!.Subject.ShouldBe("Left by the conflict judge, session 1 #31 — The agent steps");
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
        var folder = NewFolder();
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
    public async Task RunAsync_TheJudgeFolder_HoldsEachHeldFileStillUnanswered()
    {
        var folder = NewFolder();
        string? held = null;

        var (judge, store, _, _) = Make(
            folder,
            _ => new ScriptedAgent(request =>
            {
                var path = Path.Combine(request.WorkingDirectory, "held-files.json");

                held = File.Exists(path) ? File.ReadAllText(path) : null;

                return Task.FromResult<IReadOnlyList<AgentEvent>>(
                    [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
            }),
            guard: new HeldFiles(["CLAUDE.md", "docs/ADR-099.md"]));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        held.ShouldNotBeNull();

        using var json = JsonDocument.Parse(held!);

        json.RootElement.GetArrayLength().ShouldBe(2);
        json.RootElement[0].GetProperty("file").GetString().ShouldBe("CLAUDE.md");
        json.RootElement[1].GetProperty("file").GetString().ShouldBe("docs/ADR-099.md");
    }

    [NeedsGitFact]
    public async Task RunAsync_AHeldFilesChange_IsWrittenUnderItsOwnPath()
    {
        // The judge reads each held file's change from its allowed version, named by the file's
        // path and never by a folder the change was written through.
        var folder = NewFolder();
        using var repository = await TempRepository.NewAsync();
        await repository.WriteAsync("docs/ADR-099.md", "one\ntwo\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The allowed version"]);
        var allowedId = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD:docs/ADR-099.md"]))
            .StandardOutput.Trim();
        await repository.WriteAsync("docs/ADR-099.md", "one\nTWO\n");
        string? held = null;

        var (judge, store, _, _) = Make(
            folder,
            _ => new ScriptedAgent(request =>
            {
                held = File.ReadAllText(Path.Combine(request.WorkingDirectory, "held-files.json"));

                return Task.FromResult<IReadOnlyList<AgentEvent>>(
                    [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
            }),
            guard: new HeldFiles(["docs/ADR-099.md"], new Dictionary<string, string> { ["docs/ADR-099.md"] = allowedId }),
            git: repository.Git);
        var run = StoredRun(store, folder, directory: repository.Path);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        using var json = JsonDocument.Parse(held.ShouldNotBeNull());
        json.RootElement.GetArrayLength().ShouldBe(1);
        var change = json.RootElement[0].GetProperty("change").GetString().ShouldNotBeNull();

        change.ShouldContain("--- a/docs/ADR-099.md", Case.Sensitive);
        change.ShouldContain("+++ b/docs/ADR-099.md", Case.Sensitive);
        change.ShouldContain("-two", Case.Sensitive);
        change.ShouldContain("+TWO", Case.Sensitive);
        change.ShouldNotContain(allowedId, Case.Sensitive);
    }

    [NeedsGitFact]
    public async Task RunAsync_AHeldFileWhoseModeAloneChanged_SaysSoInsteadOfAnEmptyChange()
    {
        var folder = NewFolder();
        using var repository = await TempRepository.NewAsync();
        await repository.WriteAsync("docs/ADR-099.md", "one\n");
        await repository.Git.RunAsync(repository.Path, ["add", "--all"]);
        await repository.Git.RunAsync(repository.Path, ["commit", "--message", "The allowed version"]);
        var allowedId = (await repository.Git.RunAsync(repository.Path, ["rev-parse", "HEAD:docs/ADR-099.md"]))
            .StandardOutput.Trim();
        string? held = null;

        var (judge, store, _, _) = Make(
            folder,
            _ => new ScriptedAgent(request =>
            {
                held = File.ReadAllText(Path.Combine(request.WorkingDirectory, "held-files.json"));

                return Task.FromResult<IReadOnlyList<AgentEvent>>(
                    [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
            }),
            guard: new HeldFiles(["docs/ADR-099.md"], new Dictionary<string, string> { ["docs/ADR-099.md"] = allowedId }),
            git: repository.Git);
        var run = StoredRun(store, folder, directory: repository.Path);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        using var json = JsonDocument.Parse(held.ShouldNotBeNull());

        json.RootElement[0].GetProperty("change").GetString().ShouldBe(
            "(Only the file's mode differs from the version you allowed.)");
    }

    [Fact]
    public async Task RunAsync_ALaunchedSession_IsGivenTheFolderPromptModelTimeLimitAndButtons()
    {
        var folder = NewFolder();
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
        // A judge has no run point of its own: null leaves the harness setting to decide.
        asked.CompactAt.ShouldBeNull();
        asked.Timeout.ShouldBe(TimeSpan.FromMinutes(15));
        asked.ButtonsAddress.ShouldNotBeNullOrWhiteSpace();
        asked.Prompt.ShouldContain("not one of the run's steps", Case.Sensitive);
        asked.Prompt.ShouldNotContain("Your task is", Case.Sensitive);
        asked.Prompt.ShouldContain(JudgeButtons.ReportSituation, Case.Sensitive);
        asked.Prompt.ShouldContain(JudgeButtons.Done, Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_OutsideCardEditedAfterAllow_HandsTheJudgeNoCardText()
    {
        var folder = NewFolder();
        AgentRunRequest? asked = null;
        string? card = null;
        var briefs = new PretendBriefs("The new text.", writtenByTrustedWriter: false, cardWriter: "stranger");

        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            asked = request;
            card = File.ReadAllText(Path.Combine(request.WorkingDirectory, "card.md"));

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }), briefs: briefs);
        var run = StoredRun(
            store,
            folder,
            finished: true,
            extra: StepBuilder.Decide(RunStepOrigin.OutsideCard).Build() with
            {
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "6.1",
                        Kind = PauseConcernKind.OutsideCard,
                        Sentence = "A card from outside.",
                        CardVersion = "an-earlier-version",
                        Answer = DecideAnswer.Allow,
                    },
                ],
            });

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        asked.ShouldNotBeNull();
        asked.Prompt.ShouldNotContain("The new text.", Case.Sensitive);
        asked.Prompt.ShouldContain("(withheld)", Case.Sensitive);

        card.ShouldNotBeNull();
        card.ShouldNotContain("The new text.", Case.Sensitive);
        card.ShouldContain("(withheld)", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_TwoReportsAndDone_WritesBothSituationsAndMarksThemUnasked()
    {
        var folder = NewFolder();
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
    public async Task RunAsync_AnAsk_RecordsItAndReturnsItToTheWalk()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(
            buttons,
            [],
            asks: [("rule-gap", "The change ignores the card.", "card.md:1", "Should the run go on?")]));

        var run = StoredRun(store, folder);

        var asked = await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        asked.ShouldHaveSingleItem().Question.ShouldBe("Should the run go on?");

        var situation = store.Of(run.Id).ShouldHaveSingleItem().Situations.ShouldHaveSingleItem();

        situation.Asked.ShouldBeTrue();
        situation.Question.ShouldBe("Should the run go on?");

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));
        var reported = json.RootElement.GetProperty("situations")[0];

        reported.GetProperty("asked").GetBoolean().ShouldBeTrue();
        reported.GetProperty("question").GetString().ShouldBe("Should the run go on?");
    }

    [Fact]
    public async Task RunAsync_ASessionThatNamedNothing_StillWritesAFile()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        json.RootElement.GetProperty("outcome").GetString().ShouldBe("done");
        json.RootElement.GetProperty("situations").GetArrayLength().ShouldBe(0);
        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Done);
    }

    [Fact]
    public async Task RunAsync_ACompletedReport_HoldsEverySectionOfTheSchema()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 3, null);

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
        root.GetProperty("moment").GetString().ShouldBe("beforeLand");
        root.GetProperty("followed").GetProperty("id").GetInt32().ShouldBe(run.Steps[3].Id);
        root.GetProperty("followed").GetProperty("attempt").GetInt32().ShouldBe(run.Steps[3].Attempt);
        root.GetProperty("followed").GetProperty("name").GetString().ShouldBe(run.Steps[3].Name);
        root.GetProperty("followed").GetProperty("kind").GetString().ShouldBe("review");
        root.GetProperty("loop").GetString().ShouldBe("review");
        root.GetProperty("round").ValueKind.ShouldBe(JsonValueKind.Null);
        root.GetProperty("level").GetString().ShouldBe("Minimal");
        // The run has no picks.
        root.GetProperty("picks").GetProperty("secondReviewer").ValueKind.ShouldBe(JsonValueKind.Null);
        root.GetProperty("numbers").EnumerateObject()
            .ShouldAllBe(number => number.Value.ValueKind == JsonValueKind.Null);
        root.GetProperty("outcome").GetString().ShouldBe("done");
    }

    // Proves the run's level and its second reviewer's pick reach the written file.
    [Fact]
    public async Task RunAsync_ARunWithPicks_NamesItsLevelAndSecondReviewer()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(
            store,
            folder,
            level: ReviewLevels.ExhaustiveName,
            picks: new RunPicks
            {
                Writer = new AgentPick { Agent = "opencode", Model = "big-pickle" },
                Reviewer = new AgentPick { Agent = "claude", Model = "sonnet" },
                SecondReviewer = new AgentPick { Agent = "opencode", Model = "opus" },
            });

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 3, null);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));
        var root = json.RootElement;
        var second = root.GetProperty("picks").GetProperty("secondReviewer");

        root.GetProperty("level").GetString().ShouldBe(ReviewLevels.ExhaustiveName);
        second.GetProperty("agent").GetString().ShouldBe("opencode");
        second.GetProperty("model").GetString().ShouldBe("opus");
    }

    [Theory]
    [InlineData(true, 7, 2)]
    [InlineData(false, 3, 0)]
    public async Task RunAsync_ARound_HandsTheJudgeTheRoundsSinceTheLastDecision(bool inAReviewLoop, int followed, int expected)
    {
        // The counting rule is in LoopRules; this proves the judge asks it at a round, with the
        // round's loop or the step's own owner, and writes the answer into both its files.
        var folder = NewFolder();
        string? written = null;
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            written = File.ReadAllText(Path.Combine(request.WorkingDirectory, "numbers.json"));

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));

        var run = inAReviewLoop
            ? RunBuilder.WithSteps(
                    StepBuilder.Of(RunStepKind.Prepare),
                    StepBuilder.Of(RunStepKind.Plan),
                    StepBuilder.Of(RunStepKind.Edit),
                    StepBuilder.Review().AllowingFixes(5),
                    StepBuilder.Of(RunStepKind.Edit).Named("Fix").InsertedBy(RunStepOrigin.ReviewLoop, 1),
                    StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 1),
                    StepBuilder.Of(RunStepKind.Edit).Named("Fix").InsertedBy(RunStepOrigin.ReviewLoop, 2),
                    StepBuilder.Review().InsertedBy(RunStepOrigin.ReviewLoop, 2),
                    StepBuilder.Of(RunStepKind.Check),
                    StepBuilder.Of(RunStepKind.Land))
                .Identified("a3f21b9c")
                .JudgedBy("claude", "haiku")
                .Build()
            : StoredRun(store, folder);

        if (inAReviewLoop)
        {
            store.Add(run);
        }

        await judge.RunAsync(
            run.Id, JudgeMoment.AfterRound, followed, inAReviewLoop ? new JudgeRound(RunStepOrigin.ReviewLoop, 2) : null);

        using var file = JsonDocument.Parse(written!);
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        file.RootElement.GetProperty("roundsSinceLastDecision").GetInt32().ShouldBe(expected);
        report.RootElement.GetProperty("numbers").GetProperty("roundsSinceLastDecision")
            .GetInt32().ShouldBe(expected);
    }

    [Theory]
    [InlineData(JudgeMoment.BeforeLand, 3)]
    [InlineData(JudgeMoment.AfterSuccess, 3)]
    [InlineData(JudgeMoment.AfterFailure, 3)]
    public async Task RunAsync_AMomentOtherThanARound_LeavesEveryNumberNull(JudgeMoment moment, int followed)
    {
        var folder = NewFolder();
        string? written = null;
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            written = File.ReadAllText(Path.Combine(request.WorkingDirectory, "numbers.json"));

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, moment, followed, null);

        using var file = JsonDocument.Parse(written!);

        file.RootElement.EnumerateObject()
            .ShouldAllBe(number => number.Value.ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task RunAsync_ABlockRun_HandsTheJudgeTheReturnsToTheTestsInBothFiles()
    {
        // The counting rules are FindingsLedger's and BlockReturns'; this proves the judge asks them
        // at a moment outside a round and writes the answers into both its files.
        var folder = NewFolder();
        string? written = null;
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            written = File.ReadAllText(Path.Combine(request.WorkingDirectory, "numbers.json"));

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));

        var run = RunBuilder.WithSteps(
                StepBuilder.Of(RunStepKind.Prepare),
                StepBuilder.Of(RunStepKind.Plan),
                StepBuilder.Of(RunStepKind.Edit),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Of(RunStepKind.Land))
            .Identified("a3f21b9c")
            .JudgedBy("claude", "haiku")
            .Build()
            .WithStep(3, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Id = "C1-1",
                            Bucket = FindingBucket.MustFix,
                            What = "The reader does not buffer.",
                            File = "src/Reader.cs",
                            Line = 2,
                            Breaks = "The card asks for buffering.",
                        },
                    ],
                },
            })
            .WithStep(4, step => step with
            {
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Id = "R1-2",
                            Bucket = FindingBucket.MustFix,
                            What = "The writer does not flush.",
                            File = "src/Writer.cs",
                            Line = 3,
                            Breaks = "The card asks for flushing.",
                        },
                    ],
                },
            });

        store.Add(run);

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 5, null);

        using var file = JsonDocument.Parse(written!);
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        file.RootElement.GetProperty("openFindings").GetInt32().ShouldBe(2);
        file.RootElement.GetProperty("lowestOpenFindings").GetInt32().ShouldBe(1);
        file.RootElement.GetProperty("returnsToTheTests").GetInt32().ShouldBe(1);
        report.RootElement.GetProperty("numbers").GetProperty("returnsToTheTests").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task RunAsync_ARunWithFindings_HandsTheJudgeTheFindingsFile()
    {
        var folder = NewFolder();
        string? findings = null;
        string? judgeFolder = null;
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            judgeFolder = request.WorkingDirectory;
            var path = Path.Combine(request.WorkingDirectory, "findings.json");
            findings = File.Exists(path) ? File.ReadAllText(path) : null;

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));

        var run = RunBuilder.WithSteps(
                StepBuilder.Of(RunStepKind.Prepare),
                StepBuilder.Of(RunStepKind.Plan),
                StepBuilder.Of(RunStepKind.Edit),
                StepBuilder.Check().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Review().InStage(RunStage.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Of(RunStepKind.Land))
            .Identified("a3f21b9c")
            .JudgedBy("claude", "haiku")
            .Build()
            .WithStep(4, step => step with
            {
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Id = "R1-1",
                            Bucket = FindingBucket.MustFix,
                            What = "The writer does not flush.",
                            File = "src/Writer.cs",
                            Line = 3,
                            Breaks = "The card asks for flushing.",
                        },
                    ],
                },
            });

        store.Add(run);

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        using var json = JsonDocument.Parse(findings!);

        json.RootElement.GetArrayLength().ShouldBe(1);
        json.RootElement[0].GetProperty("id").GetString().ShouldBe("R1-1");
        Directory.Exists(judgeFolder!).ShouldBeFalse();
    }

    [Fact]
    public async Task RunAsync_TheNumbersFile_HoldsAllSixFields()
    {
        var folder = NewFolder();
        string? written = null;
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            written = File.ReadAllText(Path.Combine(request.WorkingDirectory, "numbers.json"));

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        using var file = JsonDocument.Parse(written!);
        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        var expected = new[]
        {
            "roundsSinceLastDecision",
            "openFindings",
            "lowestOpenFindings",
            "returnsToTheTests",
            "runCostSoFar",
            "stepsWithoutCost",
        };

        file.RootElement.EnumerateObject().Select(property => property.Name)
            .ShouldBe(expected, ignoreOrder: true);
        report.RootElement.GetProperty("numbers").EnumerateObject().Select(property => property.Name)
            .ShouldBe(expected, ignoreOrder: true);
    }

    [Fact]
    public async Task RunAsync_NoCostFigureWhileTheCountIsEmpty_IsNotRecorded()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(
            buttons,
            [(JudgeCriteria.NoCostFigure, "A step reported no cost.", "numbers.json", null)]));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        store.Of(run.Id).ShouldHaveSingleItem().Situations.ShouldBeEmpty();

        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        report.RootElement.GetProperty("situations").GetArrayLength().ShouldBe(0);
    }

    [Fact]
    public async Task RunAsync_AClosingEventWithUsage_RecordsEveryCostField()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(_ =>
            Task.FromResult<IReadOnlyList<AgentEvent>>(
            [
                new AgentRunFinished(
                    AgentOutcome.Succeeded,
                    "judged",
                    TimeSpan.FromSeconds(2),
                    4,
                    0.25m,
                    "session",
                    new AgentUsage(11, 12, 13, 14, 15, TimeSpan.FromMilliseconds(1_500))),
            ])));
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Turns.ShouldBe(4);
        row.DurationMs.ShouldBe(2_000);
        row.SizeInDollars.ShouldBe(0.25m);
        row.Usage.ShouldBe(new AgentUsage(11, 12, 13, 14, 15, TimeSpan.FromMilliseconds(1_500)));
    }

    [Theory]
    [InlineData(null, "High", "listed", "high", "high")]
    [InlineData("medium", "ultra", "listed", null, "medium")]
    [InlineData("medium", "high", "none", null, "medium")]
    [InlineData("medium", "high", "throws", null, "medium")]
    public async Task RunAsync_AnEffortTheAgentLists_IsAskedOtherwiseTheConfiguredOneIsRecorded(
        string? harnessEffort, string? effort, string listing, string? askedEffort, string recorded)
    {
        var folder = NewFolder();
        AgentRunRequest? asked = null;
        var harness = new ScriptedAgent(request =>
        {
            asked = request;

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        })
        {
            Effort = harnessEffort,
        };
        IAgentModels? agentModels = listing switch
        {
            "none" => new PretendAgentModels(PretendAgentModels.Claude with { Efforts = [] }),
            "throws" => new FailingAgentModels(_ => new InvalidOperationException("no list")),
            _ => null,
        };
        var (judge, store, _, _) = Make(folder, _ => harness, agentModels: agentModels);
        var run = StoredRun(store, folder, effort: effort);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        asked!.Effort.ShouldBe(askedEffort);
        store.Of(run.Id).ShouldHaveSingleItem().Effort.ShouldBe(recorded);

        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        report.RootElement.GetProperty("judge").GetProperty("effort").GetString().ShouldBe(recorded);
    }

    [Fact]
    public async Task RunAsync_APickWithoutAnEffort_RecordsTheLaunchersConfiguredEffort()
    {
        var folder = NewFolder();
        AgentRunRequest? asked = null;
        var harness = new ScriptedAgent(request =>
        {
            asked = request;

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        })
        {
            Effort = "xhigh",
        };
        var agentModels = new PretendAgentModels(PretendAgentModels.Claude);
        var (judge, store, _, _) = Make(folder, _ => harness, agentModels: agentModels);
        var run = StoredRun(store, folder);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        asked!.Effort.ShouldBeNull();
        store.Of(run.Id).ShouldHaveSingleItem().Effort.ShouldBe("xhigh");

        // Listing the agents starts each one's own program, so a pick without an effort never asks.
        agentModels.Asked.ShouldBe(0);

        using var report = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        report.RootElement.GetProperty("judge").GetProperty("effort").GetString().ShouldBe("xhigh");
    }

    [Fact]
    public async Task RunAsync_ListingTheAgentsWithAStoppedToken_BeginsNoSession()
    {
        var folder = NewFolder();
        var launched = false;
        var (judge, store, _, _) = Make(
            folder,
            _ => new ScriptedAgent(_ =>
            {
                launched = true;

                return Task.FromResult<IReadOnlyList<AgentEvent>>(
                    [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
            }),
            agentModels: new FailingAgentModels(token => new OperationCanceledException(token)));
        var run = StoredRun(store, folder, effort: "high");
        using var stop = new CancellationTokenSource();

        stop.Cancel();

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null, stop.Token);

        launched.ShouldBeFalse();
        store.Of(run.Id).ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_BlockCheck_RecordsTheReviewLoop()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));

        var run = RunBuilder.WithSteps(
                StepBuilder.Of(RunStepKind.Prepare),
                StepBuilder.Of(RunStepKind.Plan),
                StepBuilder.Of(RunStepKind.Edit),
                StepBuilder.Of(RunStepKind.Check).InTheBlock(RunStepBlockPart.Tests),
                StepBuilder.Of(RunStepKind.Review).InTheBlock(RunStepBlockPart.Reviews),
                StepBuilder.Of(RunStepKind.Land))
            .Identified("a3f21b9c")
            .JudgedBy("claude", "haiku")
            .Build();

        store.Add(run);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        store.Of(run.Id).ShouldHaveSingleItem().Loop.ShouldBe(RunStepOrigin.ReviewLoop);

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));

        json.RootElement.GetProperty("loop").GetString().ShouldBe("review");
    }

    [Fact]
    public async Task RunAsync_ARoundThatEndsAtTheTrialMerge_RecordsTheLandLoop()
    {
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        var folder = NewFolder();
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
        var folder = NewFolder();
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

    [Fact]
    public async Task RunAsync_ASecondSession_IsHandedTheFirstQuestionAndAnswer()
    {
        var folder = NewFolder();
        string? questions = null;

        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            if (request.WorkingDirectory.EndsWith(Path.DirectorySeparatorChar + "2", StringComparison.Ordinal))
            {
                var file = Path.Combine(request.WorkingDirectory, "questions.json");

                if (File.Exists(file))
                {
                    questions = File.ReadAllText(file);
                }
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));

        var answered = new RunStep
        {
            Name = "Decide",
            Kind = RunStepKind.Approve,
            Performer = RunPerformer.Person,
            Stage = RunStage.Delivery,
            Origin = RunStepOrigin.ConflictJudge,
            Detail = "The conflict judge has something to ask the person.",
            Decision = DecideAnswer.ContinueWithFeedback,
            Concerns =
            [
                new PauseConcern
                {
                    Id = "7.1",
                    Kind = PauseConcernKind.JudgeQuestion,
                    Sentence = "Should the run go on?",
                    Seen = "The change ignores the card.",
                    Reason = "rule-gap",
                    Session = 1,
                    Place = 0,
                },
            ],
        };

        var run = StoredRun(store, folder, finished: true, extra: answered);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);
        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        questions.ShouldNotBeNull();

        using var json = JsonDocument.Parse(questions!);

        json.RootElement.GetArrayLength().ShouldBe(1);

        var question = json.RootElement[0];

        question.GetProperty("id").GetString().ShouldBe("7.1");
        question.GetProperty("question").GetString().ShouldBe("Should the run go on?");
        question.GetProperty("state").GetString().ShouldBe("answered");

        var askings = question.GetProperty("askings");

        askings.GetArrayLength().ShouldBe(1);
        askings[0].GetProperty("answer").GetString().ShouldBe("continueWithFeedback");
        askings[0].GetProperty("leftUnanswered").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task RunAsync_AQuestionAskedTwiceThenAnswered_IsOneEntryWithBothAskings()
    {
        var folder = NewFolder();
        string? questions = null;

        var (judge, store, _, _) = Make(folder, _ => CapturingQuestionsAtSessionTwo(text => questions = text));
        var run = StoredRun(
            store,
            folder,
            finished: true,
            extra: QuestionStep("7.1", DecideAnswer.ContinueWithFeedback),
            more: [QuestionStep("7.1", DecideAnswer.ContinueWithFeedback, missing: "Say why.")]);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);
        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        questions.ShouldNotBeNull();

        using var json = JsonDocument.Parse(questions!);

        json.RootElement.GetArrayLength().ShouldBe(1);

        var question = json.RootElement[0];
        var askings = question.GetProperty("askings");

        question.GetProperty("id").GetString().ShouldBe("7.1");
        question.GetProperty("state").GetString().ShouldBe("answered");
        askings.GetArrayLength().ShouldBe(2);
        askings[0].GetProperty("answer").GetString().ShouldBe("continueWithFeedback");
        askings[0].GetProperty("leftUnanswered").GetString().ShouldBe("Say why.");
        askings[1].GetProperty("answer").GetString().ShouldBe("continueWithFeedback");
        askings[1].GetProperty("leftUnanswered").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task RunAsync_AQuestionAskedTwiceThenEnded_IsLeftOpen()
    {
        var folder = NewFolder();
        string? questions = null;

        var (judge, store, _, _) = Make(folder, _ => CapturingQuestionsAtSessionTwo(text => questions = text));
        var run = StoredRun(
            store,
            folder,
            finished: true,
            extra: QuestionStep("7.1", DecideAnswer.ContinueWithFeedback),
            more: [QuestionStep("7.1", DecideAnswer.ContinueWithoutResolution, missing: "Say why.")]);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);
        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        questions.ShouldNotBeNull();

        using var json = JsonDocument.Parse(questions!);

        json.RootElement.GetArrayLength().ShouldBe(1);

        var question = json.RootElement[0];
        var askings = question.GetProperty("askings");

        question.GetProperty("state").GetString().ShouldBe("leftOpen");
        askings.GetArrayLength().ShouldBe(2);
        askings[0].GetProperty("leftUnanswered").GetString().ShouldBe("Say why.");
        askings[1].GetProperty("answer").GetString().ShouldBe("continueWithoutResolution");
        askings[1].GetProperty("leftUnanswered").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task RunAsync_AQuestionAskedTwiceAndStillWaiting_IsNotAnsweredYet()
    {
        var folder = NewFolder();
        string? questions = null;

        var (judge, store, _, _) = Make(folder, _ => CapturingQuestionsAtSessionTwo(text => questions = text));
        var run = StoredRun(
            store,
            folder,
            finished: true,
            extra: QuestionStep("7.1", DecideAnswer.ContinueWithFeedback),
            more: [QuestionStep("7.1", null, missing: "Say why.")]);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);
        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        questions.ShouldNotBeNull();

        using var json = JsonDocument.Parse(questions!);

        json.RootElement.GetArrayLength().ShouldBe(1);

        var question = json.RootElement[0];
        var askings = question.GetProperty("askings");

        question.GetProperty("state").GetString().ShouldBe("notAnsweredYet");
        askings.GetArrayLength().ShouldBe(2);
        askings[0].GetProperty("leftUnanswered").GetString().ShouldBe("Say why.");
        askings[1].GetProperty("answer").ValueKind.ShouldBe(JsonValueKind.Null);
        askings[1].GetProperty("leftUnanswered").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task RunAsync_ASessionAskedButNoPauseCarriedIt_IsListedAfterTheCarriedQuestions()
    {
        var folder = NewFolder();
        string? questions = null;

        var (judge, store, _, _) = Make(folder, buttons => new ScriptedAgent(request =>
        {
            if (request.WorkingDirectory.EndsWith(Path.DirectorySeparatorChar + "1", StringComparison.Ordinal))
            {
                ScriptedAgent.Press(buttons, request, JudgeButtons.AskPerson, new
                {
                    criterion = "rule-gap",
                    seen = "The change ignores the card.",
                    evidence = "words/003-fix-claude.md",
                    question = "Should the run go on?",
                });
                ScriptedAgent.Press(buttons, request, JudgeButtons.Done, new { });
            }

            if (request.WorkingDirectory.EndsWith(Path.DirectorySeparatorChar + "2", StringComparison.Ordinal))
            {
                var file = Path.Combine(request.WorkingDirectory, "questions.json");

                if (File.Exists(file))
                {
                    questions = File.ReadAllText(file);
                }
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));

        var run = StoredRun(
            store,
            folder,
            finished: true,
            extra: QuestionStep("7.1", null, session: 1, place: 1));

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);
        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        questions.ShouldNotBeNull();

        using var json = JsonDocument.Parse(questions!);

        json.RootElement.GetArrayLength().ShouldBe(2);

        var carried = json.RootElement[0];
        var askedOnly = json.RootElement[1];

        carried.GetProperty("id").GetString().ShouldBe("7.1");
        carried.GetProperty("askings").GetArrayLength().ShouldBe(1);
        carried.GetProperty("state").GetString().ShouldBe("notAnsweredYet");

        askedOnly.GetProperty("id").ValueKind.ShouldBe(JsonValueKind.Null);
        askedOnly.GetProperty("question").GetString().ShouldBe("Should the run go on?");
        askedOnly.GetProperty("askings").GetArrayLength().ShouldBe(0);
        askedOnly.GetProperty("state").GetString().ShouldBe("notAnsweredYet");
    }

    [Fact]
    public async Task RunAsync_ASessionAskedAQuestionAPauseCarried_IsListedOnce()
    {
        var folder = NewFolder();
        string? questions = null;

        var (judge, store, _, _) = Make(folder, buttons => new ScriptedAgent(request =>
        {
            if (request.WorkingDirectory.EndsWith(Path.DirectorySeparatorChar + "1", StringComparison.Ordinal))
            {
                ScriptedAgent.Press(buttons, request, JudgeButtons.AskPerson, new
                {
                    criterion = "rule-gap",
                    seen = "The change ignores the card.",
                    evidence = "words/003-fix-claude.md",
                    question = "Should the run go on?",
                });
                ScriptedAgent.Press(buttons, request, JudgeButtons.Done, new { });
            }

            if (request.WorkingDirectory.EndsWith(Path.DirectorySeparatorChar + "2", StringComparison.Ordinal))
            {
                var file = Path.Combine(request.WorkingDirectory, "questions.json");

                if (File.Exists(file))
                {
                    questions = File.ReadAllText(file);
                }
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));

        var run = StoredRun(
            store,
            folder,
            finished: true,
            extra: QuestionStep("7.1", null, session: 1, place: 0));

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);
        await judge.RunAsync(run.Id, JudgeMoment.BeforeLand, 4, null);

        questions.ShouldNotBeNull();

        using var json = JsonDocument.Parse(questions!);

        json.RootElement.GetArrayLength().ShouldBe(1);

        var question = json.RootElement[0];

        question.GetProperty("id").GetString().ShouldBe("7.1");
        question.GetProperty("question").GetString().ShouldBe("Should the run go on?");
        question.GetProperty("askings").GetArrayLength().ShouldBe(1);
        question.GetProperty("state").GetString().ShouldBe("notAnsweredYet");
    }

    [Fact]
    public async Task RunAsync_TheNumbersFileCannotBeWritten_TheSessionStillRuns()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        Directory.CreateDirectory(Path.Combine(folder.Path, "judge", run.Id, "1", "numbers.json"));

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Done);
        SingleReport(folder);
    }

    [Fact]
    public async Task RunAsync_TheFindingsFileCannotBeWritten_TheSessionStillRuns()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        var findings = Path.Combine(folder.Path, "judge", run.Id, "1", "findings.json");

        Directory.CreateDirectory(findings);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Done);
        SingleReport(folder);
    }

    [Fact]
    public async Task RunAsync_TheQuestionsFileCannotBeWritten_TheSessionStillRuns()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder);

        var questions = Path.Combine(folder.Path, "judge", run.Id, "1", "questions.json");

        Directory.CreateDirectory(questions);

        await judge.RunAsync(run.Id, JudgeMoment.AfterRound, 3, null);

        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Done);
        SingleReport(folder);
    }

    [Fact]
    public async Task ReadAnswerAsync_APressForAQuestion_ReturnsItWithWhatIsMissing()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Pressing(
            buttons,
            [
                (JudgeButtons.StillOpen, new { concern = "7.2", missing = "Say why." }),
                (JudgeButtons.Done, new { }),
            ],
            "judged"));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        var reading = await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        reading.Read.ShouldBeTrue();
        reading.StillOpen.ShouldBe([new OpenQuestion("7.2", "Say why.")]);

        var row = store.Of(run.Id).ShouldHaveSingleItem();

        row.Moment.ShouldBe(JudgeMoment.AfterAnswer);
        row.Outcome.ShouldBe(JudgeSessionOutcome.Done);
        row.Situations.ShouldHaveSingleItem().StillOpen.ShouldBe("7.2");
    }

    [Fact]
    public async Task ReadAnswerAsync_NothingPressed_ReadsWithNothingOpenAndWritesNoReport()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Judging(buttons, []));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        var reading = await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        reading.Read.ShouldBeTrue();
        reading.StillOpen.ShouldBeEmpty();

        var reports = Path.Combine(folder.Path, "conflict-reports");

        (Directory.Exists(reports) ? Directory.EnumerateFiles(reports) : []).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadAnswerAsync_AnAnswerAlreadyRead_DoesNotRunAgainAndReturnsWhatItStored()
    {
        var folder = NewFolder();
        var calls = 0;
        var (judge, store, _, _) = Make(folder, buttons =>
        {
            calls++;

            return ScriptedAgent.Pressing(
                buttons,
                [
                    (JudgeButtons.StillOpen, new { concern = "7.1", missing = "Say why." }),
                    (JudgeButtons.Done, new { }),
                ],
                "judged");
        });
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());
        var at = DecisionAt(store, run);

        await judge.ReadAnswerAsync(run.Id, at);

        var again = await judge.ReadAnswerAsync(run.Id, at);

        calls.ShouldBe(1);
        again.Read.ShouldBeTrue();
        again.StillOpen.ShouldBe([new OpenQuestion("7.1", "Say why.")]);
    }

    [Fact]
    public async Task ReadAnswerAsync_ASessionThatFails_IsNotReadAndKeepsTheDidNotRunReport()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, _ => ScriptedAgent.ThatCannotStart("no cli"));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        var reading = await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        reading.Read.ShouldBeFalse();
        reading.StillOpen.ShouldBeEmpty();
        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.DidNotRun);
        SingleReport(folder).ShouldNotBeNull();
    }

    [Fact]
    public async Task ReadAnswerAsync_ASessionThatNeverPressedDone_IsNotReadWhateverItPressed()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Pressing(
            buttons,
            [(JudgeButtons.StillOpen, new { concern = "7.1", missing = "Say why." })],
            "judged"));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        var reading = await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        reading.Read.ShouldBeFalse();
        reading.StillOpen.ShouldBeEmpty();
        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.DidNotRun);
    }

    [Fact]
    public async Task ReadAnswerAsync_ASessionThatNeverPressedDone_KeepsNoPressInItsDidNotRunReport()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Pressing(
            buttons,
            [(JudgeButtons.StillOpen, new { concern = "7.1", missing = "Say why." })],
            "judged"));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(SingleReport(folder)));
        var situations = json.RootElement.GetProperty("situations");

        situations.GetArrayLength().ShouldBe(1);
        situations[0].GetProperty("criterion").GetString().ShouldBe(JudgeCriteria.DidNotRun);
    }

    [Fact]
    public async Task ReadAnswerAsync_ASessionThatTimesOut_IsNotRead()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Pressing(
            buttons,
            [(JudgeButtons.Done, new { })],
            "judged",
            AgentOutcome.TimedOut));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        var reading = await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        reading.Read.ShouldBeFalse();
        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.DidNotRun);
    }

    [Fact]
    public async Task ReadAnswerAsync_ASessionStoppedByTheToken_IsDroppedAndNotRead()
    {
        var folder = NewFolder();
        using var stop = new CancellationTokenSource();
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(_ =>
        {
            stop.Cancel();

            throw new OperationCanceledException(stop.Token);
        }));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        var reading = await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run), stop.Token);

        reading.Read.ShouldBeFalse();
        store.Of(run.Id).ShouldHaveSingleItem().Outcome.ShouldBe(JudgeSessionOutcome.Dropped);
    }

    [Fact]
    public async Task ReadAnswerAsync_Always_HandsTheJudgeTheQuestionsAndTheChoice()
    {
        var folder = NewFolder();
        string? answer = null;
        string? prompt = null;
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(request =>
        {
            answer = File.ReadAllText(Path.Combine(request.WorkingDirectory, "answer.json"));
            prompt = request.Prompt;

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        using var json = JsonDocument.Parse(answer!);
        var questions = json.RootElement.GetProperty("questions");

        questions.GetArrayLength().ShouldBe(2);
        questions[0].GetProperty("id").GetString().ShouldBe("7.1");
        questions[0].GetProperty("kind").GetString().ShouldBe("judgeQuestion");
        questions[0].GetProperty("sentence").GetString().ShouldBe("Should the run go on?");
        questions[1].GetProperty("missingBefore").GetString().ShouldBe("Say which one.");
        json.RootElement.GetProperty("choice").GetString().ShouldBe("continueWithFeedback");
        prompt.ShouldNotBeNull().ShouldContain("still_open", Case.Sensitive);
    }

    [Fact]
    public async Task ReadAnswerAsync_ARunWithNoJudge_ReadsNothing()
    {
        var folder = NewFolder();
        var calls = 0;
        var (judge, store, _, _) = Make(folder, _ => new ScriptedAgent(_ =>
        {
            calls++;

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        }));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions(), judged: false);

        var reading = await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        reading.Read.ShouldBeFalse();
        calls.ShouldBe(0);
        store.Of(run.Id).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadAnswerAsync_APressItStores_IsNoQuestionAskedInItsSession()
    {
        var folder = NewFolder();
        var (judge, store, _, _) = Make(folder, buttons => ScriptedAgent.Pressing(
            buttons,
            [
                (JudgeButtons.StillOpen, new { concern = "7.1", missing = "Say why." }),
                (JudgeButtons.Done, new { }),
            ],
            "judged"));
        var run = StoredRun(store, folder, finished: true, extra: AnsweredQuestions());

        await judge.ReadAnswerAsync(run.Id, DecisionAt(store, run));

        var stored = store.Of(run.Id).ShouldHaveSingleItem();

        stored.Situations.ShouldContain(situation => situation.StillOpen == "7.1");
        JudgeQuestions.AskedIn(stored.Number, stored.Situations).ShouldBeEmpty();
    }

    /// <summary>A decision a person answered with feedback, asking one question for the first time and one again.</summary>
    private static RunStep AnsweredQuestions() => new()
    {
        Name = "Decide",
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Stage = RunStage.Delivery,
        Origin = RunStepOrigin.ConflictJudge,
        Detail = "The conflict judge has something to ask the person.",
        Decision = DecideAnswer.ContinueWithFeedback,
        Commit = "answer1",
        Concerns =
        [
            new PauseConcern
            {
                Id = "7.1",
                Kind = PauseConcernKind.JudgeQuestion,
                Sentence = "Should the run go on?",
                Seen = "The change ignores the card.",
                Reason = "rule-gap",
                Session = 1,
                Place = 0,
            },
            new PauseConcern
            {
                Id = "7.2",
                Kind = PauseConcernKind.ReviewerQuestion,
                Sentence = "Reviewer: scope: Is this too broad?",
                Missing = "Say which one.",
            },
        ],
    };

    /// <summary>A pause asking one judge's question, with what an earlier answer left unanswered when asked again.</summary>
    private static RunStep QuestionStep(
        string id,
        DecideAnswer? decision,
        string? missing = null,
        int session = 1,
        int place = 0) => new()
    {
        Name = "Decide",
        Kind = RunStepKind.Approve,
        Performer = RunPerformer.Person,
        Stage = RunStage.Delivery,
        Origin = RunStepOrigin.ConflictJudge,
        Detail = "The conflict judge has something to ask the person.",
        Decision = decision,
        Concerns =
        [
            new PauseConcern
            {
                Id = id,
                Kind = PauseConcernKind.JudgeQuestion,
                Sentence = "Should the run go on?",
                Seen = "The change ignores the card.",
                Reason = "rule-gap",
                Session = session,
                Place = place,
                Missing = missing,
            },
        ],
    };

    /// <summary>An agent that keeps the questions file a second session was handed.</summary>
    private static ScriptedAgent CapturingQuestionsAtSessionTwo(Action<string> captured) =>
        new(request =>
        {
            if (request.WorkingDirectory.EndsWith(Path.DirectorySeparatorChar + "2", StringComparison.Ordinal))
            {
                var file = Path.Combine(request.WorkingDirectory, "questions.json");

                if (File.Exists(file))
                {
                    captured(File.ReadAllText(file));
                }
            }

            return Task.FromResult<IReadOnlyList<AgentEvent>>(
                [new AgentRunFinished(AgentOutcome.Succeeded, "judged", TimeSpan.FromSeconds(2), 3, 0.1m, "session")]);
        });

    private static int DecisionAt(SqliteRunStore store, Run run) =>
        store.Find(run.Id)!.Steps.ToList().FindIndex(step => step.Name == "Decide");

    private static Run StoredRun(
        SqliteRunStore store,
        TempFolder folder,
        bool finished = false,
        string? effort = null,
        RunStep? extra = null,
        IReadOnlyList<RunStep>? more = null,
        string? directory = null,
        bool judged = true,
        string? level = null,
        RunPicks? picks = null)
    {
        var work = directory ?? Path.Combine(folder.Path, "work");
        Directory.CreateDirectory(Path.Combine(work, ".kncode", "runs"));

        var usual = RunBuilder.Usual().Identified("a3f21b9c");

        if (level is not null)
        {
            usual = usual.AtLevel(level);
        }

        if (picks is not null)
        {
            usual = usual.WithPicks(picks);
        }

        var run = (judged ? usual.JudgedBy("claude", "haiku", effort) : usual)
            .InDirectory(work)
            .CutFrom("main", "base1234")
            .Build();

        if (finished)
        {
            var succeeded = run.Steps.Select(step => step with { State = RunStepState.Succeeded }).ToList();

            if (extra is not null)
            {
                succeeded.Add(extra with { State = RunStepState.Succeeded });
            }

            if (more is not null)
            {
                succeeded.AddRange(more.Select(step => step with { State = RunStepState.Succeeded }));
            }

            run = run with { Steps = succeeded };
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

    private (ConflictJudge Judge, SqliteRunStore Store, ButtonServer Server, RecordingJudge Unused) Make(
        TempFolder folder,
        Func<ButtonServer, IAgentHarness> harness,
        IStepCommits? commits = null,
        ILockedFilesGuard? guard = null,
        IAgentModels? agentModels = null,
        IGitRunner? git = null,
        ITaskBriefBuilder? briefs = null)
    {
        var store = new SqliteRunStore(
            Path.Combine(folder.Path, "runs.db"),
            NullLogger<SqliteRunStore>.Instance,
            TimeProvider.System);
        var server = new ButtonServer(NullLogger<ButtonServer>.Instance) { EngineAddress = "http://127.0.0.1:9" };
        var data = DataFolder.Resolve(folder.Path);

        var judge = new ConflictJudge(
            store,
            new RunRecordFile(NullLogger<RunRecordFile>.Instance),
            briefs ?? new PretendBriefs(),
            commits ?? new PretendCommits(),
            guard ?? new HeldFiles([]),
            store,
            new TestAgentRegistry(harness(server)),
            agentModels ?? new PretendAgentModels(PretendAgentModels.Claude, PretendAgentModels.Opencode),
            server,
            new FixedOptions<JudgeOptions>(new JudgeOptions { TimeLimitMinutes = 15 }),
            data,
            TimeProvider.System,
            NullLogger<ConflictJudge>.Instance,
            git);

        return (judge, store, server, new RecordingJudge());
    }

    private sealed class RecordingJudge : IConflictJudge
    {
        public Task<IReadOnlyList<JudgeQuestion>> RunAsync(
            string runId,
            JudgeMoment moment,
            int followedPosition,
            JudgeRound? round,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<JudgeQuestion>>([]);

        public Task<AnswerReading> ReadAnswerAsync(
            string runId,
            int decisionPosition,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(AnswerReading.NotRead);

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

    /// <summary>An agent listing that fails, or stops with the token, so a test can see what follows.</summary>
    private sealed class FailingAgentModels(Func<CancellationToken, Exception> failure) : IAgentModels
    {
        public Task<IReadOnlyList<AgentEntry>> ListAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<IReadOnlyList<AgentEntry>>(failure(cancellationToken));
    }

    private sealed class HeldFiles(
        IReadOnlyList<string> locked,
        IReadOnlyDictionary<string, string>? allowedIds = null) : ILockedFilesGuard
    {
        public IReadOnlyList<string> PutBack { get; private set; } = [];

        public Task<IReadOnlyList<string>> HeldAsync(
            string directory,
            KnowledgeNetworkCode.Orchestration.Runs.RunModel.Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(locked);

        public Task<AllowedVersion> AllowedVersionAsync(
            string directory,
            KnowledgeNetworkCode.Orchestration.Runs.RunModel.Run run,
            string path,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AllowedVersion(allowedIds?.GetValueOrDefault(path), false));

        public Task<IReadOnlyList<string>> UnallowedAsync(
            string directory,
            KnowledgeNetworkCode.Orchestration.Runs.RunModel.Run run,
            string card,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(locked);

        public Task RestoreAllowedAsync(
            string directory,
            KnowledgeNetworkCode.Orchestration.Runs.RunModel.Run run,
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
