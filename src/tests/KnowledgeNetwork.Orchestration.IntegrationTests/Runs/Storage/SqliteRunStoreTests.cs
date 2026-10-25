using System.Reflection;
using System.Text.Json.Nodes;
using Dapper;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepMoves;
using KnowledgeNetwork.Orchestration.Runs.Storage;
using KnowledgeNetwork.Orchestration.TestSupport.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Storage;

/// <summary>
/// The SQLite store, checked against a real file rather than a stand-in — the point of this store
/// is that a restart can read what an earlier process wrote, and only a real file can prove that.
/// </summary>
/// <remarks>
/// Every test gets its own fresh folder under the system temp folder, per the rule that tests
/// never touch this machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>. Never
/// <c>:memory:</c> — an in-memory database vanishes with its connection, and this store opens a
/// new one per operation. <see cref="Dispose"/> lets go of the folder's pooled connections before
/// deleting it, because the pool otherwise keeps the file open and the delete fails.
/// </remarks>
public sealed class SqliteRunStoreTests : IDisposable
{
    /// <summary>The smallest <c>Runs</c> table this tool's wipe will accept as its own: the columns every layout has had.</summary>
    private static readonly string OldFileRunsTable =
        $"CREATE TABLE Runs ({string.Join(", ", RunsDatabaseLayout.RunsTableColumns.Select(column => $"{column} TEXT"))});";

    private readonly TempFolder _folder = new("kn-runs-");
    private readonly string _path;

    public SqliteRunStoreTests()
    {
        _path = Path.Combine(_folder.Path, "runs.db");
    }

    public void Dispose()
    {
        SqliteFiles.LetGoOfDatabasesIn(_folder.Path);

        _folder.Dispose();
    }

    /// <summary>
    /// Letting go of one folder's connections reaches the store's pool and a test's own
    /// connection to the same file, so a test can delete its folder without emptying every pool
    /// in the process — which is what lets the SQLite tests run side by side. On Windows the delete
    /// fails while a pooled connection still holds the file.
    /// </summary>
    [Fact]
    public void Constructor_ConnectionsLetGoByFolder_FileCanBeDeleted()
    {
        NewStore().Add(NewRun());

        using (var connection = new SqliteConnection($"Data Source={_path}"))
        {
            connection.Open();
        }

        SqliteFiles.LetGoOfDatabasesIn(_folder.Path);

        File.Delete(_path);

        File.Exists(_path).ShouldBeFalse();
    }

    [Fact]
    public void Find_AddedRun_ReturnsEveryField()
    {
        var store = NewStore();
        var run = NewRun();

        var stored = store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        AssertSameRun(stored, found!);
    }

    [Fact]
    public void Find_EveryStepFieldSet_ReadsEachBack()
    {
        // A step field the store forgets is lost on every read, so each one is filled and read back.
        var store = NewStore();
        var run = NewRun();
        var steps = run.Steps.ToList();

        var identity = steps[1].Id;

        var filled = EveryFieldSet.Filled(steps[1], NamesOf(StepExemptions));
        steps[1] = filled with { Id = identity };

        var added = store.Add(run with { Steps = steps, NextStepId = steps.Count + 1 }, start: false);

        var found = NewStore().Find(added.Id);

        found.ShouldNotBeNull();
        EveryFieldSet.ReadsBackTheSame(added, found!);
    }

    [Fact]
    public void Find_EveryRunFieldSet_ReadsEachBack()
    {
        // The run's own fields are columns, and their map is the one copy this test guards.
        var store = NewStore();
        var run = EveryFieldSet.Filled(NewRun(), NamesOf(RunExemptions));

        run = run with { NextStepId = run.Steps.Count + 1 };

        var added = store.Add(run, start: false);

        var found = NewStore().Find(added.Id);

        found.ShouldNotBeNull();
        EveryFieldSet.ReadsBackTheSame(added, found!);
    }

    [Fact]
    public void Add_Picks_RoundTripAfterTheStoreIsReopened()
    {
        var store = NewStore();
        var run = NewRun() with
        {
            Picks = new RunPicks
            {
                Writer = new AgentPick { Agent = "claude", Model = "sonnet", Effort = "high" },
                Reviewer = new AgentPick { Agent = "opencode", Model = "opencode/big-pickle", Effort = null },
                SecondReviewer = new AgentPick { Agent = "claude", Model = "opus", Effort = "max" },
            },
        };

        store.Add(run);

        var reopened = NewStore();
        var found = reopened.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Picks.ShouldBe(run.Picks);
    }

    [Fact]
    public void Find_StepsStoredWithoutAReviewerRole_ReadTheJourneyReviewer()
    {
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        // Stored as the second reviewer, so only the removal can make it read as the journey one.
        steps[3] = steps[3] with { ReviewerRole = ReviewerRole.Second };

        var run = NewRun() with { Steps = steps };

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "reviewerRole");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.ReviewerRole == null);
    }

    [Fact]
    public void Add_StepReviewerRole_RoundTripsIt()
    {
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        steps[3] = steps[3] with { ReviewerRole = ReviewerRole.Second };

        var run = NewRun() with { Steps = steps };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps[3].ReviewerRole.ShouldBe(ReviewerRole.Second);
    }

    [Fact]
    public void Add_StepCheckVerdict_RoundTripsIt()
    {
        // The verdict is stored on Check's own step, so a restart can tell a decision raised by a
        // blocked Check from one raised by a failed one. It rides in the one JSON step list, so no
        // version change is needed.
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        steps[4] = steps[4] with { CheckVerdict = CheckVerdict.Blocked };

        var run = NewRun() with { Steps = steps };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps[4].CheckVerdict.ShouldBe(CheckVerdict.Blocked);
    }

    [Fact]
    public void Find_StepsStoredWithoutACheckVerdict_ReadItAsNull()
    {
        // A row written before a Check could be blocked has no such field, and it reads as null
        // rather than making the row unreadable.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "checkVerdict");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.CheckVerdict == null);
    }

    [Fact]
    public void Add_StepReviewVerdict_RoundTripsIt()
    {
        // The verdict a reviewer pressed is stored on its Review step, so the pull request reads it
        // back rather than searching the reply again. It rides in the one JSON step list, so no
        // version change is needed.
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        steps[3] = steps[3] with { ReviewVerdict = ReviewVerdict.Revise };

        var run = NewRun() with { Steps = steps };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps[3].ReviewVerdict.ShouldBe(ReviewVerdict.Revise);
    }

    [Fact]
    public void Find_StepsStoredWithoutAReviewVerdict_ReadItAsNull()
    {
        // A row written before a verdict was recorded has no such field, and it reads as null rather
        // than making the row unreadable.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "reviewVerdict");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.ReviewVerdict == null);
    }

    [Fact]
    public void Add_StepFlagAndRepeat_RoundTripThem()
    {
        // A round with two reviewers is judged once the second has ended, so the first's flag and
        // its repeat are read back from its step. They ride in the one JSON step list.
        var store = NewStore();
        var steps = NewRun().Steps.ToList();
        var flag = new Flag { Category = "scope", Question = "Is this inside the card?" };

        steps[3] = steps[3] with { Flag = flag, HadNoProgress = true };

        store.Add(NewRun() with { Steps = steps });

        var found = store.Find(NewRun().Id)!.Steps[3];

        found.Flag.ShouldBe(flag);
        found.HadNoProgress.ShouldBeTrue();
    }

    [Fact]
    public void Find_StepsStoredWithoutAFlagOrARepeat_ReadThemAsNoFlagAndNoRepeat()
    {
        // A row written before they were recorded has neither field, and it reads as none rather
        // than making the row unreadable.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "flag");
        RemoveFromStoredSteps(run.Id, "hadNoProgress");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.Flag == null && !step.HadNoProgress);
    }

    [Fact]
    public void Find_StepWithFindings_ReadsThemBack()
    {
        // Every field of a report and an answer rides in the step's own JSON, so a restart reads the
        // same presses the review made.
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        steps[3] = steps[3] with
        {
            Findings = new StepFindings
            {
                Reports =
                [
                    new FindingReport
                    {
                        Id = "R1-1",
                        RaisedAgain = true,
                        Bucket = FindingBucket.Optional,
                        What = "the reader does not buffer",
                        File = "src/Reader.cs",
                        Line = 2,
                        Breaks = "the card asks for buffering",
                    },
                    new FindingReport
                    {
                        Bucket = FindingBucket.Nit,
                        What = "naming",
                        Failure = "ReaderTests.Buffers",
                    },
                ],
                Answers =
                [
                    new FindingAnswer { Id = "R1-1", Answer = FindingAnswerKind.Fixed, Because = "buffered it" },
                    new FindingAnswer { Id = "R1-2", Answer = FindingAnswerKind.NotFixed, Because = "src/Reader.cs:2" },
                    new FindingAnswer { Id = "R1-3", Answer = FindingAnswerKind.Dropped, Because = "the fix is right" },
                    new FindingAnswer { Id = "R1-4", Answer = FindingAnswerKind.StillOpen },
                    new FindingAnswer { Id = "R1-5", Answer = FindingAnswerKind.Duplicate, DuplicateOf = "R1-1" },
                ],
            },
        };

        var run = NewRun() with { Steps = steps };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();

        var findings = found!.Steps[3].Findings;

        findings.ShouldNotBeNull();
        findings!.Reports.Count.ShouldBe(2);
        findings.Reports[0].Id.ShouldBe("R1-1");
        findings.Reports[0].RaisedAgain.ShouldBeTrue();
        findings.Reports[0].Bucket.ShouldBe(FindingBucket.Optional);
        findings.Reports[0].File.ShouldBe("src/Reader.cs");
        findings.Reports[0].Line.ShouldBe(2);
        findings.Reports[0].Breaks.ShouldBe("the card asks for buffering");
        findings.Reports[1].Failure.ShouldBe("ReaderTests.Buffers");
        findings.Answers.Select(answer => answer.Answer).ShouldBe(
        [
            FindingAnswerKind.Fixed,
            FindingAnswerKind.NotFixed,
            FindingAnswerKind.Dropped,
            FindingAnswerKind.StillOpen,
            FindingAnswerKind.Duplicate,
        ]);
        findings.Answers[4].DuplicateOf.ShouldBe("R1-1");
    }

    [Fact]
    public void Find_CheckStepWithVerdictAndPresses_ReadsThemBackTheSame()
    {
        // A Check's answer and the failures it pressed ride together in the step's own JSON, so a
        // restart reads the same check the Fix after it was handed.
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        steps[4] = steps[4] with
        {
            CheckVerdict = CheckVerdict.Fail,
            Findings = new StepFindings
            {
                Reports =
                [
                    new FindingReport
                    {
                        Id = "C0-1",
                        Bucket = FindingBucket.MustFix,
                        What = "ReaderTests.Buffers fails",
                        Failure = "ReaderTests.Buffers",
                    },
                ],
            },
        };

        var run = NewRun() with { Steps = steps };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps[4].CheckVerdict.ShouldBe(CheckVerdict.Fail);
        found.Steps[4].Findings.ShouldNotBeNull();
        found.Steps[4].Findings!.Reports.ShouldHaveSingleItem().Failure.ShouldBe("ReaderTests.Buffers");
        found.Steps[4].Findings!.Reports[0].Id.ShouldBe("C0-1");
    }

    [Fact]
    public void Find_StepStoredWithoutFindings_ReadsAsNone()
    {
        // A row written before findings were recorded has no such field, and it reads as none rather
        // than making the row unreadable.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "findings");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.Findings == null);
    }

    [Fact]
    public void Add_StepFilesCommittedApart_RoundTripsThem()
    {
        // A Review's or Check's stray files ride in the one JSON step list, so no version change is
        // needed, exactly as the Check verdict does.
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        steps[3] = steps[3] with { FilesCommittedApart = ["notes.md", "artifacts/report.txt"] };

        var run = NewRun() with { Steps = steps };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps[3].FilesCommittedApart.ShouldBe(["notes.md", "artifacts/report.txt"]);
    }

    [Fact]
    public void Find_StepsStoredWithoutFilesCommittedApart_ReadThemAsNone()
    {
        // A row written before a Review or a Check committed a stray file apart has no such field,
        // and it reads as none rather than making the row unreadable.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "filesCommittedApart");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.FilesCommittedApart.Count == 0);
    }

    [Fact]
    public void Add_StepDecision_RoundTripsItByName()
    {
        // The answer is a word like every other stored word (RUN_STORE_DESIGN.md §5).
        var store = NewStore();
        var steps = NewRun().Steps.ToList();

        steps[3] = steps[3] with { Decision = DecideAnswer.ContinueWithFeedback };
        steps[4] = steps[4] with { Decision = DecideAnswer.ContinueWithoutResolution };

        var run = NewRun() with { Steps = steps };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.Select(step => step.Decision).ShouldBe([null, null, null, DecideAnswer.ContinueWithFeedback, DecideAnswer.ContinueWithoutResolution, null]);

        using var connection = Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = run.Id });

        stepsText.ShouldContain("\"decision\":\"ContinueWithFeedback\"", Case.Sensitive);
        stepsText.ShouldContain("\"decision\":\"ContinueWithoutResolution\"", Case.Sensitive);
    }

    [Fact]
    public void Find_IdInOtherCase_FindsRun()
    {
        var store = NewStore();
        var run = NewRun("A3F21B9C");

        store.Add(run);

        var found = store.Find("a3f21b9c");

        found.ShouldNotBeNull();
        found!.Id.ShouldBe("A3F21B9C");
    }

    [Fact]
    public void All_TwoRuns_ReturnsNewestFirst()
    {
        var store = NewStore();
        var older = NewRun("11111111") with { StartedAt = DateTimeOffset.UtcNow.AddMinutes(-5) };
        var newer = NewRun("22222222") with { StartedAt = DateTimeOffset.UtcNow };

        store.Add(older);
        store.Add(newer);

        var all = store.All();

        all.Select(run => run.Id).ShouldBe(["22222222", "11111111"]);
    }

    [Fact]
    public void Update_RunExists_AppliesAndReturnsStoredRun()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);

        var updated = store.Update(run.Id, current => current with { Branch = "run/renamed-branch" });

        updated.ShouldNotBeNull();
        updated!.Branch.ShouldBe("run/renamed-branch");
        store.Find(run.Id)!.Branch.ShouldBe("run/renamed-branch");
    }

    [Fact]
    public void Update_NoSuchRun_ReturnsNull()
    {
        var store = NewStore();

        store.Update("deadbeef", current => current).ShouldBeNull();
    }

    [Fact]
    public void Remove_Always_DeletesAndReportsWhetherFound()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);

        store.Remove(run.Id).ShouldBeTrue();
        store.Find(run.Id).ShouldBeNull();
        store.Remove(run.Id).ShouldBeFalse();
    }

    [Fact]
    public void Find_NewStoreInstance_ReadsBackIdentically()
    {
        var run = NewRun();

        var stored = NewStore().Add(run);

        // A brand-new instance, as if the process had restarted, opening the same file.
        var afterRestart = NewStore();
        var found = afterRestart.Find(run.Id);

        found.ShouldNotBeNull();
        AssertSameRun(stored, found!);
    }

    [Fact]
    public void Add_Always_StoresStepWordsNotNumbers()
    {
        var store = NewStore();
        var run = NewRun().Succeeded(0, "Copied the repository and cut a branch.");

        StoredRuns.AddWithMoves(store, run);

        using var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id",
            new { Id = run.Id });

        stepsText.ShouldContain("\"Prepare\"", Case.Sensitive);
        stepsText.ShouldContain("\"Plan\"", Case.Sensitive);
        stepsText.ShouldContain("\"Succeeded\"", Case.Sensitive);
    }

    [Fact]
    public void All_CorruptSteps_SkipsRowAndReturnsRest()
    {
        var store = NewStore();
        var good = NewRun("11111111");
        var damaged = NewRun("22222222");

        store.Add(good);
        store.Add(damaged);
        CorruptSteps(damaged.Id);

        var all = store.All();

        all.Select(run => run.Id).ShouldBe([good.Id]);
    }

    [Fact]
    public void Find_CorruptSteps_ReturnsNull()
    {
        var store = NewStore();
        var damaged = NewRun();

        store.Add(damaged);
        CorruptSteps(damaged.Id);

        store.Find(damaged.Id).ShouldBeNull();
    }

    [Fact]
    public void Find_RowWithAStepOfARemovedOrigin_SkipsTheRun()
    {
        // A hand-written row naming an origin this code no longer knows cannot be walked under any
        // rules, so it is skipped with the other unreadable rows rather than read as something else.
        var logger = new RecordingLogger<SqliteRunStore>();
        var store = new SqliteRunStore(_path, logger, TimeProvider.System);
        var good = NewRun("11111111");
        var removed = NewRun("22222222");

        store.Add(good);
        store.Add(removed);
        SetStepOrigin(removed.Id, "CheckLoop");

        store.Find(removed.Id).ShouldBeNull();
        store.All().Select(run => run.Id).ShouldBe([good.Id]);
        logger.Entries.ShouldContain(entry => entry.Message.Contains("could not be read", StringComparison.Ordinal));
    }

    [Fact]
    public void Find_StepsWithoutStage_SkipsTheRow()
    {
        // Every row since the fresh start has a stage, so one without is damaged, and never read as
        // stage Plan, its zero value.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "stage");

        store.Find(run.Id).ShouldBeNull();
    }

    [Fact]
    public void Find_StepsWithoutAnIdentity_SkipsTheRow()
    {
        // A row without a step identity is damaged, and never read as identity 0.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "id");

        store.Find(run.Id).ShouldBeNull();
    }

    [Fact]
    public void Find_StepsAsVersion11WroteThem_ReadBackTheSame()
    {
        // What layout 11 wrote still means the same step, including a key #591 removed and the
        // duration the store works out itself.
        const string version11 = """
            [
              {
                "id": 3,
                "name": "Filled",
                "kind": "Edit",
                "performer": "Agent",
                "stage": "Implementation",
                "agent": "claude",
                "model": "claude-sonnet-5",
                "effort": "high",
                "maxFixes": 4,
                "origin": "ReviewLoop",
                "round": 2,
                "blockPart": "Reviews",
                "reviewerRole": "Second",
                "checkVerdict": "Fail",
                "reviewVerdict": "Revise",
                "flag": { "category": "scope", "question": "Is this in scope?" },
                "hadNoProgress": true,
                "findings": {
                  "reports": [
                    {
                      "id": "C0-1",
                      "raisedAgain": true,
                      "bucket": "MustFix",
                      "what": "The reader buffers.",
                      "file": "src/reader.cs",
                      "line": 12,
                      "breaks": "The card says unbuffered.",
                      "failure": "ReaderTests.Buffers"
                    }
                  ],
                  "answers": [
                    {
                      "id": "C0-1",
                      "answer": "Fixed",
                      "because": "Now unbuffered.",
                      "duplicateOf": null
                    }
                  ]
                },
                "state": "Succeeded",
                "attempt": 2,
                "startCommit": "c0ffee1",
                "startedAt": "2026-09-30T12:00:00+00:00",
                "finishedAt": "2026-09-30T12:00:02.5+00:00",
                "detail": "Did the work.",
                "askedWhenCancelled": "What now?",
                "commit": "abc1234",
                "filesCommittedApart": ["docs/note.md"],
                "decision": "ContinueWithFeedback",
                "forACheck": true,
                "conflictedFiles": ["src/conflict.cs"],
                "concerns": [
                  {
                    "id": "3.1",
                    "kind": "JudgeQuestion",
                    "sentence": "Is this allowed?",
                    "seen": "The change ignores the card.",
                    "reason": "rule-gap",
                    "session": 1,
                    "place": 0,
                    "file": "CLAUDE.md",
                    "earlierAllowNoLongerApplies": true,
                    "answer": "Allow",
                    "missing": "Say whether it stays."
                  }
                ],
                "endedLoop": "LandLoop",
                "reviewerQuestion": true,
                "sessionId": "session-1",
                "ranWith": {
                  "program": "claude-code 2.1.269",
                  "model": "claude-sonnet-5",
                  "effort": "high"
                },
                "queueReleasedAt": "2026-09-30T12:00:03+00:00",
                "durationSeconds": 2.5,
                "heldFiles": ["CLAUDE.md"]
              }
            ]
            """;

        var store = NewStore();
        var run = store.Add(NewRun());

        using (var connection = Open())
        {
            connection.Execute(
                "UPDATE Runs SET Steps = @Steps WHERE Id = @Id",
                new { Steps = version11, Id = run.Id });
        }

        var step = NewStore().Find(run.Id)!.Steps.ShouldHaveSingleItem();

        EveryFieldSet.ReadsBackTheSame(
            new RunStep
            {
                Id = 3,
                Name = "Filled",
                Kind = RunStepKind.Edit,
                Performer = RunPerformer.Agent,
                Stage = RunStage.Implementation,
                Agent = "claude",
                Model = "claude-sonnet-5",
                Effort = "high",
                MaxFixes = 4,
                Origin = RunStepOrigin.ReviewLoop,
                Round = 2,
                BlockPart = RunStepBlockPart.Reviews,
                ReviewerRole = ReviewerRole.Second,
                CheckVerdict = CheckVerdict.Fail,
                ReviewVerdict = ReviewVerdict.Revise,
                Flag = new Flag { Category = "scope", Question = "Is this in scope?" },
                HadNoProgress = true,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Id = "C0-1",
                            RaisedAgain = true,
                            Bucket = FindingBucket.MustFix,
                            What = "The reader buffers.",
                            File = "src/reader.cs",
                            Line = 12,
                            Breaks = "The card says unbuffered.",
                            Failure = "ReaderTests.Buffers",
                        },
                    ],
                    Answers =
                    [
                        new FindingAnswer
                        {
                            Id = "C0-1",
                            Answer = FindingAnswerKind.Fixed,
                            Because = "Now unbuffered.",
                            DuplicateOf = null,
                        },
                    ],
                },
                State = RunStepState.Succeeded,
                Attempt = 2,
                StartCommit = "c0ffee1",
                StartedAt = new DateTimeOffset(2026, 9, 30, 12, 0, 0, TimeSpan.Zero),
                FinishedAt = new DateTimeOffset(2026, 9, 30, 12, 0, 2, 500, TimeSpan.Zero),
                Detail = "Did the work.",
                AskedWhenCancelled = "What now?",
                Commit = "abc1234",
                FilesCommittedApart = ["docs/note.md"],
                Decision = DecideAnswer.ContinueWithFeedback,
                ForACheck = true,
                ConflictedFiles = ["src/conflict.cs"],
                Concerns =
                [
                    new PauseConcern
                    {
                        Id = "3.1",
                        Kind = PauseConcernKind.JudgeQuestion,
                        Sentence = "Is this allowed?",
                        Seen = "The change ignores the card.",
                        Reason = "rule-gap",
                        Session = 1,
                        Place = 0,
                        File = "CLAUDE.md",
                        EarlierAllowNoLongerApplies = true,
                        Answer = DecideAnswer.Allow,
                        Missing = "Say whether it stays.",
                    },
                ],
                EndedLoop = RunStepOrigin.LandLoop,
                ReviewerQuestion = true,
                SessionId = "session-1",
                RanWith = new StepRanWith
                {
                    Program = "claude-code 2.1.269",
                    Model = "claude-sonnet-5",
                    Effort = "high",
                },
                QueueReleasedAt = new DateTimeOffset(2026, 9, 30, 12, 0, 3, TimeSpan.Zero),
            },
            step);
    }

    [Fact]
    public void All_StepsWithoutStage_SkipsTheRow()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "stage");

        store.All().ShouldBeEmpty();
    }

    [Fact]
    public void Find_StepsWithStages_KeepsStages()
    {
        var store = NewStore();

        var run = (NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        }).Numbered();

        var stored = store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.Select(step => step.Stage).ShouldBe(run.Steps.Select(step => step.Stage));
        AssertSameRun(stored, found!);
    }

    [Fact]
    public void Constructor_UserVersionAboveTheCurrent_Throws()
    {
        using (var connection = new SqliteConnection($"Data Source={_path}"))
        {
            connection.Open();
            connection.Execute($"{OldFileRunsTable} PRAGMA user_version = 12;");
        }

        var exception = Should.Throw<RunsDatabaseRefusedException>(NewStore).ShouldBeOfType<RunsDatabaseRefusedException>();

        exception.Problem.ShouldBe(RunsDatabaseProblem.Newer);
        exception.Version.ShouldBe(12);
        exception.Message.ShouldContain("newer version of this tool", Case.Sensitive);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(9)]
    public void Constructor_VersionedFileWhoseRunsTableIsAnotherProgramsOwn_IsLeftAlone(int version)
    {
        // Runs is a common name, so a table called that proves nothing without this tool's columns.
        using (var connection = Open())
        {
            connection.Execute($"CREATE TABLE Runs (Id TEXT, Distance REAL); PRAGMA user_version = {version};");
        }

        var exception = Should.Throw<RunsDatabaseRefusedException>(NewStore).ShouldBeOfType<RunsDatabaseRefusedException>();

        exception.Problem.ShouldBe(RunsDatabaseProblem.ForeignTables);

        using var after = Open();

        after.ExecuteScalar<long>("PRAGMA user_version").ShouldBe(version);
        after.Query<string>("SELECT name FROM pragma_table_info('Runs')").ShouldBe(["Id", "Distance"]);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(9)]
    public void Constructor_VersionedFileWithNoRunsTable_IsAnotherProgramsAndLeftAlone(int version)
    {
        // Other programs keep their own number in the layout version's place, so a number alone is
        // not enough to offer to wipe a file.
        using (var connection = Open())
        {
            connection.Execute($"CREATE TABLE Cookies (Id TEXT NOT NULL PRIMARY KEY); PRAGMA user_version = {version};");
        }

        var exception = Should.Throw<RunsDatabaseRefusedException>(NewStore).ShouldBeOfType<RunsDatabaseRefusedException>();

        exception.Problem.ShouldBe(RunsDatabaseProblem.ForeignTables);
        exception.Message.ShouldContain("was not made by this tool", Case.Sensitive);

        using var after = Open();

        after.ExecuteScalar<long>("PRAGMA user_version").ShouldBe(version);
        after.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'").ShouldBe(["Cookies"]);
    }

    [Fact]
    public void Find_AfterRestart_KeepsChosenAgent()
    {
        var run = NewRun() with { Agent = "opencode" };

        NewStore().Add(run);

        NewStore().Find(run.Id)!.Agent.ShouldBe("opencode");
    }

    [Fact]
    public void Add_RunStartedFromStatus_RoundTripsIt()
    {
        var run = NewRun() with { StartedFromStatus = "In progress" };

        NewStore().Add(run);

        NewStore().Find(run.Id)!.StartedFromStatus.ShouldBe("In progress");
    }

    [Fact]
    public void Find_AfterRestart_KeepsTheReviewsBound()
    {
        // The review loop reads its bound off the run's own Review step, so a run retried after a
        // restart must still find it there.
        var run = NewRun();

        NewStore().Add(run);

        NewStore().Find(run.Id)!.Steps.Select(step => step.MaxFixes).ShouldBe([null, null, null, Workflow.DefaultMaxFixes, null, null]);
    }

    [Fact]
    public void Add_StepNamesAgentModelAndEffort_RoundTripsThem()
    {
        var store = NewStore();

        var run = NewRun() with
        {
            Steps = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan()
                    .ByAgent("opencode")
                    .UsingModel("opencode/deepseek-v4-flash-vision-exp")
                    .UsingEffort("high"),
                StepBuilder.Land())
                .Build()
                .Steps,
        };

        store.Add(run);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps[1].Agent.ShouldBe("opencode");
        found.Steps[1].Model.ShouldBe("opencode/deepseek-v4-flash-vision-exp");
        found.Steps[1].Effort.ShouldBe("high");

        // A step that names none stays null — the run's default — rather than an empty string.
        found.Steps[0].Agent.ShouldBeNull();
        found.Steps[2].Model.ShouldBeNull();
        found.Steps[2].Effort.ShouldBeNull();
    }

    [Fact]
    public void Add_StepRanWith_RoundTripsIt()
    {
        var store = NewStore();

        var ran = new StepRanWith { Program = "claude-code 2.1.269", Model = "claude-sonnet-5", Effort = "xhigh" };
        var run = NewRun();
        var agentStep = run.Steps.ToList().FindIndex(step => step.Performer == RunPerformer.Agent);

        store.Add(run.WithStep(agentStep, step => step with { RanWith = ran }));

        var found = store.Find(run.Id)!;

        found.Steps[agentStep].RanWith.ShouldBe(ran);

        // A step that never ran has nothing to say about what it ran with.
        found.Steps[0].RanWith.ShouldBeNull();
    }

    [Fact]
    public void Find_StepsStoredWithoutAgentModelOrEffort_ReadBackAsNull()
    {
        // The shape every row written before a step could name an agent has. No database upgrade is
        // involved: the step list is one JSON column, and a list grows a field.
        var store = NewStore();

        var run = NewRun() with
        {
            Steps = RunBuilder.WithSteps(
                StepBuilder.Prepare(),
                StepBuilder.Plan().ByAgent("opencode").UsingModel("a-model").UsingEffort("high"),
                StepBuilder.Land())
                .Build()
                .Steps,
        };

        store.Add(run);
        RemoveAgentModelAndEffortFromStoredSteps(run.Id);

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.Agent == null);
        found.Steps.ShouldAllBe(step => step.Model == null);
        found.Steps.ShouldAllBe(step => step.Effort == null);
    }

    [Fact]
    public void Constructor_NewFile_CreatesTheCurrentVersionWithItsTables()
    {
        NewStore();

        using var connection = Open();

        connection.ExecuteScalar<long>("PRAGMA user_version").ShouldBe(RunsDatabaseLayout.Version);

        connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name").ShouldBe(["JudgeSessions", "Runs", "StepCosts", "StepMoves"]);

        // Exactly RUN_STORE_DESIGN.md §11's columns, in its order.
        connection.Query<string>("SELECT name FROM pragma_table_info('StepMoves') ORDER BY cid").ShouldBe([
                "RunId", "Number", "PositionWhenWritten", "StepId", "FromState", "Event", "ToState", "MovedAt",
                "BranchCommit",
            ]);

        // And exactly §14's columns, in its order.
        connection.Query<string>("SELECT name FROM pragma_table_info('StepCosts') ORDER BY cid").ShouldBe([
                "RunId", "Number", "PositionWhenWritten", "StepId", "Attempt", "Kind", "Name", "Origin", "Round", "Agent",
                "Program", "Model", "Effort", "Outcome", "FinishedAt", "DurationMs", "ModelMs", "Turns",
                "SizeInDollars", "InputTokens", "OutputTokens", "CacheReadTokens", "CacheWriteTokens",
                "ReasoningTokens",
            ]);

        // §17: a run keeps the next identity to give and the steps it dropped, and the history
        // tables are guarded by the database itself.
        connection.Query<string>("SELECT name FROM pragma_table_info('Runs') ORDER BY cid").TakeLast(3).ShouldBe(["Steps", "NextStepId", "DroppedSteps"]);
        connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'trigger' ORDER BY name").ShouldBe([
                "JudgeSessionsAreCompletedOnce", "JudgeSessionsStayWhileTheirRunDoes",
                "StepCostsAreNeverChanged", "StepCostsStayWhileTheirRunDoes",
                "StepMovesAreNeverChanged", "StepMovesStayWhileTheirRunDoes",
            ]);
    }

    [Fact]
    public void Constructor_NewFile_RefusesToChangeAMoveRow()
    {
        // A run's history is written once (#373): the database refuses an update from any code.
        var store = NewStore();
        var run = store.Add(NewRun());

        using var connection = Open();

        var exception = Should.Throw<SqliteException>(() => connection.Execute(
            "UPDATE StepMoves SET PositionWhenWritten = 9 WHERE RunId = @Id", new { run.Id })).ShouldBeOfType<SqliteException>();

        exception.Message.ShouldContain("written once and never changed", Case.Sensitive);
    }

    [Fact]
    public void Constructor_NewFile_RefusesToChangeACostRow()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Record(Cost(run.Id));

        using var connection = Open();

        var exception = Should.Throw<SqliteException>(() => connection.Execute(
            "UPDATE StepCosts SET PositionWhenWritten = 9 WHERE RunId = @Id", new { run.Id })).ShouldBeOfType<SqliteException>();

        exception.Message.ShouldContain("written once and never changed", Case.Sensitive);
    }

    [Fact]
    public void Constructor_NewFile_RefusesToDeleteALiveRunsHistory()
    {
        // Only the run's own removal takes its rows, and only once the run is gone.
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Record(Cost(run.Id));

        using var connection = Open();

        Should.Throw<SqliteException>(() => connection.Execute(
                "DELETE FROM StepMoves WHERE RunId = @Id", new { run.Id })).ShouldBeOfType<SqliteException>()
            .Message.ShouldContain("deleted only with its run", Case.Sensitive);
        Should.Throw<SqliteException>(() => connection.Execute(
                "DELETE FROM StepCosts WHERE RunId = @Id", new { run.Id })).ShouldBeOfType<SqliteException>()
            .Message.ShouldContain("deleted only with its run", Case.Sensitive);

        store.Moves(run.Id).ShouldHaveSingleItem();
        CostRows(run.Id).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void Constructor_PreviousVersionFile_IsRefusedAsOlder(int version)
    {
        // The old words are not the new ones, an old Resume row must never be read as un-pausing a
        // run, and a version 6 run may sit between a step's ending and its loop's steps (#194), so
        // no earlier layout is read or mapped: the start offers to wipe the file instead.
        using (var connection = Open())
        {
            connection.Execute($"{OldFileRunsTable} PRAGMA user_version = {version};");
        }

        var exception = Should.Throw<RunsDatabaseRefusedException>(NewStore).ShouldBeOfType<RunsDatabaseRefusedException>();

        exception.Problem.ShouldBe(RunsDatabaseProblem.Older);
        exception.Version.ShouldBe(version);
        exception.DatabasePath.ShouldBe(_path);
        exception.Message.ShouldContain("older version of this tool", Case.Sensitive);
        exception.Message.ShouldContain($"'{_path}'", Case.Sensitive);
        exception.Message.ShouldContain("Wiping it loses only this checkout's working memory", Case.Sensitive);
        exception.Message.ShouldContain("changes that were never committed", Case.Sensitive);
        exception.Message.ShouldContain("stay on the run's branch in the shared clone", Case.Sensitive);
    }

    [Fact]
    public void Constructor_PreviousVersionFileWithRows_LeavesItIntactAfterTheRefusal()
    {
        // The refusal tells the person to delete the file, so it must not have changed or dropped
        // anything first: the rows are the only record of a live run's working copy and branch.
        var store = NewStore();

        StoredRuns.AddWithMoves(store, NewRun().Succeeded(0, "Copied.").Succeeded(1, "Planned.").Starting(2));

        using (var connection = Open())
        {
            connection.Execute("PRAGMA user_version = 6;");
        }

        var before = StoredRows();

        before.Runs.ShouldNotBeEmpty();
        before.Moves.ShouldNotBeEmpty();

        Should.Throw<RunsDatabaseRefusedException>(NewStore).ShouldBeOfType<RunsDatabaseRefusedException>();

        var after = StoredRows();

        after.Runs.ShouldBe(before.Runs);
        after.Moves.ShouldBe(before.Moves);

        using var reopened = Open();

        reopened.ExecuteScalar<long>("PRAGMA user_version").ShouldBe(6);
    }

    [Fact]
    public void Constructor_VersionZeroFileWithTables_IsRefusedAndLeftAlone()
    {
        // A restored dump carries tables and no version. Starting afresh would drop rows nobody
        // asked to lose, so it is refused with a sentence and not touched.
        using (var connection = Open())
        {
            connection.Execute(
                """
                CREATE TABLE Runs (Id TEXT NOT NULL PRIMARY KEY);
                INSERT INTO Runs (Id) VALUES ('keep-me');
                """);
        }

        var exception = Should.Throw<RunsDatabaseRefusedException>(NewStore).ShouldBeOfType<RunsDatabaseRefusedException>();

        exception.Problem.ShouldBe(RunsDatabaseProblem.ForeignTables);
        exception.Message.ShouldContain("holds tables but no layout version", Case.Sensitive);
        exception.Message.ShouldContain("was not made by this tool", Case.Sensitive);
        exception.Message.ShouldContain($"'{_path}'", Case.Sensitive);
        exception.Message.ShouldContain("runs.db-wal and runs.db-shm", Case.Sensitive);

        using var after = Open();

        after.ExecuteScalar<long>("PRAGMA user_version").ShouldBe(0);
        after.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'").ShouldBe(["Runs"]);
        after.Query<string>("SELECT Id FROM Runs").ShouldBe(["keep-me"]);
    }

    [Fact]
    public void Add_NewRun_StartsPrepareAndRecordsTheFirstMove()
    {
        var store = NewStore();

        var stored = store.Add(NewRun());

        stored.Steps[0].State.ShouldBe(RunStepState.Running);
        stored.Steps[0].StartedAt.ShouldNotBeNull();
        stored.Steps.Skip(1).ShouldAllBe(step => step.State == RunStepState.Waiting);
        store.Find(stored.Id)!.Steps[0].State.ShouldBe(RunStepState.Running);

        var move = store.Moves(stored.Id).ShouldHaveSingleItem();

        move.RunId.ShouldBe(stored.Id);
        move.Number.ShouldBe(1);
        move.PositionWhenWritten.ShouldBe(0);
        move.FromState.ShouldBe(RunStepState.Waiting);
        move.Event.ShouldBe(StepEvent.Start);
        move.ToState.ShouldBe(RunStepState.Running);

        // Prepare has no starting point: there is no working copy yet.
        move.BranchCommit.ShouldBeNull();
    }

    [Fact]
    public void Add_Always_StoresTheMovesWordsNotNumbers()
    {
        // Dapper would store an enum as its number; every stored word is its name (RUN_STORE_DESIGN.md §5).
        var run = NewStore().Add(NewRun());

        using var connection = Open();

        var row = connection.QuerySingle<(string FromState, string Event, string ToState, string Type)>(
            "SELECT FromState, Event, ToState, typeof(Event) FROM StepMoves WHERE RunId = @Id",
            new { Id = run.Id });

        row.ShouldBe(("Waiting", "Start", "Running", "text"));
    }

    [Fact]
    public void Add_StepNotWaiting_Throws()
    {
        // Every state is reached by a recorded move, so a run cannot arrive with one already made.
        var store = NewStore();

        Should.Throw<ArgumentException>(() => store.Add(NewRun().Succeeded(0, "Copied."))).ShouldBeOfType<ArgumentException>();
        store.Find(NewRun().Id).ShouldBeNull();
    }

    [Fact]
    public void Add_FirstStepIsAPersons_Throws()
    {
        // A run is saved with its first step running, and a person's step never runs.
        var store = NewStore();
        var run = NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
        };

        Should.Throw<ArgumentException>(() => store.Add(run)).ShouldBeOfType<ArgumentException>();
        store.Find(run.Id).ShouldBeNull();
        store.Moves(run.Id).ShouldBeEmpty();
    }

    [Fact]
    public void Add_NotStarted_LeavesEveryStepWaitingAndRecordsNoMove()
    {
        // A queued run is stored with no move at all; its Prepare begins later by the ordinary Start.
        var store = NewStore();

        var stored = store.Add(NewRun(), start: false);

        stored.Steps.ShouldAllBe(step => step.State == RunStepState.Waiting);
        store.Find(stored.Id)!.Steps.ShouldAllBe(step => step.State == RunStepState.Waiting);
        store.Moves(stored.Id).ShouldBeEmpty();
    }

    [Fact]
    public void Find_StepWithQueueReleasedAt_ReadsItBack()
    {
        // The mark is in the step's JSON, so a hold released before a restart is still released after.
        var store = NewStore();

        var releasedAt = new DateTimeOffset(2026, 10, 2, 9, 30, 0, TimeSpan.Zero);
        var run = NewRun().WithStep(1, step => step with { QueueReleasedAt = releasedAt });

        store.Add(run);

        var found = store.Find(run.Id)!;

        found.Steps[1].QueueReleasedAt.ShouldBe(releasedAt);
        found.Steps[0].QueueReleasedAt.ShouldBeNull();
    }

    [Fact]
    public void Move_AllowedMove_WritesTheStateAndTheNextMove()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        var moved = MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied the repository."));

        moved.Steps[0].State.ShouldBe(RunStepState.Succeeded);
        moved.Steps[0].Detail.ShouldBe("Copied the repository.");
        moved.Steps[0].FinishedAt.ShouldNotBeNull();

        var found = store.Find(run.Id)!;

        found.Steps[0].State.ShouldBe(RunStepState.Succeeded);
        found.Steps[0].Detail.ShouldBe("Copied the repository.");

        var move = store.Moves(run.Id)[^1];

        move.Number.ShouldBe(2);
        (move.FromState, move.Event, move.ToState).ShouldBe((RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded));
    }

    [Fact]
    public void Move_RequestFix_EndsTheCheckWithTheSentence()
    {
        // A Check that asked for a fix is done, and never succeeded: a Fix and another Check follow.
        var store = NewStore();
        var run = StoredRuns.AddWithMoves(store, NewRun()
            .Succeeded(0, "Copied.")
            .Succeeded(1, "Planned.")
            .Succeeded(2, "Edited.")
            .Succeeded(3, "Reviewed.")
            .Starting(4));

        var moved = MovedRun(store.Move(run.Id, 4, StepEvent.RequestFix, "The checks failed. A fix and another check follow."));

        moved.Steps[4].State.ShouldBe(RunStepState.FixRequested);
        moved.Steps[4].FinishedAt.ShouldNotBeNull();
        moved.Steps[4].Detail.ShouldBe("The checks failed. A fix and another check follow.");
        moved.Steps[5].State.ShouldBe(RunStepState.Waiting);
    }

    [Fact]
    public void Move_Interrupt_EndsTheStepAndLeavesTheRestWaiting()
    {
        var store = NewStore();
        var run = StoredRuns.AddWithMoves(store, NewRun()
            .Succeeded(0, "Copied.")
            .Succeeded(1, "Planned.")
            .Starting(2));

        var moved = MovedRun(store.Move(run.Id, 2, StepEvent.Interrupt, "The tool was stopped before this step finished."));

        moved.Steps[2].State.ShouldBe(RunStepState.Interrupted);
        moved.Steps[2].FinishedAt.ShouldNotBeNull();
        moved.Steps[2].Detail.ShouldBe("The tool was stopped before this step finished.");
        moved.Steps.Skip(3).ShouldAllBe(step => step.State == RunStepState.Waiting);
    }

    [Fact]
    public void Move_RefusedMove_WritesNothingAndReturnsTheState()
    {
        // Prepare is running, and a running step is never answered.
        var store = NewStore();
        var run = store.Add(NewRun());

        var result = store.Move(run.Id, 0, StepEvent.Answer, "An answer.");

        var refused = result.ShouldBeOfType<MoveResult.Refused>();

        refused.State.ShouldBe(RunStepState.Running);
        string.IsNullOrWhiteSpace(refused.Detail).ShouldBeFalse();

        AssertSameRun(run, store.Find(run.Id)!);
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Move_StartBeforeTheStepAheadIsDone_RefusesAndWritesNothing()
    {
        // A step starts only when every step before it is done (STEP_MOVES_SPEC.md §2), and
        // Prepare is still running.
        var store = NewStore();
        var run = store.Add(NewRun());

        var refused = store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1").ShouldBeOfType<MoveResult.Refused>();

        refused.State.ShouldBe(RunStepState.Waiting);
        refused.Detail.ShouldContain("Prepare", Case.Sensitive);

        AssertSameRun(run, store.Find(run.Id)!);
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Move_AnswerBeforeTheStepAheadIsDone_RefusesAndWritesNothing()
    {
        // Answering is how a gate is passed, so a gate the run has not walked to cannot be.
        var store = NewStore();
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        var before = store.Moves(run.Id).Count;
        var refused = store.Move(run.Id, 2, StepEvent.Answer, "Go ahead.").ShouldBeOfType<MoveResult.Refused>();

        refused.State.ShouldBe(RunStepState.Waiting);
        refused.Detail.ShouldContain("Plan", Case.Sensitive);
        store.Find(run.Id)!.Steps[2].State.ShouldBe(RunStepState.Waiting);
        store.Moves(run.Id).Count.ShouldBe(before);
    }

    [Fact]
    public void Move_NoStepAtThePosition_Refuses()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        var refused = store.Move(run.Id, run.Steps.Count, StepEvent.Start).ShouldBeOfType<MoveResult.Refused>();

        refused.State.ShouldBeNull();
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Move_StartWithAStartCommit_WritesItToTheStepAndTheMove()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        var moved = MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));

        moved.Steps[1].StartCommit.ShouldBe("c0ffee1");
        store.Find(run.Id)!.Steps[1].StartCommit.ShouldBe("c0ffee1");
        store.Moves(run.Id)[^1].BranchCommit.ShouldBe("c0ffee1");
    }

    [Fact]
    public void Move_FinishRecordingACommit_WritesItToTheMove()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));

        var moved = MovedRun(store.Move(
            run.Id, 1, StepEvent.Finish, "Wrote a plan.",
            otherChanges: current => current.Recording(1, "beefed2", "sess-1")));

        moved.Steps[1].Commit.ShouldBe("beefed2");
        moved.Steps[1].SessionId.ShouldBe("sess-1");

        // The step keeps its starting point, and the move carries where the attempt ended.
        moved.Steps[1].StartCommit.ShouldBe("c0ffee1");
        store.Moves(run.Id)[^1].BranchCommit.ShouldBe("beefed2");
    }

    [Fact]
    public void Move_FailAfterARetryWithNoCommit_RecordsNoCommit()
    {
        // A step's fields are its current attempt's, so an ending that made no commit after a retry
        // never carries the first attempt's commit.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(
            run.Id, 1, StepEvent.Fail, "The plan step failed.",
            otherChanges: current => current.Recording(1, "beefed2", null)));
        MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "beefed2"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Fail, "The plan step failed again."));

        store.Moves(run.Id)[^1].BranchCommit.ShouldBeNull();
        store.Find(run.Id)!.Steps[1].Commit.ShouldBeNull();
    }

    [Fact]
    public void Move_OtherChangesChangeAState_ThrowsAndWritesNothing()
    {
        // A bug in the caller, not a refusal: a state changes only by the move itself.
        var store = NewStore();
        var run = store.Add(NewRun());

        Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.WithStep(1, step => step with { State = RunStepState.Running }))).ShouldBeOfType<InvalidOperationException>();

        AssertSameRun(run, store.Find(run.Id)!);
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Move_RemovedRun_ReturnsNoSuchRun()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Remove(run.Id);

        store.Move(run.Id, 0, StepEvent.Finish, "Copied.").ShouldBeOfType<MoveResult.NoSuchRun>();
        store.Moves(run.Id).ShouldBeEmpty();
    }

    [Fact]
    public async Task Move_FinishAndCancelRace_WritesExactlyOne()
    {
        // Two moves that race are settled by the store: one is written, the other refused (ADR-009 §4).
        var store = NewStore();
        var run = store.Add(NewRun());

        using var ready = new Barrier(2);

        MoveResult Racing(StepEvent @event)
        {
            ready.SignalAndWait();

            return store.Move(run.Id, 0, @event, $"By {@event}.");
        }

        var finishing = Task.Run(() => Racing(StepEvent.Finish));
        var cancelling = Task.Run(() => Racing(StepEvent.Cancel));

        var results = await Task.WhenAll(finishing, cancelling);

        results.OfType<MoveResult.Moved>().ShouldHaveSingleItem();

        var refused = results.OfType<MoveResult.Refused>().ShouldHaveSingleItem();
        var stored = store.Find(run.Id)!.Steps[0].State;

        // The loser saw the winner's state.
        refused.State.ShouldBe(stored);
        (new[] { RunStepState.Succeeded, RunStepState.Cancelled }).ShouldContain(stored);
        store.Moves(run.Id).Count.ShouldBe(2);
    }

    [Fact]
    public void Move_RetryFromInterrupted_RunsTheAgentsStepAsAttemptTwo()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(
            run.Id, 1, StepEvent.Interrupt, "The tool was stopped before this step finished.",
            otherChanges: current => current.Recording(
                1, "beefed2", "sess-1", new StepRanWith { Program = "claude-code 2" }, CheckVerdict.Fail,
                verdict: ReviewVerdict.Revise)));

        var retried = MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "feed003")).Steps[1];

        retried.State.ShouldBe(RunStepState.Running);
        retried.Attempt.ShouldBe(2);
        retried.StartCommit.ShouldBe("feed003");
        retried.StartedAt.ShouldNotBeNull();
        retried.FinishedAt.ShouldBeNull();
        retried.Commit.ShouldBeNull();
        retried.Detail.ShouldBeNull();
        retried.SessionId.ShouldBeNull();
        retried.RanWith.ShouldBeNull();
        retried.CheckVerdict.ShouldBeNull();
        retried.ReviewVerdict.ShouldBeNull();

        var move = store.Moves(run.Id)[^1];

        (move.FromState, move.Event, move.ToState).ShouldBe((RunStepState.Interrupted, StepEvent.Retry, RunStepState.Running));
        move.BranchCommit.ShouldBe("feed003");
    }

    [Fact]
    public void Move_RetryOfAReviewThatFlagged_KeepsNoFlagFromTheEarlierAttempt()
    {
        // Recording reads null as "nothing new", so a retried Review that kept the last attempt's
        // flag would pause the round again for a question it never asked.
        var store = NewStore();
        var run = store.Add(NewRun());
        var flag = new Flag { Category = "adr", Question = "May I change the record?" };

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(
            run.Id, 1, StepEvent.Interrupt, "The tool was stopped before this step finished.",
            otherChanges: current => current.Recording(
                1, "beefed2", "sess-1", flag: flag, hadNoProgress: true)));

        store.Find(run.Id)!.Steps[1].Flag.ShouldBe(flag);

        var retried = MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "feed003")).Steps[1];

        retried.Flag.ShouldBeNull();
        retried.HadNoProgress.ShouldBeFalse();
    }

    [Fact]
    public void Move_RetryFromInterrupted_KeepsForACheckAndConflictedFiles()
    {
        // A retried Land Fix that lost ForACheck would read as a Resolve and open the base merge again.
        var store = NewStore();
        var steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
            RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Edit, RunStepKind.Land)).ToList();

        steps[1] = steps[1] with { Origin = RunStepOrigin.LandLoop, ForACheck = true };
        steps[2] = steps[2] with { Origin = RunStepOrigin.LandLoop, ConflictedFiles = ["a.cs"] };

        var run = store.Add(NewRun() with { Steps = steps, NextStepId = 5 });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Interrupt, "The tool was stopped before this step finished."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "feed003"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Fixed."));

        MovedRun(store.Move(run.Id, 2, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 2, StepEvent.Interrupt, "The tool was stopped before this step finished."));
        MovedRun(store.Move(run.Id, 2, StepEvent.Retry, startCommit: "feed003"));

        var retried = NewStore().Find(run.Id)!.Steps;

        retried[1].ForACheck.ShouldBe(true);
        retried[2].ConflictedFiles.ShouldBe(["a.cs"]);
    }

    [Fact]
    public void Move_RetryFromInterrupted_ClearsTheFilesCommittedApart()
    {
        // A step's fields are its current attempt's, so a retry clears the stray files the ended
        // attempt committed apart, exactly as it clears the Check verdict.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(
            run.Id, 1, StepEvent.Interrupt, "The tool was stopped before this step finished.",
            otherChanges: current => current.Recording(
                1, "beefed2", "sess-1", new StepRanWith { Program = "claude-code 2" },
                filesCommittedApart: ["notes.md"])));

        var retried = MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "feed003")).Steps[1];

        retried.FilesCommittedApart.ShouldBeEmpty();
    }

    [Fact]
    public void Move_RetryFromFailed_PutsAPersonsStepBackToWaiting()
    {
        // A person's step never runs, so a retry puts it back where it can be answered again.
        var store = NewStore();
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Wrote a plan."));
        store.Update(run.Id, current => current.Waiting(2, DateTimeOffset.UtcNow));
        MovedRun(store.Move(run.Id, 2, StepEvent.Fail, "The card could not be read: something."));

        var before = DateTimeOffset.UtcNow;
        var retried = MovedRun(store.Move(run.Id, 2, StepEvent.Retry, startCommit: "ignored")).Steps[2];

        // Marked reached afresh, as walking to it would, since only a reached step is answered.
        retried.State.ShouldBe(RunStepState.Waiting);
        (retried.StartedAt >= before).ShouldBeTrue();
        retried.Attempt.ShouldBe(2);
        retried.StartCommit.ShouldBeNull();
        retried.FinishedAt.ShouldBeNull();
        retried.Detail.ShouldBeNull();
        store.Moves(run.Id)[^1].BranchCommit.ShouldBeNull();
    }

    [Fact]
    public void Move_RetryOfAStepALoopAdded_KeepsItsOriginAndRound()
    {
        // A retry carries on the same step, so a step a loop inserted keeps its origin and round
        // and the run counts exactly as one that never stopped.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Wrote a plan."));

        store.Update(run.Id, current => current.InsertingAfter(1, RunStage.Review,
        [
            StepBuilder.Edit()
                .Named("Fix")
                .InStage(RunStage.Review)
                .InsertedBy(RunStepOrigin.ReviewLoop, 2)
                .Build(),
        ]));

        MovedRun(store.Move(run.Id, 2, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 2, StepEvent.Fail, "The fix failed."));

        var retried = MovedRun(store.Move(run.Id, 2, StepEvent.Retry, startCommit: "feed003")).Steps[2];

        retried.Origin.ShouldBe(RunStepOrigin.ReviewLoop);
        retried.Round.ShouldBe(2);
        retried.Attempt.ShouldBe(2);
        retried.State.ShouldBe(RunStepState.Running);
    }

    [Fact]
    public void Move_PauseAtADecision_RestsTheStepAndSurvivesARestart()
    {
        // A paused run must come back paused after a restart, still reached and still on its first
        // attempt, or the person's Resume and Cancel would have nothing to act on.
        var run = AddedAtADecision(NewStore());
        var before = NewStore().Find(run.Id)!.Steps[2];

        var paused = MovedRun(NewStore().Move(run.Id, 2, StepEvent.Pause)).Steps[2];

        paused.State.ShouldBe(RunStepState.Paused);

        // A new instance, as if the process had restarted.
        var restarted = NewStore();
        var found = restarted.Find(run.Id)!;

        found.Steps[2].State.ShouldBe(RunStepState.Paused);
        found.State.ShouldBe(RunState.Paused);
        found.Steps[2].StartedAt.ShouldBe(before.StartedAt);
        found.Steps[2].Attempt.ShouldBe(1);
        found.Steps[2].FinishedAt.ShouldBeNull();

        var move = restarted.Moves(run.Id)[^1];

        (move.FromState, move.Event, move.ToState).ShouldBe((RunStepState.Waiting, StepEvent.Pause, RunStepState.Paused));

        using var connection = Open();

        connection.QuerySingle<(string FromState, string Event, string ToState)>(
                "SELECT FromState, Event, ToState FROM StepMoves WHERE RunId = @Id ORDER BY Number DESC LIMIT 1",
                new { Id = run.Id }).ShouldBe(("Waiting", "Pause", "Paused"));
    }

    [Fact]
    public void Move_ResumeOfAPausedDecision_PutsItBackToWaitingAndSurvivesARestart()
    {
        // Resume leaves Paused for Waiting, where the decision's three choices are offered again.
        var run = AddedAtADecision(NewStore());

        MovedRun(NewStore().Move(run.Id, 2, StepEvent.Pause));

        var resumed = MovedRun(NewStore().Move(run.Id, 2, StepEvent.Resume)).Steps[2];

        resumed.State.ShouldBe(RunStepState.Waiting);

        // A new instance, as if the process had restarted.
        var restarted = NewStore();
        var found = restarted.Find(run.Id)!;

        found.Steps[2].State.ShouldBe(RunStepState.Waiting);
        found.Steps[2].Attempt.ShouldBe(1);
        found.Steps[2].StartedAt.ShouldNotBeNull();
        found.Steps[2].FinishedAt.ShouldBeNull();

        var move = restarted.Moves(run.Id)[^1];

        (move.FromState, move.Event, move.ToState).ShouldBe((RunStepState.Paused, StepEvent.Resume, RunStepState.Waiting));
    }

    [Fact]
    public void Moves_RunWithNone_IsEmpty()
    {
        NewStore().Moves("deadbeef").ShouldBeEmpty();
    }

    [Fact]
    public void Move_Always_StampsTheStepAndTheMoveWithTheStoresClock()
    {
        // One read of the clock per move, so the step's own time and the move's row agree exactly
        // rather than sitting microseconds apart. Adding a run records its first move; Move records
        // every later one, so both are checked.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));
        var store = new SqliteRunStore(_path, NullLogger<SqliteRunStore>.Instance, time);

        var run = store.Add(NewRun());

        var started = store.Find(run.Id)!.Steps[0];
        var move = store.Moves(run.Id).Single();

        started.StartedAt.ShouldBe(time.GetUtcNow());
        move.MovedAt.ShouldBe(time.GetUtcNow());
        started.StartedAt.ShouldBe(move.MovedAt);

        time.Advance(TimeSpan.FromMinutes(1));

        var finished = MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied the repository.")).Steps[0];
        var finish = store.Moves(run.Id).MaxBy(m => m.Number)!;

        finished.FinishedAt.ShouldBe(time.GetUtcNow());
        finish.MovedAt.ShouldBe(time.GetUtcNow());
    }

    [Fact]
    public void Moves_UnreadableRow_SkipsItAndReturnsTheRest()
    {
        // Skipped, never fatal, as an unreadable run is (RUN_STORE_DESIGN.md §5).
        var store = NewStore();
        var run = store.Add(NewRun());

        // The database refuses to change a row, so the unreadable one is inserted as such.
        using (var connection = Open())
        {
            connection.Execute(
                """
                INSERT INTO StepMoves (RunId, Number, PositionWhenWritten, StepId, FromState, Event, ToState, MovedAt)
                VALUES (@Id, 2, 0, 1, 'Running', 'Leap', 'Succeeded', '2026-10-11T00:00:00.0000000+00:00')
                """,
                new { run.Id });
        }

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        store.Moves(run.Id).Select(move => (move.Number, move.Event)).ShouldBe([(1, StepEvent.Start), (3, StepEvent.Finish)]);
    }

    [Fact]
    public void Moves_AfterARunOutOfAllowance_ReadsTheEventBack()
    {
        // An event is stored by its name, so a fresh store reads an allowance ending back as the
        // move that made it. #200 tells an allowance interruption apart by this last move alone.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.RunOutOfAllowance, "The account's allowance ran out."));

        var move = NewStore().Moves(run.Id)[^1];

        (move.FromState, move.Event, move.ToState).ShouldBe((RunStepState.Running, StepEvent.RunOutOfAllowance, RunStepState.Interrupted));
    }

    [Fact]
    public void Update_ChangesAState_ThrowsAndWritesNothing()
    {
        // A state changes only through Move, which checks it and records it.
        var store = NewStore();
        var run = store.Add(NewRun());

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(run.Id, current => current.Succeeded(0, "Copied."))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldBe("A step's state changes only through Move.");
        AssertSameRun(run, store.Find(run.Id)!);
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Update_InsertsWaitingStepsAfterTheStepThatJustFinished_Succeeds()
    {
        // What a loop does: new steps directly after the one that just finished, before the next starts.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        RunStep fix = StepBuilder.Edit()
            .Named("Fix")
            .InStage(RunStage.Plan)
            .InsertedBy(RunStepOrigin.ReviewLoop)
            .Build();

        var updated = store.Update(run.Id, current => current.InsertingAfter(0, RunStage.Plan, [fix]));

        updated.ShouldNotBeNull();
        store.Find(run.Id)!.Steps[1].Name.ShouldBe("Fix");

        var dropped = store.Update(run.Id, current => Dropping(current, 1, 1));

        dropped.ShouldNotBeNull();
        store.Find(run.Id)!.Steps.Count.ShouldBe(run.Steps.Count);
    }

    [Fact]
    public void Update_InsertsAWaitingStepNotDirectlyAfterTheLastFinished_Throws()
    {
        // The loop may redraw only the waiting steps directly after the step that just finished
        // (ADR-009 §1; #269).
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        RunStep fix = StepBuilder.Edit().Named("Fix").InStage(RunStage.Plan).Build();

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(run.Id, current => current.InsertingAfter(1, RunStage.Plan, [fix]))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("only directly after", Case.Sensitive);
        store.Find(run.Id)!.Steps.Count.ShouldBe(run.Steps.Count);
    }

    [Fact]
    public void Update_AddsOnBothSidesOfAKeptWaitingStep_Throws()
    {
        // [Fix, Plan] to [N, Fix, M, Plan] first differs directly after the last finished step,
        // yet puts M deeper in the tail, past a step it keeps (ADR-009 §1; #269).
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        store.Update(run.Id, current => current.InsertingAfter(0, RunStage.Plan, [LoopStep("Fix")]));

        var before = store.Find(run.Id)!;

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(
            run.Id,
            current => current with
            {
                Steps =
                [
                    current.Steps[0], LoopStep("N"), current.Steps[1], LoopStep("M"), .. current.Steps.Skip(2),
                ],
            })).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("only directly after", Case.Sensitive);
        store.Find(run.Id)!.Steps.Count.ShouldBe(before.Steps.Count);
    }

    [Fact]
    public void Update_InsertsInFrontOfAStepThatHasHistory_KeepsEveryRowAsWritten()
    {
        // A Land the visit interrupted before it began goes back to waiting on a retry and keeps its
        // moves; the Land loop's Resolve and Check inserted in front of it must not take them. Every
        // row keeps the position it held when it was written and names its step by identity, so the
        // history is never rewritten (#373).
        var store = NewStore();
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(
                WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Land)),
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Planned."));
        MovedRun(store.Move(run.Id, 2, StepEvent.Interrupt, "The tool stopped before this step began."));
        MovedRun(store.Move(run.Id, 2, StepEvent.Retry));

        var landId = store.Find(run.Id)!.Steps[2].Id;
        store.Record(Cost(run.Id) with { PositionWhenWritten = 2, StepId = landId });

        var moves = MoveRows(run.Id);
        var costs = CostRows(run.Id);

        var inserted = store.Update(run.Id, current => current.InsertingAfter(
            1,
            RunStage.Delivery,
            [LoopStep("Resolve", RunStepOrigin.LandLoop), LoopStep("Check", RunStepOrigin.LandLoop)]));

        // Every row that existed before the insert reads the same after it.
        MoveRows(run.Id).ShouldBe(moves);
        CostRows(run.Id).ShouldBe(costs);

        // Land sits after the inserted pair; its rows still name it, and the inserted steps have none.
        var stored = store.Find(run.Id)!;

        inserted.ShouldNotBeNull();
        stored.Steps[4].Id.ShouldBe(landId);
        (store.Moves(run.Id)
                .Where(move => move.StepId == landId && move.Event is StepEvent.Interrupt or StepEvent.Retry)
                .Select(move => move.PositionWhenWritten)).ShouldBe([2, 2]);
        store.Moves(run.Id).ShouldNotContain(move => move.StepId == stored.Steps[2].Id);
        store.Moves(run.Id).ShouldNotContain(move => move.StepId == stored.Steps[3].Id);
    }

    [Fact]
    public void Update_DropsAStepThatHasRecordedHistory_KeepsItAndItsRows()
    {
        // A dropped step leaves the list but the run keeps it, and its rows still name it (#373).
        var store = NewStore();
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(
                WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Land)),
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Planned."));

        store.Update(run.Id, current => current.InsertingAfter(
            1,
            RunStage.Delivery,
            [LoopStep("Resolve", RunStepOrigin.LandLoop), LoopStep("Check", RunStepOrigin.LandLoop)]));

        var resolve = store.Find(run.Id)!.Steps[2];
        store.Record(Cost(run.Id) with { PositionWhenWritten = 2, StepId = resolve.Id });

        var moves = MoveRows(run.Id);
        var costs = CostRows(run.Id);

        // Drop both waiting loop steps directly after the step that finished.
        store.Update(run.Id, current => Dropping(current, 2, 2));

        MoveRows(run.Id).ShouldBe(moves);
        CostRows(run.Id).ShouldBe(costs);
        costs.ShouldHaveSingleItem().Split('|')[3].ShouldBe(resolve.Id.ToString());

        // Read back as a restart would: the cost's step is not in the list, and is in the dropped ones.
        var restarted = NewStore().Find(run.Id)!;

        restarted.Steps.Count.ShouldBe(3);
        restarted.Steps.ShouldNotContain(step => step.Id == resolve.Id);
        restarted.DroppedSteps.Select(step => step.Name).ShouldBe(["Resolve", "Check"]);
        restarted.DroppedSteps[0].Id.ShouldBe(resolve.Id);
    }

    [Fact]
    public void Move_AnAnswerThatDropsItsLoopsWaitingSteps_OnlyAppendsHistoryRows()
    {
        // A person's answer drops the decision's own loop's waiting steps and inserts fresh ones in
        // the same write as the move (#194), the second place the list changes shape (#373).
        var store = NewStore();
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land))
                .Select(step => step.Kind switch
                {
                    RunStepKind.Approve =>
                        step with { Name = LoopRules.DecisionName, Origin = RunStepOrigin.ReviewLoop, Round = 0 },
                    RunStepKind.Edit => step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 },
                    _ => step,
                })
                .ToList(),
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Wrote a plan."));
        store.Update(run.Id, current => current.Waiting(2, DateTimeOffset.UtcNow));

        var decisionId = store.Find(run.Id)!.Steps[2].Id;
        var dropped = store.Find(run.Id)!.Steps[3];
        store.Record(Cost(run.Id) with { PositionWhenWritten = 2, StepId = decisionId });
        store.Record(Cost(run.Id) with { PositionWhenWritten = 3, StepId = dropped.Id });

        var moves = MoveRows(run.Id);
        var costs = CostRows(run.Id);

        var change = new LoopChange
        {
            InsertAfterPosition = 2,
            StepCountWhenDecided = run.Steps.Count,
            KindAtInsertPosition = RunStepKind.Approve,
            Stage = RunStage.Review,
            Answer = DecideAnswer.ContinueWithFeedback,
            DropsTheLoopsWaitingSteps = true,
            Added = [LoopStep("Fix", RunStepOrigin.ReviewLoop), LoopStep("Review", RunStepOrigin.ReviewLoop)],
        };

        MovedRun(store.Move(
            run.Id, 2, StepEvent.Answer, "Go on.", otherChanges: current => current.Applying(change)));

        // The answer appends its own move; every row written before it reads the same.
        MoveRows(run.Id).Count.ShouldBe(moves.Count + 1);
        MoveRows(run.Id).Take(moves.Count).ShouldBe(moves);
        CostRows(run.Id).ShouldBe(costs);

        // The dropped step left the list for the run's dropped steps, and its cost still names it.
        var answered = store.Find(run.Id)!;

        answered.Steps.ShouldNotContain(step => step.Id == dropped.Id);
        answered.DroppedSteps.ShouldHaveSingleItem().Id.ShouldBe(dropped.Id);
        CostRows(run.Id).ShouldContain(row => row.Split('|')[3] == dropped.Id.ToString());
    }

    [Fact]
    public void Update_InsertsAWaitingStepWhileAStepRuns_Throws()
    {
        // A list may be redrawn only between steps: Prepare is still running here.
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = StepBuilder.Edit().Named("Fix").InStage(RunStage.Plan).Build();

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(run.Id, current => current.InsertingAfter(0, RunStage.Plan, [fix]))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("before the next one starts", Case.Sensitive);
        store.Find(run.Id)!.Steps.Count.ShouldBe(run.Steps.Count);
    }

    [Fact]
    public void Update_ReplacesAWaitingStepWhileAStepRuns_Throws()
    {
        // A same-size replacement directly after the last step that left waiting is a redraw of the
        // list too, and none may happen while a step runs (ADR-009 §1; #269).
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Planned."));
        MovedRun(store.Move(run.Id, 2, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 2, StepEvent.Finish, "Edited."));
        MovedRun(store.Move(run.Id, 3, StepEvent.Start, startCommit: "c0ffee1"));

        var before = store.Find(run.Id)!.Steps[4];

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(
            run.Id,
            current => current.WithStep(4, step => step with
            {
                Kind = RunStepKind.Check,
                Name = "Another check",
                Origin = RunStepOrigin.LandLoop,
            }))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("before the next one starts", Case.Sensitive);
        EveryFieldSet.ReadsBackTheSame(before, store.Find(run.Id)!.Steps[4]);
    }

    [Fact]
    public void Update_ReplacesAReachedPersonsStepWithADifferentName_Throws()
    {
        // Replacing a reached gate in place is the same redraw of the list as inserting one, and none
        // may happen once the run has reached it (ADR-009 §1; #269).
        var store = NewStore();
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land)),
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Planned."));

        store.Update(run.Id, current => current.Waiting(2, DateTimeOffset.UtcNow));

        var before = store.Find(run.Id)!.Steps[2];

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(run.Id, current => current.WithStep(2, step => step with { Name = "Wait here" }))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("before the next one starts", Case.Sensitive);
        EveryFieldSet.ReadsBackTheSame(before, store.Find(run.Id)!.Steps[2]);
    }

    [Fact]
    public void Move_OtherChangesAddDirectlyAfterTheMovedStep_Succeeds()
    {
        // A loop's steps are written with the ending that decided them (#194, #268).
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = StepBuilder.Edit().Named("Fix").InStage(RunStage.Plan).Build();

        var moved = MovedRun(store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.InsertingAfter(0, RunStage.Plan, [fix])));

        moved.Steps[1].Name.ShouldBe("Fix");
    }

    [Fact]
    public void Move_OtherChangesAddDeeperInTheWaitingTail_ThrowsAndWritesNothing()
    {
        // A move's other changes may add or drop steps only directly after the moved step (#269).
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = StepBuilder.Edit().Named("Fix").InStage(RunStage.Plan).Build();

        var exception = Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.InsertingAfter(1, RunStage.Plan, [fix]))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("only directly after the moved step", Case.Sensitive);
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Move_BackToWaitingAndAddingInFrontOfTheMovedStep_ThrowsAndWritesNothing()
    {
        // A retried Decide goes back to waiting, so the last step that left waiting is the one
        // before it; a step added there would take the position the retry's move is filed under.
        var store = NewStore();
        var run = AddedAtADecision(store);

        MovedRun(store.Move(run.Id, 2, StepEvent.Cancel, "Cancelled."));

        var moves = store.Moves(run.Id).Count;

        var exception = Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Retry,
            otherChanges: current => current.InsertingAfter(1, RunStage.Plan, [LoopStep("Fix")]))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("only directly after the moved step", Case.Sensitive);
        store.Moves(run.Id).Count.ShouldBe(moves);
        store.Find(run.Id)!.Steps[2].State.ShouldBe(RunStepState.Cancelled);
    }

    [Fact]
    public void Move_OtherChangesDropAWorkflowStepAfterADecision_ThrowsAndWritesNothing()
    {
        // An answer drops only the waiting steps of its own loop directly after it, never a step
        // from the person's list (ADR-009 §1; #269).
        var store = NewStore();
        var run = AddedAtADecision(store);

        var exception = Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Answer, "Go on.",
            otherChanges: current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position != 3)],
            })).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("own loop", Case.Sensitive);
        store.Find(run.Id)!.Steps.Count.ShouldBe(run.Steps.Count);
    }

    [Fact]
    public void Move_OtherChangesDropAnotherLoopsStepAfterADecision_ThrowsAndWritesNothing()
    {
        // A Review loop's decision does not drop a waiting step the Land loop added after it.
        var store = NewStore();
        var run = AddedAtADecision(store, afterIt: RunStepOrigin.LandLoop);

        var exception = Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Answer, "Go on.",
            otherChanges: current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position != 3)],
            })).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("own loop", Case.Sensitive);
        store.Find(run.Id)!.Steps.Count.ShouldBe(run.Steps.Count);
    }

    [Fact]
    public void Move_OtherChangesDropTheLandStepAfterADecision_ThrowsAndWritesNothing()
    {
        // Land is on the person's list too, so an answer never drops it, however many steps it adds.
        var store = NewStore();
        var run = AddedAtADecision(store);

        var exception = Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Answer, "Go on.",
            otherChanges: current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position is not (3 or 4))],
            })).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("own loop", Case.Sensitive);
        store.Find(run.Id)!.Steps.Count.ShouldBe(run.Steps.Count);
    }

    [Fact]
    public void Move_AnEndingAndTheStepsItsLoopAdded_AreOneMove()
    {
        // One decision, one write: the ending and every step its loop added are stored together, so
        // one move is appended and the added steps are in the run it returned (#194, #268).
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = StepBuilder.Edit()
            .Named("Fix")
            .InStage(RunStage.Plan)
            .InsertedBy(RunStepOrigin.ReviewLoop, 1)
            .Build();

        var moved = MovedRun(store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.InsertingAfter(0, RunStage.Review, [fix])));

        store.Moves(run.Id).Count.ShouldBe(2);
        moved.Steps[1].Name.ShouldBe("Fix");
        store.Find(run.Id)!.Steps[1].Name.ShouldBe("Fix");
    }

    [Fact]
    public void Move_ApplyingAChangeDecidedOnAnotherList_ThrowsAndRollsBackTheEnding()
    {
        // The ending and its loop's change are one write, so a change that no longer fits the list
        // leaves the ending unrecorded rather than half-written (#194, #268).
        var store = NewStore();
        var run = store.Add(NewRun());

        var change = new LoopChange
        {
            InsertAfterPosition = 0,
            StepCountWhenDecided = run.Steps.Count + 1,
            KindAtInsertPosition = RunStepKind.Prepare,
            Stage = RunStage.Plan,
        };

        Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.Applying(change))).ShouldBeOfType<InvalidOperationException>();

        store.Find(run.Id)!.Steps[0].State.ShouldBe(RunStepState.Running);
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Update_DropsAWorkflowStep_ThrowsAndWritesNothing()
    {
        // No write drops a workflow step — the person's own list, Land included — only a waiting
        // step a loop added (ADR-009 §1; #269).
        var store = NewStore();
        var run = StoredRuns.AddWithMoves(
            store, NewRun().Succeeded(0, "Copied.").Succeeded(1, "Planned."));

        var stored = store.Find(run.Id)!;
        var moves = store.Moves(run.Id);

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(
            run.Id, current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position != 2)],
            })).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("person's list", Case.Sensitive);
        AssertSameRun(stored, store.Find(run.Id)!);
        store.Moves(run.Id).ShouldBe(moves);
    }

    [Fact]
    public void Update_MarksAStepReached_Succeeds()
    {
        // Reaching a person's step records a time and moves no state.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        var updated = store.Update(run.Id, current => current.Waiting(1, DateTimeOffset.UtcNow));

        updated!.Steps[1].StartedAt.ShouldNotBeNull();
        store.Find(run.Id)!.Steps[1].State.ShouldBe(RunStepState.Waiting);
    }

    [Fact]
    public void Update_ChangesAStartedStepsAttempt_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForAFinishedStep(
            current => current.WithStep(1, step => step with { Attempt = step.Attempt + 1 }));
    }

    [Fact]
    public void Update_ChangesAStartedStepsStartCommit_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForAFinishedStep(
            current => current.WithStep(1, step => step with { StartCommit = "deadbee" }));
    }

    [Fact]
    public void Update_ChangesAStartedStepsStartedAt_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForAFinishedStep(
            current => current.WithStep(1, step => step with { StartedAt = step.StartedAt!.Value.AddMinutes(1) }));
    }

    [Fact]
    public void Update_ChangesAStartedStepsFinishedAt_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForAFinishedStep(
            current => current.WithStep(1, step => step with { FinishedAt = step.FinishedAt!.Value.AddMinutes(1) }));
    }

    [Fact]
    public void Update_ChangesARunningStepsStartedAt_ThrowsAndWritesNothing()
    {
        // Not only a step that has finished: one that has started and not ended is held the same way.
        var store = NewStore();
        var run = store.Add(NewRun());

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(run.Id, current => current.WithStep(0, step => step with { StartedAt = DateTimeOffset.UtcNow.AddMinutes(1) }))).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldBe("A started step's attempt, starting point and times change only through Move.");
        AssertSameRun(run, store.Find(run.Id)!);
        store.Moves(run.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Update_ChangesAStartedStepsOtherFields_Succeeds()
    {
        // The guard covers four fields, not every one: a sentence and a commit are still changed here.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Planned."));

        var updated = store.Update(
            run.Id, current => current.WithStep(1, step => step with { Detail = "Planned again.", Commit = "abc1234" }));

        var step = store.Find(run.Id)!.Steps[1];

        updated.ShouldNotBeNull();
        (step.Detail, step.Commit).ShouldBe(("Planned again.", "abc1234"));
    }

    [Fact]
    public void Remove_Always_RemovesTheRunsMoves()
    {
        var store = NewStore();
        var run = store.Add(NewRun());
        var other = store.Add(NewRun("bbbbbbbb"));

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        store.Remove(run.Id).ShouldBeTrue();

        store.Moves(run.Id).ShouldBeEmpty();
        store.Moves(other.Id).ShouldHaveSingleItem();
    }

    [Fact]
    public void Find_AttemptAndStartCommit_SurviveAWriteAndARead()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Fail, "The plan step failed."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "c0ffee2"));

        // A new instance, as if the process had restarted.
        var found = NewStore().Find(run.Id)!.Steps[1];

        found.Attempt.ShouldBe(2);
        found.StartCommit.ShouldBe("c0ffee2");
    }

    [Fact]
    public void Find_AfterARetryACancelAndARestart_KeepsEveryStepsId()
    {
        // The identity lives on the step, so a retry, a cancel and a restart leave it unchanged (#373).
        var store = NewStore();
        var run = store.Add(NewRun());
        var ids = store.Find(run.Id)!.Steps.Select(step => step.Id).ToList();

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Fail, "The plan step failed."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "c0ffee2"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Cancel, "Cancelled by a person."));

        var restarted = NewStore().Find(run.Id)!;

        ids.ShouldBe([1, 2, 3, 4, 5, 6]);
        restarted.Steps.Select(step => step.Id).ShouldBe(ids);
        restarted.NextStepId.ShouldBe(7);
    }

    [Fact]
    public void Update_InsertedAndDroppedSteps_NeverReuseAnIdentity()
    {
        // A step's number is never reused within its run, so a dropped step's number is not given
        // again (#373).
        var store = NewStore();
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(
                WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Land)),
            NextStepId = 4,
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Planned."));

        RunStep[] FixAndReview() => [LoopStep("Fix", RunStepOrigin.ReviewLoop), LoopStep("Review", RunStepOrigin.ReviewLoop)];

        var first = store.Update(run.Id, current => current.InsertingAfter(1, RunStage.Review, FixAndReview()))!;

        store.Update(run.Id, current => Dropping(current, 2, 2));

        var second = store.Update(run.Id, current => current.InsertingAfter(1, RunStage.Review, FixAndReview()))!;

        first.Steps.Skip(2).Take(2).Select(step => step.Id).ShouldBe([4, 5]);
        second.Steps.Skip(2).Take(2).Select(step => step.Id).ShouldBe([6, 7]);
        NewStore().Find(run.Id)!.NextStepId.ShouldBe(8);
    }

    [Fact]
    public void Add_StepWithoutAnIdentity_Throws()
    {
        // The store numbers nothing: a run's steps arrive numbered from Workflow.NewSteps (#373).
        var run = NewRun();

        var exception = Should.Throw<ArgumentException>(() => NewStore().Add(run.WithStep(2, step => step with { Id = 0 }))).ShouldBeOfType<ArgumentException>();

        exception.Message.ShouldContain("identity of 1 or more", Case.Sensitive);
    }

    [Fact]
    public void Add_TwoStepsShareAnIdentity_Throws()
    {
        var run = NewRun();

        var exception = Should.Throw<ArgumentException>(() => NewStore().Add(run.WithStep(2, step => step with { Id = 2 }))).ShouldBeOfType<ArgumentException>();

        exception.Message.ShouldContain("share the identity 2", Case.Sensitive);
    }

    [Fact]
    public void Add_NextStepIdNotPastEveryStep_Throws()
    {
        // A next number at or below a step's would give that number a second time.
        var exception = Should.Throw<ArgumentException>(() => NewStore().Add(NewRun() with { NextStepId = 6 })).ShouldBeOfType<ArgumentException>();

        exception.Message.ShouldContain("must be past it", Case.Sensitive);
    }

    [Fact]
    public void Add_RunWithDroppedSteps_Throws()
    {
        var run = NewRun();

        var exception = Should.Throw<ArgumentException>(() => NewStore().Add(run with { DroppedSteps = [run.Steps[1] with { Id = 7 }], NextStepId = 8 })).ShouldBeOfType<ArgumentException>();

        exception.Message.ShouldBe("A new run cannot have dropped steps. (Parameter 'run')");
    }

    [Fact]
    public void Update_ChangesAKeptStepsIdentity_ThrowsAndWritesNothing()
    {
        // A waiting step keeps its number too: Land a retry sent back to waiting may have history.
        AssertUpdateRefusedForItsIdentities(
            current => current.WithStep(6, step => step with { Id = 9 }) with { NextStepId = 10 },
            "A step keeps its identity for good.");
    }

    [Fact]
    public void Update_AddsAStepWithADroppedStepsIdentity_ThrowsAndWritesNothing()
    {
        // 7 was given and dropped, so an added step must not take it again.
        AssertUpdateRefusedForItsIdentities(
            current => current with
            {
                Steps = [current.Steps[0], LoopStep("Fix") with { Id = 7 }, .. current.Steps.Skip(1)],
            },
            "share the identity 7");
    }

    [Fact]
    public void Update_AddsAStepWithAnIdBelowNextStepId_ThrowsAndWritesNothing()
    {
        // A number below the next one is spent even when no step holds it: 7 is in no list, but the
        // run moved past it to 10.
        var store = NewStore();
        var run = store.Add(NewRun() with { NextStepId = 10 });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        var stored = store.Find(run.Id)!;

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(
            run.Id,
            current => current with
            {
                Steps = [current.Steps[0], LoopStep("Fix") with { Id = 7 }, .. current.Steps.Skip(1)],
            })).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("which this run has already given", Case.Sensitive);
        AssertSameRun(stored, store.Find(run.Id)!);
    }

    [Fact]
    public void Update_LowersNextStepId_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForItsIdentities(
            current => current with { NextStepId = current.NextStepId - 1 },
            "only rises");
    }

    [Fact]
    public void Update_DropsAStepWithoutKeepingIt_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForItsIdentities(
            current => current with { Steps = [current.Steps[0], .. current.Steps.Skip(2)] },
            "joins the run's dropped steps as it was");
    }

    [Fact]
    public void Update_ChangesADroppedStep_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForItsIdentities(
            current => current with { DroppedSteps = [current.DroppedSteps[0] with { Name = "Renamed" }] },
            "stays there as it was");
    }

    [Fact]
    public void Update_LosesADroppedStep_ThrowsAndWritesNothing()
    {
        AssertUpdateRefusedForItsIdentities(
            current => current with { DroppedSteps = [] },
            "stays there as it was");
    }

    [Fact]
    public void Move_OtherChangesChangeAStepsIdentity_ThrowsAndWritesNothing()
    {
        var store = NewStore();
        var run = store.Add(NewRun());
        var moves = MoveRows(run.Id);

        var exception = Should.Throw<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.WithStep(3, step => step with { Id = 9 }) with { NextStepId = 10 })).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain("keeps its identity for good", Case.Sensitive);
        AssertSameRun(run, store.Find(run.Id)!);
        MoveRows(run.Id).ShouldBe(moves);
    }

    [Fact]
    public void Find_StepsStoredWithoutAttemptOrStartCommit_ReadAsAttemptOneWithNone()
    {
        // A step list grows a field without a version change, so a list written without these reads
        // as a first attempt with no starting point.
        var store = NewStore();
        var run = store.Add(NewRun());

        RemoveFromStoredSteps(run.Id, "attempt", "startCommit");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.Attempt == 1);
        found.Steps.ShouldAllBe(step => step.StartCommit == null);
    }

    [Fact]
    public void Find_StepsStoredWithOriginAndRound_ReadThemBack()
    {
        // A decision carries round 0 when it comes before the loop's first round, and that must come
        // back as 0, not as no round.
        var store = NewStore();

        var marks = new (RunStepOrigin Origin, int? Round)[]
        {
            (RunStepOrigin.Workflow, null),
            (RunStepOrigin.ReviewLoop, 3),
            (RunStepOrigin.LandLoop, 2),
            (RunStepOrigin.ReviewLoop, 0),
        };

        var run = NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Review, RunStepKind.Edit, RunStepKind.Approve))
                .Select((step, position) => step with { Origin = marks[position].Origin, Round = marks[position].Round })
                .ToList(),
        };

        var stored = store.Add(run);

        AssertSameRun(stored, store.Find(run.Id)!);

        using var connection = Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = run.Id });

        stepsText.ShouldContain("\"origin\":\"ReviewLoop\"", Case.Sensitive);
        stepsText.ShouldContain("\"origin\":\"LandLoop\"", Case.Sensitive);
    }

    [Fact]
    public void Add_Always_StoresTheOriginByNameAndNeverAsANumber()
    {
        // Every stored word is its name (RUN_STORE_DESIGN.md §5). The origin is one more word, and a
        // round is a plain number.
        var store = NewStore();

        var run = NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Edit, RunStepKind.Land))
                .Select((step, position) => position == 1
                    ? step with { Origin = RunStepOrigin.ReviewLoop, Round = 1 }
                    : step)
                .ToList(),
        };

        store.Add(run);

        using var connection = Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = run.Id });

        stepsText.ShouldContain("\"origin\":\"ReviewLoop\"", Case.Sensitive);
        stepsText.ShouldContain("\"origin\":\"Workflow\"", Case.Sensitive);
        stepsText.ShouldContain("\"round\":1", Case.Sensitive);

        // Never the enum's number, which is what Dapper would store if this were a plain column.
        stepsText.ShouldNotContain("\"origin\":1", Case.Sensitive);
    }

    [Fact]
    public void Find_StepsStoredWithoutOriginOrRound_ReadAsWorkflowWithNoRound()
    {
        // A step list grows a field without a version change, so a list written before an origin was
        // recorded reads back as the workflow's, with no round.
        var store = NewStore();
        var run = store.Add(NewRun());

        RemoveFromStoredSteps(run.Id, "origin", "round");

        var found = store.Find(run.Id);

        found.ShouldNotBeNull();
        found!.Steps.ShouldAllBe(step => step.Origin == RunStepOrigin.Workflow);
        found.Steps.ShouldAllBe(step => step.Round == null);
    }

    [Fact]
    public void Record_StepCost_WritesEveryColumn()
    {
        var store = NewStore();
        var finishedAt = new DateTimeOffset(2026, 9, 30, 12, 34, 56, TimeSpan.Zero);

        store.Record(new StepCost
        {
            RunId = "a3f21b9c",
            PositionWhenWritten = 3,
            StepId = 3,
            Attempt = 2,
            Kind = RunStepKind.Edit,
            Name = "Fix",
            Origin = RunStepOrigin.ReviewLoop,
            Round = 2,
            Agent = "claude",
            Program = "claude-code 2.1.269",
            Model = "claude-sonnet-5",
            Effort = "xhigh",
            Outcome = AgentOutcome.Failed,
            FinishedAt = finishedAt,
            Duration = TimeSpan.FromMilliseconds(4321),
            Turns = 7,
            SizeInDollars = 0.1559284m,
            Usage = new AgentUsage(4, 485, 35127, 35761, 94, TimeSpan.FromMilliseconds(8122)),
        });

        using var connection = Open();

        var row = connection.QuerySingle<CostRow>(
            "SELECT * FROM StepCosts WHERE RunId = @RunId",
            new { RunId = "a3f21b9c" });

        (row.RunId, row.Number, row.PositionWhenWritten, row.StepId, row.Attempt, row.Kind, row.Name, row.Origin, row.Round,
                row.Agent, row.Program, row.Model, row.Effort, row.Outcome).ShouldBe(("a3f21b9c", 1L, 3L, 3L, 2L, "Edit", "Fix", "ReviewLoop", 2L, "claude",
            "claude-code 2.1.269", "claude-sonnet-5", "xhigh", "Failed"));

        // Whole milliseconds, and the time is UTC round-trip text (§6, §14).
        row.DurationMs.ShouldBe(4321);
        row.ModelMs.ShouldBe(8122);
        row.Turns.ShouldBe(7);
        row.FinishedAt.ShouldBe("2026-09-30T12:34:56.0000000+00:00");

        connection.ExecuteScalar<string>("SELECT typeof(SizeInDollars) FROM StepCosts WHERE RunId = @RunId",
                new { RunId = "a3f21b9c" }).ShouldBe("real");
        row.SizeInDollars!.Value.ShouldBe(0.1559284, 1e-9);

        row.InputTokens.ShouldBe(4);
        row.OutputTokens.ShouldBe(485);
        row.CacheReadTokens.ShouldBe(35127);
        row.CacheWriteTokens.ShouldBe(35761);
        row.ReasoningTokens.ShouldBe(94);
    }

    [Fact]
    public void Record_CostWithNoUsage_LeavesTheUsageColumnsNull()
    {
        var store = NewStore();

        store.Record(Cost("a3f21b9c", usage: null));

        using var connection = Open();

        var row = connection.QuerySingle<CostRow>(
            "SELECT * FROM StepCosts WHERE RunId = @RunId", new { RunId = "a3f21b9c" });

        row.ModelMs.ShouldBeNull();
        row.InputTokens.ShouldBeNull();
        row.OutputTokens.ShouldBeNull();
        row.CacheReadTokens.ShouldBeNull();
        row.CacheWriteTokens.ShouldBeNull();
        row.ReasoningTokens.ShouldBeNull();
    }

    [Fact]
    public void Record_TwoRuns_NumbersEachRunsCostsFromOne()
    {
        var store = NewStore();

        store.Record(Cost("a3f21b9c"));
        store.Record(Cost("a3f21b9c"));
        store.Record(Cost("bbbbbbbb"));

        using var connection = Open();

        connection.Query<long>(
                "SELECT Number FROM StepCosts WHERE RunId = @RunId ORDER BY Number",
                new { RunId = "a3f21b9c" }).ShouldBe([1L, 2L]);

        connection.Query<long>(
                "SELECT Number FROM StepCosts WHERE RunId = @RunId ORDER BY Number",
                new { RunId = "bbbbbbbb" }).ShouldBe([1L]);
    }

    [Fact]
    public void Remove_Always_RemovesTheRunsStepCosts()
    {
        var store = NewStore();
        var run = NewRun();
        var other = NewRun("bbbbbbbb");

        store.Add(run);
        store.Add(other);

        store.Record(Cost(run.Id));
        store.Record(Cost(other.Id));

        store.Remove(run.Id).ShouldBeTrue();

        using var connection = Open();

        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM StepCosts WHERE RunId = @Id", new { Id = run.Id }).ShouldBe(0);
        connection.ExecuteScalar<long>("SELECT COUNT(*) FROM StepCosts WHERE RunId = @Id", new { Id = other.Id }).ShouldBe(1);
    }

    private static StepCost Cost(string runId, AgentUsage? usage = null) => new()
    {
        RunId = runId,
        PositionWhenWritten = 1,
        StepId = 1,
        Attempt = 1,
        Kind = RunStepKind.Plan,
        Name = "Plan",
        Origin = RunStepOrigin.Workflow,
        Round = null,
        Agent = "claude",
        Program = "claude-code test",
        Model = null,
        Effort = null,
        Outcome = AgentOutcome.Succeeded,
        FinishedAt = DateTimeOffset.UtcNow,
        Duration = TimeSpan.FromSeconds(2),
        Turns = 3,
        SizeInDollars = 0.1m,
        Usage = usage,
    };

    private sealed class CostRow
    {
        public required string RunId { get; init; }
        public required long Number { get; init; }
        public required long PositionWhenWritten { get; init; }
        public required long StepId { get; init; }
        public required long Attempt { get; init; }
        public required string Kind { get; init; }
        public required string Name { get; init; }
        public required string Origin { get; init; }
        public required long? Round { get; init; }
        public required string Agent { get; init; }
        public required string Program { get; init; }
        public string? Model { get; init; }
        public string? Effort { get; init; }
        public required string Outcome { get; init; }
        public required string FinishedAt { get; init; }
        public required long DurationMs { get; init; }
        public long? ModelMs { get; init; }
        public required long Turns { get; init; }
        public double? SizeInDollars { get; init; }
        public long? InputTokens { get; init; }
        public long? OutputTokens { get; init; }
        public long? CacheReadTokens { get; init; }
        public long? CacheWriteTokens { get; init; }
        public long? ReasoningTokens { get; init; }
    }

    [Fact]
    public void Directories_StepsBroken_StillReturnsTheDirectory()
    {
        // A damaged row still owns its folder: the startup sweep reads this directory without
        // parsing the step list, so a folder that only looks unowned is never deleted.
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        CorruptSteps(run.Id);

        store.Directories().ShouldBe(new[] { run.Directory! });
    }

    [Fact]
    public void Directories_RunWithNoDirectory_OmitsIt()
    {
        var store = NewStore();
        var run = NewRun() with { Directory = null };

        store.Add(run);

        store.Directories().ShouldBeEmpty();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();

        return connection;
    }

    /// <summary>A run's move rows as text, in the order they were written, to compare before and after.</summary>
    private IReadOnlyList<string> MoveRows(string id)
    {
        using var connection = Open();

        return [.. connection.Query<string>(
            "SELECT RunId || '|' || Number || '|' || PositionWhenWritten || '|' || StepId || '|' || FromState "
            + "|| '|' || Event || '|' || ToState || '|' || COALESCE(BranchCommit, '') "
            + "FROM StepMoves WHERE RunId = @Id ORDER BY Number", new { Id = id })];
    }

    /// <summary>A run's cost rows as text, in the order they were written, to compare before and after.</summary>
    private IReadOnlyList<string> CostRows(string id)
    {
        using var connection = Open();

        return [.. connection.Query<string>(
            "SELECT RunId || '|' || Number || '|' || PositionWhenWritten || '|' || StepId || '|' || Attempt "
            + "|| '|' || Kind || '|' || Name || '|' || Origin || '|' || COALESCE(Round, -1) "
            + "|| '|' || Outcome "
            + "FROM StepCosts WHERE RunId = @Id ORDER BY Number", new { Id = id })];
    }

    private static Run MovedRun(MoveResult result) => result.ShouldBeOfType<MoveResult.Moved>().Run;

    /// <summary>
    /// Stores a run that has walked to a review loop's decision at position 2 and waits there,
    /// reached and unanswered.
    /// </summary>
    [Fact]
    public void Move_RetryOfACancelledDecision_PutsBackWhatItWasAsking()
    {
        // The cancel's sentence replaces the decision's reason; without it kept, a retried decision
        // would ask the person to choose with nothing to say why.
        var store = NewStore();
        var run = AddedAtADecision(store);

        store.Update(
            run.Id, current => current.WithStep(2, step => step with { Detail = "scope: Is this too broad?" }));
        MovedRun(store.Move(run.Id, 2, StepEvent.Pause));

        var cancelled = MovedRun(store.Move(run.Id, 2, StepEvent.Cancel, "Cancelled by a person.")).Steps[2];

        cancelled.Detail.ShouldBe("Cancelled by a person.");
        cancelled.AskedWhenCancelled.ShouldBe("scope: Is this too broad?");

        MovedRun(NewStore().Move(run.Id, 2, StepEvent.Retry));

        var retried = NewStore().Find(run.Id)!.Steps[2];

        retried.State.ShouldBe(RunStepState.Waiting);
        retried.Detail.ShouldBe("scope: Is this too broad?");
        retried.AskedWhenCancelled.ShouldBeNull();
    }

    [Fact]
    public void Add_LandLoopStepsWithTheNewFields_ReadsThemBack()
    {
        // A step list is one JSON column, so the new fields need no database upgrade; an older row
        // simply has neither and reads both as null.
        var store = NewStore();
        var steps = Workflow.NewSteps(
            WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Edit, RunStepKind.Land)).ToList();

        steps[2] = steps[2] with
        {
            Origin = RunStepOrigin.LandLoop,
            ForACheck = true,
            ConflictedFiles = ["a.cs", "b.cs"],
        };

        var run = store.Add(NewRun() with { Steps = steps });
        var restarted = NewStore().Find(run.Id)!;

        restarted.Steps[0].ForACheck.ShouldBeNull();
        restarted.Steps[0].ConflictedFiles.ShouldBeNull();
        restarted.Steps[2].ForACheck.ShouldBe(true);
        restarted.Steps[2].ConflictedFiles.ShouldBe(["a.cs", "b.cs"]);
    }

    [Fact]
    public void Add_PauseConcernsAndEndedLoop_ReadThemBack()
    {
        // Concerns and the loop an answer ended ride in the same JSON step list, so an old row
        // reads both as null and a new one keeps every concern's own id.
        var store = NewStore();
        var steps = Workflow.NewSteps(
            WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Land)).ToList();

        steps[2] = steps[2] with
        {
            Origin = RunStepOrigin.ConflictJudge,
            EndedLoop = RunStepOrigin.ReviewLoop,
            Concerns =
            [
                new PauseConcern { Id = "3.1", Kind = PauseConcernKind.LoopReason, Sentence = "A reason." },
                new PauseConcern
                {
                    Id = "3.2",
                    Kind = PauseConcernKind.JudgeQuestion,
                    Sentence = "Is this allowed?",
                    Seen = "The change ignores the card.",
                    Reason = "rule-gap",
                    Session = 2,
                    Place = 0,
                },
                new PauseConcern
                {
                    Id = "3.3",
                    Kind = PauseConcernKind.OutsideCard,
                    Sentence = "A card from outside.",
                    CardVersion = "0123456789abcdef",
                    CardText = "A title\nA body with \"quotes\", a café and a newline.\nSecond line.",
                    Answer = DecideAnswer.Allow,
                },
            ],
        };

        var run = store.Add(NewRun() with { Steps = steps });
        var restarted = NewStore().Find(run.Id)!;

        restarted.Steps[2].EndedLoop.ShouldBe(RunStepOrigin.ReviewLoop);
        restarted.Steps[2].Concerns.ShouldNotBeNull();
        restarted.Steps[2].Concerns![1].Kind.ShouldBe(PauseConcernKind.JudgeQuestion);
        restarted.Steps[2].Concerns![1].Id.ShouldBe("3.2");
        restarted.Steps[2].Concerns![1].Session.ShouldBe(2);
        restarted.Steps[2].Concerns![2].Kind.ShouldBe(PauseConcernKind.OutsideCard);
        restarted.Steps[2].Concerns![2].CardVersion.ShouldBe("0123456789abcdef");
        restarted.Steps[2].Concerns![2].CardText.ShouldBe(
            "A title\nA body with \"quotes\", a café and a newline.\nSecond line.");
        restarted.Steps[2].Concerns![2].Answer.ShouldBe(DecideAnswer.Allow);
    }

    [Fact]
    public void Add_AQuestionAskedAgain_ReadsWhatWasMissingBack()
    {
        var store = NewStore();
        var steps = Workflow.NewSteps(
            WorkflowStepsBuilder.OfKinds(RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Land)).ToList();

        steps[2] = steps[2] with
        {
            Origin = RunStepOrigin.ConflictJudge,
            Concerns =
            [
                new PauseConcern
                {
                    Id = "2.1",
                    Kind = PauseConcernKind.JudgeQuestion,
                    Sentence = "Is this allowed?",
                    Missing = "Say why.",
                },
                new PauseConcern { Id = "2.2", Kind = PauseConcernKind.ReviewerQuestion, Sentence = "Too broad?" },
            ],
        };

        var run = store.Add(NewRun() with { Steps = steps });
        var restarted = NewStore().Find(run.Id)!;

        restarted.Steps[2].Concerns![0].Missing.ShouldBe("Say why.");
        restarted.Steps[2].Concerns![1].Missing.ShouldBeNull();
    }

    [Fact]
    public void Complete_APressOfAReading_ReadsBackAsStillOpen()
    {
        var store = NewStore();
        var run = store.Add(NewRun());
        var number = store.Begin(Start(run, JudgeMoment.AfterAnswer));

        store.Complete(
            run.Id,
            number,
            End(JudgeSessionOutcome.Done) with
            {
                Situations =
                [
                    new JudgeSituation
                    {
                        Criterion = "still_open",
                        StillOpen = "3.2",
                        Seen = "Say why.",
                        Evidence = "",
                        WrittenBy = "judge",
                    },
                ],
            });

        var session = store.Of(run.Id).ShouldHaveSingleItem();

        session.Moment.ShouldBe(JudgeMoment.AfterAnswer);
        session.Situations.ShouldHaveSingleItem().StillOpen.ShouldBe("3.2");
        session.Situations[0].Seen.ShouldBe("Say why.");
    }

    [Fact]
    public void Add_StepsOfTheReviewBlock_ReadTheirPartsBack()
    {
        // The part rides in the same JSON step list, so a row written before the block reads it as null.
        var store = NewStore();
        var steps = Workflow.Default.NewSteps().ToList();

        var run = store.Add(NewRun() with { Steps = steps, NextStepId = steps.Count + 1 });
        var restarted = NewStore().Find(run.Id)!;

        restarted.Steps.Select(step => step.BlockPart).ShouldBe(
            [null, null, null, RunStepBlockPart.Tests, RunStepBlockPart.Reviews, null]);
    }

    /// <summary>A waiting step a loop added, told apart from the others by its name.</summary>
    private static RunStep LoopStep(string name, RunStepOrigin origin = RunStepOrigin.LandLoop) =>
        StepBuilder.Edit().Named(name).InStage(RunStage.Plan).InsertedBy(origin, 1).Build();

    private Run AddedAtADecision(SqliteRunStore store, RunStepOrigin afterIt = RunStepOrigin.Workflow)
    {
        var run = store.Add(NewRun() with
        {
            Steps = Workflow.NewSteps(WorkflowStepsBuilder.OfKinds(
                RunStepKind.Prepare, RunStepKind.Plan, RunStepKind.Approve, RunStepKind.Edit, RunStepKind.Land))
                .Select(step => step.Kind switch
                {
                    RunStepKind.Approve =>
                        step with { Name = LoopRules.DecisionName, Origin = RunStepOrigin.ReviewLoop, Round = 0 },
                    RunStepKind.Edit => step with { Origin = afterIt },
                    _ => step,
                })
                .ToList(),
        });

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Wrote a plan."));
        store.Update(run.Id, current => current.Waiting(2, DateTimeOffset.UtcNow));

        return store.Find(run.Id)!;
    }

    /// <summary>Every run row and move row in the file as text, to compare a file before and after.</summary>
    private (List<string> Runs, List<string> Moves) StoredRows()
    {
        using var connection = Open();

        return (
            [.. connection.Query<string>("SELECT Id || '|' || Steps FROM Runs ORDER BY Id")],
            [.. connection.Query<string>(
                "SELECT RunId || '|' || Number || '|' || PositionWhenWritten || '|' || FromState || '|' || Event || '|' || ToState "
                + "FROM StepMoves ORDER BY RunId, Number")]);
    }

    /// <summary>
    /// Drops <paramref name="count"/> steps from <paramref name="position"/> by hand, keeping them in
    /// the run's dropped steps as <c>RunEdits.RemovingLoopStepsAfter</c> does.
    /// </summary>
    private static Run Dropping(Run run, int position, int count) => run with
    {
        Steps = [.. run.Steps.Take(position), .. run.Steps.Skip(position + count)],
        DroppedSteps = [.. run.DroppedSteps, .. run.Steps.Skip(position).Take(count)],
    };

    /// <summary>
    /// Stores a run whose Prepare has finished and whose loop added steps 7 and 8 and dropped 7, and
    /// checks that <paramref name="change"/> is refused for its identities and writes nothing.
    /// </summary>
    private void AssertUpdateRefusedForItsIdentities(Func<Run, Run> change, string because)
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        store.Update(run.Id, current => current.InsertingAfter(0, RunStage.Plan, [LoopStep("Fix"), LoopStep("Check")]));
        store.Update(run.Id, current => Dropping(current, 1, 1));

        var stored = store.Find(run.Id)!;
        var moves = MoveRows(run.Id);

        (stored.Steps[1].Id, stored.DroppedSteps[0].Id, stored.NextStepId).ShouldBe((8, 7, 9));

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(run.Id, change)).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldContain(because, Case.Sensitive);

        var after = store.Find(run.Id)!;

        AssertSameRun(stored, after);
        after.NextStepId.ShouldBe(stored.NextStepId);
        after.DroppedSteps.Select(step => step.Name).ShouldBe(stored.DroppedSteps.Select(step => step.Name));
        MoveRows(run.Id).ShouldBe(moves);
    }

    /// <summary>
    /// Stores a run whose step 1 has started and finished, and checks that <paramref name="change"/>
    /// is refused for it and writes nothing.
    /// </summary>
    private void AssertUpdateRefusedForAFinishedStep(Func<Run, Run> change)
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 1, StepEvent.Finish, "Planned."));

        var stored = store.Find(run.Id)!;
        var moves = store.Moves(run.Id);

        var exception = Should.Throw<InvalidOperationException>(() => store.Update(run.Id, change)).ShouldBeOfType<InvalidOperationException>();

        exception.Message.ShouldBe("A started step's attempt, starting point and times change only through Move.");
        AssertSameRun(stored, store.Find(run.Id)!);
        store.Moves(run.Id).ShouldBe(moves);
    }

    /// <summary>Rewrites a stored row's steps with the named fields stripped out of each one.</summary>
    private void RemoveFromStoredSteps(string id, params string[] fields)
    {
        using var connection = Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = id });

        var steps = JsonNode.Parse(stepsText)!.AsArray();

        foreach (var step in steps)
        {
            foreach (var field in fields)
            {
                step!.AsObject().Remove(field).ShouldBeTrue($"The stored step had no {field}.");
            }
        }

        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id",
            new { Steps = steps.ToJsonString(), Id = id });
    }

    private SqliteRunStore NewStore() => new(_path, NullLogger<SqliteRunStore>.Instance, TimeProvider.System);

    private void CorruptSteps(string id)
    {
        using var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();
        connection.Execute("UPDATE Runs SET Steps = @Steps WHERE Id = @Id", new { Steps = "not json", Id = id });
    }

    private void SetStepOrigin(string id, string origin)
    {
        using var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = id });

        var steps = JsonNode.Parse(stepsText)!.AsArray();
        steps[0]!.AsObject()["origin"] = origin;

        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id",
            new { Steps = steps.ToJsonString(), Id = id });
    }

    /// <summary>
    /// Rewrites a stored row's steps with the "agent", "model" and "effort" fields stripped out of
    /// each one, standing in for a run written before a step could name them.
    /// </summary>
    private void RemoveAgentModelAndEffortFromStoredSteps(string id)
    {
        using var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = id });

        var steps = JsonNode.Parse(stepsText)!.AsArray();

        foreach (var step in steps)
        {
            step!.AsObject().Remove("agent");
            step.AsObject().Remove("model");
            step.AsObject().Remove("effort");
        }

        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id",
            new { Steps = steps.ToJsonString(), Id = id });
    }

    [Fact]
    public void Find_AfterRestart_KeepsTheJudgePick()
    {
        var pick = new JudgePick { Agent = "opencode", Model = "a-model", Effort = "high" };

        NewStore().Add(NewRun() with { Judge = pick });

        NewStore().Find("a3f21b9c")!.Judge.ShouldBe(pick);
    }

    [Fact]
    public void Find_RunWithNoJudge_KeepsItNull()
    {
        NewStore().Add(NewRun());

        NewStore().Find("a3f21b9c")!.Judge.ShouldBeNull();
    }

    [Fact]
    public void Find_AfterRestart_KeepsTheReviewLevel()
    {
        NewStore().Add(NewRun() with { Level = ReviewLevels.StrictName });

        NewStore().Find("a3f21b9c")!.Level.ShouldBe(ReviewLevels.StrictName);
    }

    [Fact]
    public void Find_RunStoredWithNoLevel_ReadsAsMinimal()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        using (var connection = Open())
        {
            connection.Execute("UPDATE Runs SET Level = NULL WHERE Id = @Id", new { run.Id });
        }

        store.Find(run.Id)!.Level.ShouldBe(ReviewLevels.MinimalName);
    }

    [Fact]
    public void Begin_EachRun_NumbersItsSessionsFromOne()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Begin(Start(run, JudgeMoment.AfterRound)).ShouldBe(1);
        store.Begin(Start(run, JudgeMoment.BeforeLand)).ShouldBe(2);
        store.Begin(Start(run, JudgeMoment.AfterSuccess)).ShouldBe(3);

        store.Of(run.Id).Select(session => session.Number).ShouldBe([1, 2, 3]);
    }

    [Fact]
    public void Of_EverySessionFieldSet_ReadsEachBack()
    {
        // A session's spending now travels as one usage, so its own fields are filled and read back too.
        var store = NewStore();
        var run = store.Add(NewRun());

        var start = EveryFieldSet.Filled(new JudgeSessionStart
        {
            RunId = run.Id,
            Moment = JudgeMoment.AfterRound,
            StepId = 0,
            StepAttempt = 0,
            StartedAt = DateTimeOffset.UnixEpoch,
            Agent = "unused",
        }) with { RunId = run.Id };

        var end = EveryFieldSet.Filled(new JudgeSessionEnd
        {
            FinishedAt = DateTimeOffset.UnixEpoch,
            Outcome = JudgeSessionOutcome.Done,
        });

        var number = store.Begin(start);
        store.Complete(run.Id, number, end);

        var session = NewStore().Of(run.Id).ShouldHaveSingleItem();

        EveryFieldSet.ReadsBackTheSame(SessionFrom(start, end, number), session);
    }

    [Fact]
    public void Has_SessionInAnyOutcome_FindsIt()
    {
        var store = NewStore();
        var run = store.Add(NewRun());
        var step = run.Steps[3];
        var number = store.Begin(Start(run, JudgeMoment.AfterRound, step));

        store.Has(run.Id, JudgeMoment.AfterRound, step.Id, step.Attempt).ShouldBeTrue();

        store.Complete(run.Id, number, End(JudgeSessionOutcome.Dropped));

        store.Has(run.Id, JudgeMoment.AfterRound, step.Id, step.Attempt).ShouldBeTrue();
        store.Has(run.Id, JudgeMoment.BeforeLand, step.Id, step.Attempt).ShouldBeFalse();
    }

    [Fact]
    public void Complete_Twice_IsRefusedByTheDatabase()
    {
        var store = NewStore();
        var run = store.Add(NewRun());
        var number = store.Begin(Start(run, JudgeMoment.AfterRound));

        store.Complete(run.Id, number, End(JudgeSessionOutcome.Done));

        Should.Throw<SqliteException>(() => store.Complete(run.Id, number, End(JudgeSessionOutcome.Done)))
            .Message.ShouldContain("completed once", Case.Sensitive);
    }

    [Fact]
    public void Remove_ASessionOfAStoredRun_IsRefusedUntilTheRunGoes()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Begin(Start(run, JudgeMoment.AfterRound));

        using var connection = Open();

        Should.Throw<SqliteException>(() => connection.Execute(
                "DELETE FROM JudgeSessions WHERE RunId = @Id", new { run.Id }))
            .Message.ShouldContain("deleted only with its run", Case.Sensitive);

        store.Remove(run.Id).ShouldBeTrue();

        connection.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM JudgeSessions WHERE RunId = @Id", new { run.Id }).ShouldBe(0);
    }

    private static JudgeSession SessionFrom(JudgeSessionStart start, JudgeSessionEnd end, int number)
    {
        var session = new JudgeSession
        {
            RunId = start.RunId,
            Number = number,
            Moment = start.Moment,
            StepId = start.StepId,
            StepAttempt = start.StepAttempt,
            StartedAt = start.StartedAt,
            Agent = start.Agent,
        };

        foreach (var property in typeof(JudgeSession).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.Name == nameof(JudgeSession.Number))
            {
                continue;
            }

            var fromStart = typeof(JudgeSessionStart).GetProperty(property.Name);
            var fromEnd = typeof(JudgeSessionEnd).GetProperty(property.Name);

            if (fromStart is null && fromEnd is null)
            {
                throw new InvalidOperationException(
                    $"The expected session has no {property.Name} to read it from.");
            }

            property.SetValue(session, fromStart?.GetValue(start) ?? fromEnd?.GetValue(end));
        }

        return session;
    }

    private static JudgeSessionStart Start(Run run, JudgeMoment moment, RunStep? step = null) => new()
    {
        RunId = run.Id,
        Moment = moment,
        StepId = (step ?? run.Steps[0]).Id,
        StepAttempt = (step ?? run.Steps[0]).Attempt,
        StartedAt = DateTimeOffset.UtcNow,
        Agent = "opencode",
    };

    private static JudgeSessionEnd End(JudgeSessionOutcome outcome) => new()
    {
        FinishedAt = DateTimeOffset.UtcNow,
        Outcome = outcome,
    };

    private static readonly (string Property, string Reason)[] StepExemptions =
    [
        (nameof(RunStep.State), "A new run's steps are all Waiting; the Move_* tests cover every other state."),
    ];

    private static readonly (string Property, string Reason)[] RunExemptions =
    [
        (nameof(Run.Steps), "The step test covers step fields."),
        (nameof(Run.DroppedSteps), "A new run has none; Update_DropsAStepThatHasRecordedHistory_KeepsItAndItsRows covers dropped steps."),
    ];

    private static Run NewRun(string id = "a3f21b9c") =>
        RunBuilder.Usual()
            .Identified(id)
            .ForCard(31, "The agent steps", "https://github.com/someone/some-repo/issues/31")
            .OnBoardItem("PVTI_abc123")
            .OnBranch("run/31-the-agent-steps-a3f21b9c")
            .InDirectory(@"C:\work\a3f21b9c")
            .CutFrom("main", "9f3b0cbdeadbeef0000000000000000000000000")
            .OpeningPullRequest(42, "https://github.com/someone/some-repo/pull/42")
            .Build();

    private static string[] NamesOf((string Property, string Reason)[] exemptions) =>
        [.. exemptions.Select(exemption => exemption.Property)];

    private static void AssertSameRun(Run expected, Run actual) =>
        EveryFieldSet.ReadsBackTheSame(expected, actual);
}
