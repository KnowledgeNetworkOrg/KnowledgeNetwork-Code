using System.Text.Json.Nodes;
using Dapper;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>
/// The SQLite store, checked against a real file rather than a stand-in — the point of this store
/// is that a restart can read what an earlier process wrote, and only a real file can prove that.
/// </summary>
/// <remarks>
/// Every test gets its own fresh folder under the system temp folder, per the rule that tests
/// never touch this machine's own <c>%LocalAppData%\KnowledgeNetwork-Code</c>. Never
/// <c>:memory:</c> — an in-memory database vanishes with its connection, and this store opens a
/// new one per operation. <see cref="Dispose"/> clears the connection pool before deleting the
/// folder, because the pool otherwise keeps the file open and the delete fails.
/// </remarks>
[Collection(TestsUsingARealSqliteFile.Name)]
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
        SqliteConnection.ClearAllPools();

        _folder.Dispose();
    }

    [Fact]
    public void Find_AddedRun_ReturnsEveryField()
    {
        var store = NewStore();
        var run = NewRun();

        var stored = store.Add(run);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        AssertSameRun(stored, found!);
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

        Assert.NotNull(found);
        Assert.Equal(CheckVerdict.Blocked, found!.Steps[4].CheckVerdict);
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

        Assert.NotNull(found);
        Assert.All(found!.Steps, step => Assert.Null(step.CheckVerdict));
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

        Assert.NotNull(found);
        Assert.Equal(["notes.md", "artifacts/report.txt"], found!.Steps[3].FilesCommittedApart);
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

        Assert.NotNull(found);
        Assert.All(found!.Steps, step => Assert.Empty(step.FilesCommittedApart));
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

        Assert.NotNull(found);
        Assert.Equal(
            [null, null, null, DecideAnswer.ContinueWithFeedback, DecideAnswer.ContinueWithoutResolution, null],
            found!.Steps.Select(step => step.Decision));

        using var connection = Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = run.Id });

        Assert.Contains("\"decision\":\"ContinueWithFeedback\"", stepsText);
        Assert.Contains("\"decision\":\"ContinueWithoutResolution\"", stepsText);
    }

    [Fact]
    public void Find_IdInOtherCase_FindsRun()
    {
        var store = NewStore();
        var run = NewRun("A3F21B9C");

        store.Add(run);

        var found = store.Find("a3f21b9c");

        Assert.NotNull(found);
        Assert.Equal("A3F21B9C", found!.Id);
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

        Assert.Equal(["22222222", "11111111"], all.Select(run => run.Id));
    }

    [Fact]
    public void Update_RunExists_AppliesAndReturnsStoredRun()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);

        var updated = store.Update(run.Id, current => current with { Branch = "run/renamed-branch" });

        Assert.NotNull(updated);
        Assert.Equal("run/renamed-branch", updated!.Branch);
        Assert.Equal("run/renamed-branch", store.Find(run.Id)!.Branch);
    }

    [Fact]
    public void Update_NoSuchRun_ReturnsNull()
    {
        var store = NewStore();

        Assert.Null(store.Update("deadbeef", current => current));
    }

    [Fact]
    public void Remove_Always_DeletesAndReportsWhetherFound()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);

        Assert.True(store.Remove(run.Id));
        Assert.Null(store.Find(run.Id));
        Assert.False(store.Remove(run.Id));
    }

    [Fact]
    public void Find_NewStoreInstance_ReadsBackIdentically()
    {
        var run = NewRun();

        var stored = NewStore().Add(run);

        // A brand-new instance, as if the process had restarted, opening the same file.
        var afterRestart = NewStore();
        var found = afterRestart.Find(run.Id);

        Assert.NotNull(found);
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

        Assert.Contains("\"Prepare\"", stepsText);
        Assert.Contains("\"Plan\"", stepsText);
        Assert.Contains("\"Succeeded\"", stepsText);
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

        Assert.Equal([good.Id], all.Select(run => run.Id));
    }

    [Fact]
    public void Find_CorruptSteps_ReturnsNull()
    {
        var store = NewStore();
        var damaged = NewRun();

        store.Add(damaged);
        CorruptSteps(damaged.Id);

        Assert.Null(store.Find(damaged.Id));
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

        Assert.Null(store.Find(run.Id));
    }

    [Fact]
    public void All_StepsWithoutStage_SkipsTheRow()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveFromStoredSteps(run.Id, "stage");

        Assert.Empty(store.All());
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

        Assert.NotNull(found);
        Assert.Equal(run.Steps.Select(step => step.Stage), found!.Steps.Select(step => step.Stage));
        AssertSameRun(stored, found!);
    }

    [Fact]
    public void Constructor_UserVersionAboveEight_Throws()
    {
        using (var connection = new SqliteConnection($"Data Source={_path}"))
        {
            connection.Open();
            connection.Execute($"{OldFileRunsTable} PRAGMA user_version = 9;");
        }

        var exception = Assert.Throws<RunsDatabaseRefusedException>(NewStore);

        Assert.Equal(RunsDatabaseProblem.Newer, exception.Problem);
        Assert.Equal(9, exception.Version);
        Assert.Contains("newer version of this tool", exception.Message);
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

        var exception = Assert.Throws<RunsDatabaseRefusedException>(NewStore);

        Assert.Equal(RunsDatabaseProblem.ForeignTables, exception.Problem);

        using var after = Open();

        Assert.Equal(version, after.ExecuteScalar<long>("PRAGMA user_version"));
        Assert.Equal(["Id", "Distance"], after.Query<string>("SELECT name FROM pragma_table_info('Runs')"));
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

        var exception = Assert.Throws<RunsDatabaseRefusedException>(NewStore);

        Assert.Equal(RunsDatabaseProblem.ForeignTables, exception.Problem);
        Assert.Contains("was not made by this tool", exception.Message);

        using var after = Open();

        Assert.Equal(version, after.ExecuteScalar<long>("PRAGMA user_version"));
        Assert.Equal(["Cookies"], after.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'"));
    }

    [Fact]
    public void Find_AfterRestart_KeepsChosenAgent()
    {
        var run = NewRun() with { Agent = "opencode" };

        NewStore().Add(run);

        Assert.Equal("opencode", NewStore().Find(run.Id)!.Agent);
    }

    [Fact]
    public void Add_RunStartedFromStatus_RoundTripsIt()
    {
        var run = NewRun() with { StartedFromStatus = "In progress" };

        NewStore().Add(run);

        Assert.Equal("In progress", NewStore().Find(run.Id)!.StartedFromStatus);
    }

    [Fact]
    public void Find_AfterRestart_KeepsTheReviewsBound()
    {
        // The review loop reads its bound off the run's own Review step, so a run retried after a
        // restart must still find it there.
        var run = NewRun();

        NewStore().Add(run);

        Assert.Equal(
            [null, null, null, Workflow.DefaultMaxFixes, null, null],
            NewStore().Find(run.Id)!.Steps.Select(step => step.MaxFixes));
    }

    [Fact]
    public void Add_StepNamesAgentAndModel_RoundTripsThem()
    {
        var store = NewStore();

        var run = NewRun() with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new()
                {
                    Kind = RunStepKind.Plan,
                    Name = "Plan",
                    Performer = RunPerformer.Agent,
                    Agent = "opencode",
                    Model = "opencode/deepseek-v4-flash-vision-exp",
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        store.Add(run);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        Assert.Equal("opencode", found!.Steps[1].Agent);
        Assert.Equal("opencode/deepseek-v4-flash-vision-exp", found.Steps[1].Model);

        // A step that names none stays null — the run's default — rather than an empty string.
        Assert.Null(found.Steps[0].Agent);
        Assert.Null(found.Steps[2].Model);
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

        Assert.Equal(ran, found.Steps[agentStep].RanWith);

        // A step that never ran has nothing to say about what it ran with.
        Assert.Null(found.Steps[0].RanWith);
    }

    [Fact]
    public void Find_StepsStoredWithoutAgent_ReadBackAsNull()
    {
        // The shape every row written before a step could name an agent has. No database upgrade is
        // involved: the step list is one JSON column, and a list grows a field.
        var store = NewStore();

        var run = NewRun() with
        {
            Steps = Workflow.NewSteps(
            [
                new() { Kind = RunStepKind.Prepare, Name = "Prepare", Performer = RunPerformer.Tool },
                new()
                {
                    Kind = RunStepKind.Plan,
                    Name = "Plan",
                    Performer = RunPerformer.Agent,
                    Agent = "opencode",
                    Model = "a-model",
                },
                new() { Kind = RunStepKind.Land, Name = "Land", Performer = RunPerformer.Tool },
            ]),
        };

        store.Add(run);
        RemoveAgentAndModelFromStoredSteps(run.Id);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        Assert.All(found!.Steps, step => Assert.Null(step.Agent));
        Assert.All(found.Steps, step => Assert.Null(step.Model));
    }

    [Fact]
    public void Constructor_NewFile_CreatesVersionEightWithThreeTables()
    {
        NewStore();

        using var connection = Open();

        Assert.Equal(8, connection.ExecuteScalar<long>("PRAGMA user_version"));

        Assert.Equal(
            ["Runs", "StepCosts", "StepMoves"],
            connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name"));

        // Exactly RUN_STORE_DESIGN.md §11's columns, in its order.
        Assert.Equal(
            [
                "RunId", "Number", "PositionWhenWritten", "StepId", "FromState", "Event", "ToState", "MovedAt",
                "BranchCommit",
            ],
            connection.Query<string>("SELECT name FROM pragma_table_info('StepMoves') ORDER BY cid"));

        // And exactly §14's columns, in its order.
        Assert.Equal(
            [
                "RunId", "Number", "PositionWhenWritten", "StepId", "Attempt", "Kind", "Name", "Origin", "Round", "Agent",
                "Program", "Model", "Effort", "Outcome", "FinishedAt", "DurationMs", "ModelMs", "Turns",
                "SizeInDollars", "InputTokens", "OutputTokens", "CacheReadTokens", "CacheWriteTokens",
                "ReasoningTokens",
            ],
            connection.Query<string>("SELECT name FROM pragma_table_info('StepCosts') ORDER BY cid"));

        // §17: a run keeps the next identity to give and the steps it dropped, and the history
        // tables are guarded by the database itself.
        Assert.Equal(
            ["Steps", "NextStepId", "DroppedSteps"],
            connection.Query<string>("SELECT name FROM pragma_table_info('Runs') ORDER BY cid").TakeLast(3));
        Assert.Equal(
            [
                "StepCostsAreNeverChanged", "StepCostsStayWhileTheirRunDoes",
                "StepMovesAreNeverChanged", "StepMovesStayWhileTheirRunDoes",
            ],
            connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'trigger' ORDER BY name"));
    }

    [Fact]
    public void Constructor_NewFile_RefusesToChangeAMoveRow()
    {
        // A run's history is written once (#373): the database refuses an update from any code.
        var store = NewStore();
        var run = store.Add(NewRun());

        using var connection = Open();

        var exception = Assert.Throws<SqliteException>(() => connection.Execute(
            "UPDATE StepMoves SET PositionWhenWritten = 9 WHERE RunId = @Id", new { run.Id }));

        Assert.Contains("written once and never changed", exception.Message);
    }

    [Fact]
    public void Constructor_NewFile_RefusesToChangeACostRow()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Record(Cost(run.Id));

        using var connection = Open();

        var exception = Assert.Throws<SqliteException>(() => connection.Execute(
            "UPDATE StepCosts SET PositionWhenWritten = 9 WHERE RunId = @Id", new { run.Id }));

        Assert.Contains("written once and never changed", exception.Message);
    }

    [Fact]
    public void Constructor_NewFile_RefusesToDeleteALiveRunsHistory()
    {
        // Only the run's own removal takes its rows, and only once the run is gone.
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Record(Cost(run.Id));

        using var connection = Open();

        Assert.Contains(
            "deleted only with its run",
            Assert.Throws<SqliteException>(() => connection.Execute(
                "DELETE FROM StepMoves WHERE RunId = @Id", new { run.Id })).Message);
        Assert.Contains(
            "deleted only with its run",
            Assert.Throws<SqliteException>(() => connection.Execute(
                "DELETE FROM StepCosts WHERE RunId = @Id", new { run.Id })).Message);

        Assert.Single(store.Moves(run.Id));
        Assert.Single(CostRows(run.Id));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void Constructor_PreviousVersionFile_IsRefusedAsOlder(int version)
    {
        // The old words are not the new ones, an old Resume row must never be read as un-pausing a
        // run, and a version 6 run may sit between a step's ending and its loop's steps (#194), so
        // no earlier layout is read or mapped: the start offers to wipe the file instead.
        using (var connection = Open())
        {
            connection.Execute($"{OldFileRunsTable} PRAGMA user_version = {version};");
        }

        var exception = Assert.Throws<RunsDatabaseRefusedException>(NewStore);

        Assert.Equal(RunsDatabaseProblem.Older, exception.Problem);
        Assert.Equal(version, exception.Version);
        Assert.Equal(_path, exception.DatabasePath);
        Assert.Contains("older version of this tool", exception.Message);
        Assert.Contains($"'{_path}'", exception.Message);
        Assert.Contains("Wiping it loses only this checkout's working memory", exception.Message);
        Assert.Contains("changes that were never committed", exception.Message);
        Assert.Contains("stay on the run's branch in the shared clone", exception.Message);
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

        Assert.NotEmpty(before.Runs);
        Assert.NotEmpty(before.Moves);

        Assert.Throws<RunsDatabaseRefusedException>(NewStore);

        var after = StoredRows();

        Assert.Equal(before.Runs, after.Runs);
        Assert.Equal(before.Moves, after.Moves);

        using var reopened = Open();

        Assert.Equal(6, reopened.ExecuteScalar<long>("PRAGMA user_version"));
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

        var exception = Assert.Throws<RunsDatabaseRefusedException>(NewStore);

        Assert.Equal(RunsDatabaseProblem.ForeignTables, exception.Problem);
        Assert.Contains("holds tables but no layout version", exception.Message);
        Assert.Contains("was not made by this tool", exception.Message);
        Assert.Contains($"'{_path}'", exception.Message);
        Assert.Contains("runs.db-wal and runs.db-shm", exception.Message);

        using var after = Open();

        Assert.Equal(0, after.ExecuteScalar<long>("PRAGMA user_version"));
        Assert.Equal(["Runs"], after.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'"));
        Assert.Equal(["keep-me"], after.Query<string>("SELECT Id FROM Runs"));
    }

    [Fact]
    public void Add_NewRun_StartsPrepareAndRecordsTheFirstMove()
    {
        var store = NewStore();

        var stored = store.Add(NewRun());

        Assert.Equal(RunStepState.Running, stored.Steps[0].State);
        Assert.NotNull(stored.Steps[0].StartedAt);
        Assert.All(stored.Steps.Skip(1), step => Assert.Equal(RunStepState.Waiting, step.State));
        Assert.Equal(RunStepState.Running, store.Find(stored.Id)!.Steps[0].State);

        var move = Assert.Single(store.Moves(stored.Id));

        Assert.Equal(stored.Id, move.RunId);
        Assert.Equal(1, move.Number);
        Assert.Equal(0, move.PositionWhenWritten);
        Assert.Equal(RunStepState.Waiting, move.FromState);
        Assert.Equal(StepEvent.Start, move.Event);
        Assert.Equal(RunStepState.Running, move.ToState);

        // Prepare has no starting point: there is no working copy yet.
        Assert.Null(move.BranchCommit);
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

        Assert.Equal(("Waiting", "Start", "Running", "text"), row);
    }

    [Fact]
    public void Add_StepNotWaiting_Throws()
    {
        // Every state is reached by a recorded move, so a run cannot arrive with one already made.
        var store = NewStore();

        Assert.Throws<ArgumentException>(() => store.Add(NewRun().Succeeded(0, "Copied.")));
        Assert.Null(store.Find(NewRun().Id));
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

        Assert.Throws<ArgumentException>(() => store.Add(run));
        Assert.Null(store.Find(run.Id));
        Assert.Empty(store.Moves(run.Id));
    }

    [Fact]
    public void Add_NotStarted_LeavesEveryStepWaitingAndRecordsNoMove()
    {
        // A queued run is stored with no move at all; its Prepare begins later by the ordinary Start.
        var store = NewStore();

        var stored = store.Add(NewRun(), start: false);

        Assert.All(stored.Steps, step => Assert.Equal(RunStepState.Waiting, step.State));
        Assert.All(store.Find(stored.Id)!.Steps, step => Assert.Equal(RunStepState.Waiting, step.State));
        Assert.Empty(store.Moves(stored.Id));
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

        Assert.Equal(releasedAt, found.Steps[1].QueueReleasedAt);
        Assert.Null(found.Steps[0].QueueReleasedAt);
    }

    [Fact]
    public void Move_AllowedMove_WritesTheStateAndTheNextMove()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        var moved = MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied the repository."));

        Assert.Equal(RunStepState.Succeeded, moved.Steps[0].State);
        Assert.Equal("Copied the repository.", moved.Steps[0].Detail);
        Assert.NotNull(moved.Steps[0].FinishedAt);

        var found = store.Find(run.Id)!;

        Assert.Equal(RunStepState.Succeeded, found.Steps[0].State);
        Assert.Equal("Copied the repository.", found.Steps[0].Detail);

        var move = store.Moves(run.Id)[^1];

        Assert.Equal(2, move.Number);
        Assert.Equal((RunStepState.Running, StepEvent.Finish, RunStepState.Succeeded), (move.FromState, move.Event, move.ToState));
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

        Assert.Equal(RunStepState.FixRequested, moved.Steps[4].State);
        Assert.NotNull(moved.Steps[4].FinishedAt);
        Assert.Equal("The checks failed. A fix and another check follow.", moved.Steps[4].Detail);
        Assert.Equal(RunStepState.Waiting, moved.Steps[5].State);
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

        Assert.Equal(RunStepState.Interrupted, moved.Steps[2].State);
        Assert.NotNull(moved.Steps[2].FinishedAt);
        Assert.Equal("The tool was stopped before this step finished.", moved.Steps[2].Detail);
        Assert.All(moved.Steps.Skip(3), step => Assert.Equal(RunStepState.Waiting, step.State));
    }

    [Fact]
    public void Move_RefusedMove_WritesNothingAndReturnsTheState()
    {
        // Prepare is running, and a running step is never answered.
        var store = NewStore();
        var run = store.Add(NewRun());

        var result = store.Move(run.Id, 0, StepEvent.Answer, "An answer.");

        var refused = Assert.IsType<MoveResult.Refused>(result);

        Assert.Equal(RunStepState.Running, refused.State);
        Assert.False(string.IsNullOrWhiteSpace(refused.Detail));

        AssertSameRun(run, store.Find(run.Id)!);
        Assert.Single(store.Moves(run.Id));
    }

    [Fact]
    public void Move_StartBeforeTheStepAheadIsDone_RefusesAndWritesNothing()
    {
        // A step starts only when every step before it is done (STEP_MOVES_SPEC.md §2), and
        // Prepare is still running.
        var store = NewStore();
        var run = store.Add(NewRun());

        var refused = Assert.IsType<MoveResult.Refused>(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));

        Assert.Equal(RunStepState.Waiting, refused.State);
        Assert.Contains("Prepare", refused.Detail);

        AssertSameRun(run, store.Find(run.Id)!);
        Assert.Single(store.Moves(run.Id));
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
        var refused = Assert.IsType<MoveResult.Refused>(store.Move(run.Id, 2, StepEvent.Answer, "Go ahead."));

        Assert.Equal(RunStepState.Waiting, refused.State);
        Assert.Contains("Plan", refused.Detail);
        Assert.Equal(RunStepState.Waiting, store.Find(run.Id)!.Steps[2].State);
        Assert.Equal(before, store.Moves(run.Id).Count);
    }

    [Fact]
    public void Move_NoStepAtThePosition_Refuses()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        var refused = Assert.IsType<MoveResult.Refused>(store.Move(run.Id, run.Steps.Count, StepEvent.Start));

        Assert.Null(refused.State);
        Assert.Single(store.Moves(run.Id));
    }

    [Fact]
    public void Move_StartWithAStartCommit_WritesItToTheStepAndTheMove()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        var moved = MovedRun(store.Move(run.Id, 1, StepEvent.Start, startCommit: "c0ffee1"));

        Assert.Equal("c0ffee1", moved.Steps[1].StartCommit);
        Assert.Equal("c0ffee1", store.Find(run.Id)!.Steps[1].StartCommit);
        Assert.Equal("c0ffee1", store.Moves(run.Id)[^1].BranchCommit);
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

        Assert.Equal("beefed2", moved.Steps[1].Commit);
        Assert.Equal("sess-1", moved.Steps[1].SessionId);

        // The step keeps its starting point, and the move carries where the attempt ended.
        Assert.Equal("c0ffee1", moved.Steps[1].StartCommit);
        Assert.Equal("beefed2", store.Moves(run.Id)[^1].BranchCommit);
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

        Assert.Null(store.Moves(run.Id)[^1].BranchCommit);
        Assert.Null(store.Find(run.Id)!.Steps[1].Commit);
    }

    [Fact]
    public void Move_OtherChangesChangeAState_ThrowsAndWritesNothing()
    {
        // A bug in the caller, not a refusal: a state changes only by the move itself.
        var store = NewStore();
        var run = store.Add(NewRun());

        Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.WithStep(1, step => step with { State = RunStepState.Running })));

        AssertSameRun(run, store.Find(run.Id)!);
        Assert.Single(store.Moves(run.Id));
    }

    [Fact]
    public void Move_RemovedRun_ReturnsNoSuchRun()
    {
        var store = NewStore();
        var run = store.Add(NewRun());

        store.Remove(run.Id);

        Assert.IsType<MoveResult.NoSuchRun>(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));
        Assert.Empty(store.Moves(run.Id));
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

        Assert.Single(results.OfType<MoveResult.Moved>());

        var refused = Assert.Single(results.OfType<MoveResult.Refused>());
        var stored = store.Find(run.Id)!.Steps[0].State;

        // The loser saw the winner's state.
        Assert.Equal(stored, refused.State);
        Assert.Contains(stored, new[] { RunStepState.Succeeded, RunStepState.Cancelled });
        Assert.Equal(2, store.Moves(run.Id).Count);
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
                1, "beefed2", "sess-1", new StepRanWith { Program = "claude-code 2" }, CheckVerdict.Fail)));

        var retried = MovedRun(store.Move(run.Id, 1, StepEvent.Retry, startCommit: "feed003")).Steps[1];

        Assert.Equal(RunStepState.Running, retried.State);
        Assert.Equal(2, retried.Attempt);
        Assert.Equal("feed003", retried.StartCommit);
        Assert.NotNull(retried.StartedAt);
        Assert.Null(retried.FinishedAt);
        Assert.Null(retried.Commit);
        Assert.Null(retried.Detail);
        Assert.Null(retried.SessionId);
        Assert.Null(retried.RanWith);
        Assert.Null(retried.CheckVerdict);

        var move = store.Moves(run.Id)[^1];

        Assert.Equal((RunStepState.Interrupted, StepEvent.Retry, RunStepState.Running), (move.FromState, move.Event, move.ToState));
        Assert.Equal("feed003", move.BranchCommit);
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

        Assert.Empty(retried.FilesCommittedApart);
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
        store.Update(run.Id, current => current.Waiting(2));
        MovedRun(store.Move(run.Id, 2, StepEvent.Fail, "The card could not be read: something."));

        var before = DateTimeOffset.UtcNow;
        var retried = MovedRun(store.Move(run.Id, 2, StepEvent.Retry, startCommit: "ignored")).Steps[2];

        // Marked reached afresh, as walking to it would, since only a reached step is answered.
        Assert.Equal(RunStepState.Waiting, retried.State);
        Assert.True(retried.StartedAt >= before);
        Assert.Equal(2, retried.Attempt);
        Assert.Null(retried.StartCommit);
        Assert.Null(retried.FinishedAt);
        Assert.Null(retried.Detail);
        Assert.Null(store.Moves(run.Id)[^1].BranchCommit);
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
            new RunStep
            {
                Name = "Fix",
                Kind = RunStepKind.Edit,
                Performer = RunPerformer.Agent,
                Stage = RunStage.Review,
                Origin = RunStepOrigin.ReviewLoop,
                Round = 2,
            },
        ]));

        MovedRun(store.Move(run.Id, 2, StepEvent.Start, startCommit: "c0ffee1"));
        MovedRun(store.Move(run.Id, 2, StepEvent.Fail, "The fix failed."));

        var retried = MovedRun(store.Move(run.Id, 2, StepEvent.Retry, startCommit: "feed003")).Steps[2];

        Assert.Equal(RunStepOrigin.ReviewLoop, retried.Origin);
        Assert.Equal(2, retried.Round);
        Assert.Equal(2, retried.Attempt);
        Assert.Equal(RunStepState.Running, retried.State);
    }

    [Fact]
    public void Move_PauseAtADecision_RestsTheStepAndSurvivesARestart()
    {
        // A paused run must come back paused after a restart, still reached and still on its first
        // attempt, or the person's Resume and Cancel would have nothing to act on.
        var run = AddedAtADecision(NewStore());
        var before = NewStore().Find(run.Id)!.Steps[2];

        var paused = MovedRun(NewStore().Move(run.Id, 2, StepEvent.Pause)).Steps[2];

        Assert.Equal(RunStepState.Paused, paused.State);

        // A new instance, as if the process had restarted.
        var restarted = NewStore();
        var found = restarted.Find(run.Id)!;

        Assert.Equal(RunStepState.Paused, found.Steps[2].State);
        Assert.Equal(RunState.Paused, found.State);
        Assert.Equal(before.StartedAt, found.Steps[2].StartedAt);
        Assert.Equal(1, found.Steps[2].Attempt);
        Assert.Null(found.Steps[2].FinishedAt);

        var move = restarted.Moves(run.Id)[^1];

        Assert.Equal((RunStepState.Waiting, StepEvent.Pause, RunStepState.Paused), (move.FromState, move.Event, move.ToState));

        using var connection = Open();

        Assert.Equal(
            ("Waiting", "Pause", "Paused"),
            connection.QuerySingle<(string FromState, string Event, string ToState)>(
                "SELECT FromState, Event, ToState FROM StepMoves WHERE RunId = @Id ORDER BY Number DESC LIMIT 1",
                new { Id = run.Id }));
    }

    [Fact]
    public void Move_ResumeOfAPausedDecision_PutsItBackToWaitingAndSurvivesARestart()
    {
        // Resume leaves Paused for Waiting, where the decision's three choices are offered again.
        var run = AddedAtADecision(NewStore());

        MovedRun(NewStore().Move(run.Id, 2, StepEvent.Pause));

        var resumed = MovedRun(NewStore().Move(run.Id, 2, StepEvent.Resume)).Steps[2];

        Assert.Equal(RunStepState.Waiting, resumed.State);

        // A new instance, as if the process had restarted.
        var restarted = NewStore();
        var found = restarted.Find(run.Id)!;

        Assert.Equal(RunStepState.Waiting, found.Steps[2].State);
        Assert.Equal(1, found.Steps[2].Attempt);
        Assert.NotNull(found.Steps[2].StartedAt);
        Assert.Null(found.Steps[2].FinishedAt);

        var move = restarted.Moves(run.Id)[^1];

        Assert.Equal((RunStepState.Paused, StepEvent.Resume, RunStepState.Waiting), (move.FromState, move.Event, move.ToState));
    }

    [Fact]
    public void Moves_RunWithNone_IsEmpty()
    {
        Assert.Empty(NewStore().Moves("deadbeef"));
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

        Assert.Equal(
            [(1, StepEvent.Start), (3, StepEvent.Finish)],
            store.Moves(run.Id).Select(move => (move.Number, move.Event)));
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

        Assert.Equal(
            (RunStepState.Running, StepEvent.RunOutOfAllowance, RunStepState.Interrupted),
            (move.FromState, move.Event, move.ToState));
    }

    [Fact]
    public void Update_ChangesAState_ThrowsAndWritesNothing()
    {
        // A state changes only through Move, which checks it and records it.
        var store = NewStore();
        var run = store.Add(NewRun());

        var exception = Assert.Throws<InvalidOperationException>(
            () => store.Update(run.Id, current => current.Succeeded(0, "Copied.")));

        Assert.Equal("A step's state changes only through Move.", exception.Message);
        AssertSameRun(run, store.Find(run.Id)!);
        Assert.Single(store.Moves(run.Id));
    }

    [Fact]
    public void Update_InsertsWaitingStepsAfterTheStepThatJustFinished_Succeeds()
    {
        // What a loop does: new steps directly after the one that just finished, before the next starts.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        RunStep fix = new()
        {
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
            Origin = RunStepOrigin.ReviewLoop,
        };

        var updated = store.Update(run.Id, current => current.InsertingAfter(0, RunStage.Plan, [fix]));

        Assert.NotNull(updated);
        Assert.Equal("Fix", store.Find(run.Id)!.Steps[1].Name);

        var dropped = store.Update(run.Id, current => Dropping(current, 1, 1));

        Assert.NotNull(dropped);
        Assert.Equal(run.Steps.Count, store.Find(run.Id)!.Steps.Count);
    }

    [Fact]
    public void Update_InsertsAWaitingStepNotDirectlyAfterTheLastFinished_Throws()
    {
        // The loop may redraw only the waiting steps directly after the step that just finished
        // (ADR-009 §1; #269).
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        RunStep fix = new() { Name = "Fix", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent };

        var exception = Assert.Throws<InvalidOperationException>(
            () => store.Update(run.Id, current => current.InsertingAfter(1, RunStage.Plan, [fix])));

        Assert.Contains("only directly after", exception.Message);
        Assert.Equal(run.Steps.Count, store.Find(run.Id)!.Steps.Count);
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

        var exception = Assert.Throws<InvalidOperationException>(() => store.Update(
            run.Id,
            current => current with
            {
                Steps =
                [
                    current.Steps[0], LoopStep("N"), current.Steps[1], LoopStep("M"), .. current.Steps.Skip(2),
                ],
            }));

        Assert.Contains("only directly after", exception.Message);
        Assert.Equal(before.Steps.Count, store.Find(run.Id)!.Steps.Count);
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
        Assert.Equal(moves, MoveRows(run.Id));
        Assert.Equal(costs, CostRows(run.Id));

        // Land sits after the inserted pair; its rows still name it, and the inserted steps have none.
        var stored = store.Find(run.Id)!;

        Assert.NotNull(inserted);
        Assert.Equal(landId, stored.Steps[4].Id);
        Assert.Equal(
            [2, 2],
            store.Moves(run.Id)
                .Where(move => move.StepId == landId && move.Event is StepEvent.Interrupt or StepEvent.Retry)
                .Select(move => move.PositionWhenWritten));
        Assert.DoesNotContain(store.Moves(run.Id), move => move.StepId == stored.Steps[2].Id);
        Assert.DoesNotContain(store.Moves(run.Id), move => move.StepId == stored.Steps[3].Id);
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

        Assert.Equal(moves, MoveRows(run.Id));
        Assert.Equal(costs, CostRows(run.Id));
        Assert.Equal(resolve.Id.ToString(), Assert.Single(costs).Split('|')[3]);

        // Read back as a restart would: the cost's step is not in the list, and is in the dropped ones.
        var restarted = NewStore().Find(run.Id)!;

        Assert.Equal(3, restarted.Steps.Count);
        Assert.DoesNotContain(restarted.Steps, step => step.Id == resolve.Id);
        Assert.Equal(["Resolve", "Check"], restarted.DroppedSteps.Select(step => step.Name));
        Assert.Equal(resolve.Id, restarted.DroppedSteps[0].Id);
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
        store.Update(run.Id, current => current.Waiting(2));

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
        Assert.Equal(moves.Count + 1, MoveRows(run.Id).Count);
        Assert.Equal(moves, MoveRows(run.Id).Take(moves.Count));
        Assert.Equal(costs, CostRows(run.Id));

        // The dropped step left the list for the run's dropped steps, and its cost still names it.
        var answered = store.Find(run.Id)!;

        Assert.DoesNotContain(answered.Steps, step => step.Id == dropped.Id);
        Assert.Equal(dropped.Id, Assert.Single(answered.DroppedSteps).Id);
        Assert.Contains(CostRows(run.Id), row => row.Split('|')[3] == dropped.Id.ToString());
    }

    [Fact]
    public void Update_InsertsAWaitingStepWhileAStepRuns_Throws()
    {
        // A list may be redrawn only between steps: Prepare is still running here.
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = new() { Name = "Fix", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent };

        var exception = Assert.Throws<InvalidOperationException>(
            () => store.Update(run.Id, current => current.InsertingAfter(0, RunStage.Plan, [fix])));

        Assert.Contains("before the next one starts", exception.Message);
        Assert.Equal(run.Steps.Count, store.Find(run.Id)!.Steps.Count);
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

        var exception = Assert.Throws<InvalidOperationException>(() => store.Update(
            run.Id,
            current => current.WithStep(4, step => step with
            {
                Kind = RunStepKind.Check,
                Name = "Another check",
                Origin = RunStepOrigin.CheckLoop,
            })));

        Assert.Contains("before the next one starts", exception.Message);
        Assert.Equal(before, store.Find(run.Id)!.Steps[4]);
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

        store.Update(run.Id, current => current.Waiting(2));

        var before = store.Find(run.Id)!.Steps[2];

        var exception = Assert.Throws<InvalidOperationException>(
            () => store.Update(run.Id, current => current.WithStep(2, step => step with { Name = "Wait here" })));

        Assert.Contains("before the next one starts", exception.Message);
        Assert.Equal(before, store.Find(run.Id)!.Steps[2]);
    }

    [Fact]
    public void Move_OtherChangesAddDirectlyAfterTheMovedStep_Succeeds()
    {
        // A loop's steps are written with the ending that decided them (#194, #268).
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = new() { Name = "Fix", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent };

        var moved = MovedRun(store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.InsertingAfter(0, RunStage.Plan, [fix])));

        Assert.Equal("Fix", moved.Steps[1].Name);
    }

    [Fact]
    public void Move_OtherChangesAddDeeperInTheWaitingTail_ThrowsAndWritesNothing()
    {
        // A move's other changes may add or drop steps only directly after the moved step (#269).
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = new() { Name = "Fix", Kind = RunStepKind.Edit, Performer = RunPerformer.Agent };

        var exception = Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.InsertingAfter(1, RunStage.Plan, [fix])));

        Assert.Contains("only directly after the moved step", exception.Message);
        Assert.Single(store.Moves(run.Id));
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

        var exception = Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Retry,
            otherChanges: current => current.InsertingAfter(1, RunStage.Plan, [LoopStep("Fix")])));

        Assert.Contains("only directly after the moved step", exception.Message);
        Assert.Equal(moves, store.Moves(run.Id).Count);
        Assert.Equal(RunStepState.Cancelled, store.Find(run.Id)!.Steps[2].State);
    }

    [Fact]
    public void Move_OtherChangesDropAWorkflowStepAfterADecision_ThrowsAndWritesNothing()
    {
        // An answer drops only the waiting steps of its own loop directly after it, never a step
        // from the person's list (ADR-009 §1; #269).
        var store = NewStore();
        var run = AddedAtADecision(store);

        var exception = Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Answer, "Go on.",
            otherChanges: current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position != 3)],
            }));

        Assert.Contains("own loop", exception.Message);
        Assert.Equal(run.Steps.Count, store.Find(run.Id)!.Steps.Count);
    }

    [Fact]
    public void Move_OtherChangesDropAnotherLoopsStepAfterADecision_ThrowsAndWritesNothing()
    {
        // A Review loop's decision does not drop a waiting step the Check loop added after it.
        var store = NewStore();
        var run = AddedAtADecision(store, afterIt: RunStepOrigin.CheckLoop);

        var exception = Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Answer, "Go on.",
            otherChanges: current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position != 3)],
            }));

        Assert.Contains("own loop", exception.Message);
        Assert.Equal(run.Steps.Count, store.Find(run.Id)!.Steps.Count);
    }

    [Fact]
    public void Move_OtherChangesDropTheLandStepAfterADecision_ThrowsAndWritesNothing()
    {
        // Land is on the person's list too, so an answer never drops it, however many steps it adds.
        var store = NewStore();
        var run = AddedAtADecision(store);

        var exception = Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 2, StepEvent.Answer, "Go on.",
            otherChanges: current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position is not (3 or 4))],
            }));

        Assert.Contains("own loop", exception.Message);
        Assert.Equal(run.Steps.Count, store.Find(run.Id)!.Steps.Count);
    }

    [Fact]
    public void Move_AnEndingAndTheStepsItsLoopAdded_AreOneMove()
    {
        // One decision, one write: the ending and every step its loop added are stored together, so
        // one move is appended and the added steps are in the run it returned (#194, #268).
        var store = NewStore();
        var run = store.Add(NewRun());

        RunStep fix = new()
        {
            Name = "Fix",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
            Origin = RunStepOrigin.ReviewLoop,
            Round = 1,
        };

        var moved = MovedRun(store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.InsertingAfter(0, RunStage.Review, [fix])));

        Assert.Equal(2, store.Moves(run.Id).Count);
        Assert.Equal("Fix", moved.Steps[1].Name);
        Assert.Equal("Fix", store.Find(run.Id)!.Steps[1].Name);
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

        Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.Applying(change)));

        Assert.Equal(RunStepState.Running, store.Find(run.Id)!.Steps[0].State);
        Assert.Single(store.Moves(run.Id));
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

        var exception = Assert.Throws<InvalidOperationException>(() => store.Update(
            run.Id, current => current with
            {
                Steps = [.. current.Steps.Where((_, position) => position != 2)],
            }));

        Assert.Contains("person's list", exception.Message);
        AssertSameRun(stored, store.Find(run.Id)!);
        Assert.Equal(moves, store.Moves(run.Id));
    }

    [Fact]
    public void Update_MarksAStepReached_Succeeds()
    {
        // Reaching a person's step records a time and moves no state.
        var store = NewStore();
        var run = store.Add(NewRun());

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        var updated = store.Update(run.Id, current => current.Waiting(1));

        Assert.NotNull(updated!.Steps[1].StartedAt);
        Assert.Equal(RunStepState.Waiting, store.Find(run.Id)!.Steps[1].State);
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

        var exception = Assert.Throws<InvalidOperationException>(
            () => store.Update(run.Id, current => current.WithStep(0, step => step with { StartedAt = DateTimeOffset.UtcNow.AddMinutes(1) })));

        Assert.Equal("A started step's attempt, starting point and times change only through Move.", exception.Message);
        AssertSameRun(run, store.Find(run.Id)!);
        Assert.Single(store.Moves(run.Id));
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

        Assert.NotNull(updated);
        Assert.Equal(("Planned again.", "abc1234"), (step.Detail, step.Commit));
    }

    [Fact]
    public void Remove_Always_RemovesTheRunsMoves()
    {
        var store = NewStore();
        var run = store.Add(NewRun());
        var other = store.Add(NewRun("bbbbbbbb"));

        MovedRun(store.Move(run.Id, 0, StepEvent.Finish, "Copied."));

        Assert.True(store.Remove(run.Id));

        Assert.Empty(store.Moves(run.Id));
        Assert.Single(store.Moves(other.Id));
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

        Assert.Equal(2, found.Attempt);
        Assert.Equal("c0ffee2", found.StartCommit);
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

        Assert.Equal([1, 2, 3, 4, 5, 6], ids);
        Assert.Equal(ids, restarted.Steps.Select(step => step.Id));
        Assert.Equal(7, restarted.NextStepId);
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

        Assert.Equal([4, 5], first.Steps.Skip(2).Take(2).Select(step => step.Id));
        Assert.Equal([6, 7], second.Steps.Skip(2).Take(2).Select(step => step.Id));
        Assert.Equal(8, NewStore().Find(run.Id)!.NextStepId);
    }

    [Fact]
    public void Add_StepWithoutAnIdentity_Throws()
    {
        // The store numbers nothing: a run's steps arrive numbered from Workflow.NewSteps (#373).
        var run = NewRun();

        var exception = Assert.Throws<ArgumentException>(
            () => NewStore().Add(run.WithStep(2, step => step with { Id = 0 })));

        Assert.Contains("identity of 1 or more", exception.Message);
    }

    [Fact]
    public void Add_TwoStepsShareAnIdentity_Throws()
    {
        var run = NewRun();

        var exception = Assert.Throws<ArgumentException>(
            () => NewStore().Add(run.WithStep(2, step => step with { Id = 2 })));

        Assert.Contains("share the identity 2", exception.Message);
    }

    [Fact]
    public void Add_NextStepIdNotPastEveryStep_Throws()
    {
        // A next number at or below a step's would give that number a second time.
        var exception = Assert.Throws<ArgumentException>(() => NewStore().Add(NewRun() with { NextStepId = 6 }));

        Assert.Contains("must be past it", exception.Message);
    }

    [Fact]
    public void Add_RunWithDroppedSteps_Throws()
    {
        var run = NewRun();

        var exception = Assert.Throws<ArgumentException>(
            () => NewStore().Add(run with { DroppedSteps = [run.Steps[1] with { Id = 7 }], NextStepId = 8 }));

        Assert.Equal("A new run cannot have dropped steps. (Parameter 'run')", exception.Message);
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

        var exception = Assert.Throws<InvalidOperationException>(() => store.Update(
            run.Id,
            current => current with
            {
                Steps = [current.Steps[0], LoopStep("Fix") with { Id = 7 }, .. current.Steps.Skip(1)],
            }));

        Assert.Contains("which this run has already given", exception.Message);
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

        var exception = Assert.Throws<InvalidOperationException>(() => store.Move(
            run.Id, 0, StepEvent.Finish, "Copied.",
            otherChanges: current => current.WithStep(3, step => step with { Id = 9 }) with { NextStepId = 10 }));

        Assert.Contains("keeps its identity for good", exception.Message);
        AssertSameRun(run, store.Find(run.Id)!);
        Assert.Equal(moves, MoveRows(run.Id));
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

        Assert.NotNull(found);
        Assert.All(found!.Steps, step => Assert.Equal(1, step.Attempt));
        Assert.All(found.Steps, step => Assert.Null(step.StartCommit));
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
            (RunStepOrigin.CheckLoop, 2),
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

        Assert.Contains("\"origin\":\"ReviewLoop\"", stepsText);
        Assert.Contains("\"origin\":\"CheckLoop\"", stepsText);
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

        Assert.Contains("\"origin\":\"ReviewLoop\"", stepsText);
        Assert.Contains("\"origin\":\"Workflow\"", stepsText);
        Assert.Contains("\"round\":1", stepsText);

        // Never the enum's number, which is what Dapper would store if this were a plain column.
        Assert.DoesNotContain("\"origin\":1", stepsText);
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

        Assert.NotNull(found);
        Assert.All(found!.Steps, step => Assert.Equal(RunStepOrigin.Workflow, step.Origin));
        Assert.All(found.Steps, step => Assert.Null(step.Round));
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

        Assert.Equal(("a3f21b9c", 1L, 3L, 3L, 2L, "Edit", "Fix", "ReviewLoop", 2L, "claude",
            "claude-code 2.1.269", "claude-sonnet-5", "xhigh", "Failed"),
            (row.RunId, row.Number, row.PositionWhenWritten, row.StepId, row.Attempt, row.Kind, row.Name, row.Origin, row.Round,
                row.Agent, row.Program, row.Model, row.Effort, row.Outcome));

        // Whole milliseconds, and the time is UTC round-trip text (§6, §14).
        Assert.Equal(4321, row.DurationMs);
        Assert.Equal(8122, row.ModelMs);
        Assert.Equal(7, row.Turns);
        Assert.Equal("2026-09-30T12:34:56.0000000+00:00", row.FinishedAt);

        Assert.Equal(
            "real",
            connection.ExecuteScalar<string>("SELECT typeof(SizeInDollars) FROM StepCosts WHERE RunId = @RunId",
                new { RunId = "a3f21b9c" }));
        Assert.Equal(0.1559284, row.SizeInDollars!.Value, 1e-9);

        Assert.Equal(4, row.InputTokens);
        Assert.Equal(485, row.OutputTokens);
        Assert.Equal(35127, row.CacheReadTokens);
        Assert.Equal(35761, row.CacheWriteTokens);
        Assert.Equal(94, row.ReasoningTokens);
    }

    [Fact]
    public void Record_CostWithNoUsage_LeavesTheUsageColumnsNull()
    {
        var store = NewStore();

        store.Record(Cost("a3f21b9c", usage: null));

        using var connection = Open();

        var row = connection.QuerySingle<CostRow>(
            "SELECT * FROM StepCosts WHERE RunId = @RunId", new { RunId = "a3f21b9c" });

        Assert.Null(row.ModelMs);
        Assert.Null(row.InputTokens);
        Assert.Null(row.OutputTokens);
        Assert.Null(row.CacheReadTokens);
        Assert.Null(row.CacheWriteTokens);
        Assert.Null(row.ReasoningTokens);
    }

    [Fact]
    public void Record_TwoRuns_NumbersEachRunsCostsFromOne()
    {
        var store = NewStore();

        store.Record(Cost("a3f21b9c"));
        store.Record(Cost("a3f21b9c"));
        store.Record(Cost("bbbbbbbb"));

        using var connection = Open();

        Assert.Equal(
            [1L, 2L],
            connection.Query<long>(
                "SELECT Number FROM StepCosts WHERE RunId = @RunId ORDER BY Number",
                new { RunId = "a3f21b9c" }));

        Assert.Equal(
            [1L],
            connection.Query<long>(
                "SELECT Number FROM StepCosts WHERE RunId = @RunId ORDER BY Number",
                new { RunId = "bbbbbbbb" }));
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

        Assert.True(store.Remove(run.Id));

        using var connection = Open();

        Assert.Equal(
            0,
            connection.ExecuteScalar<long>("SELECT COUNT(*) FROM StepCosts WHERE RunId = @Id", new { Id = run.Id }));
        Assert.Equal(
            1,
            connection.ExecuteScalar<long>("SELECT COUNT(*) FROM StepCosts WHERE RunId = @Id", new { Id = other.Id }));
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

        Assert.Equal(new[] { run.Directory! }, store.Directories());
    }

    [Fact]
    public void Directories_RunWithNoDirectory_OmitsIt()
    {
        var store = NewStore();
        var run = NewRun() with { Directory = null };

        store.Add(run);

        Assert.Empty(store.Directories());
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

    private static Run MovedRun(MoveResult result) => Assert.IsType<MoveResult.Moved>(result).Run;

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

        Assert.Equal("Cancelled by a person.", cancelled.Detail);
        Assert.Equal("scope: Is this too broad?", cancelled.AskedWhenCancelled);

        MovedRun(NewStore().Move(run.Id, 2, StepEvent.Retry));

        var retried = NewStore().Find(run.Id)!.Steps[2];

        Assert.Equal(RunStepState.Waiting, retried.State);
        Assert.Equal("scope: Is this too broad?", retried.Detail);
        Assert.Null(retried.AskedWhenCancelled);
    }

    /// <summary>A waiting step a loop added, told apart from the others by its name.</summary>
    private static RunStep LoopStep(string name, RunStepOrigin origin = RunStepOrigin.CheckLoop) => new()
    {
        Name = name,
        Kind = RunStepKind.Edit,
        Performer = RunPerformer.Agent,
        Origin = origin,
        Round = 1,
    };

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
        store.Update(run.Id, current => current.Waiting(2));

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

        Assert.Equal((8, 7, 9), (stored.Steps[1].Id, stored.DroppedSteps[0].Id, stored.NextStepId));

        var exception = Assert.Throws<InvalidOperationException>(() => store.Update(run.Id, change));

        Assert.Contains(because, exception.Message);

        var after = store.Find(run.Id)!;

        AssertSameRun(stored, after);
        Assert.Equal(stored.NextStepId, after.NextStepId);
        Assert.Equal(stored.DroppedSteps.Select(step => step.Name), after.DroppedSteps.Select(step => step.Name));
        Assert.Equal(moves, MoveRows(run.Id));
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

        var exception = Assert.Throws<InvalidOperationException>(() => store.Update(run.Id, change));

        Assert.Equal("A started step's attempt, starting point and times change only through Move.", exception.Message);
        AssertSameRun(stored, store.Find(run.Id)!);
        Assert.Equal(moves, store.Moves(run.Id));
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
                Assert.True(step!.AsObject().Remove(field), $"The stored step had no {field}.");
            }
        }

        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id",
            new { Steps = steps.ToJsonString(), Id = id });
    }

    private SqliteRunStore NewStore() => new(_path, NullLogger<SqliteRunStore>.Instance);

    private void CorruptSteps(string id)
    {
        using var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();
        connection.Execute("UPDATE Runs SET Steps = @Steps WHERE Id = @Id", new { Steps = "not json", Id = id });
    }

    /// <summary>
    /// Rewrites a stored row's steps with the "agent" and "model" fields stripped out of each one,
    /// standing in for a run written before a step could name its own agent.
    /// </summary>
    private void RemoveAgentAndModelFromStoredSteps(string id)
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
        }

        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id",
            new { Steps = steps.ToJsonString(), Id = id });
    }

    private static Run NewRun(string id = "a3f21b9c") => new()
    {
        Id = id,
        Repository = "someone/some-repo",
        CardNumber = 31,
        CardTitle = "The agent steps",
        CardUrl = "https://github.com/someone/some-repo/issues/31",
        ItemId = "PVTI_abc123",
        StartedAt = DateTimeOffset.UtcNow,
        Steps = Workflow.Default.NewSteps(),
        NextStepId = Workflow.Default.Steps.Count + 1,
        Branch = "run/31-the-agent-steps-a3f21b9c",
        Directory = @"C:\work\a3f21b9c",
        BaseBranch = "main",
        BaseCommit = "9f3b0cbdeadbeef0000000000000000000000000",
        PullRequestNumber = 42,
        PullRequestUrl = "https://github.com/someone/some-repo/pull/42",
    };

    private static void AssertSameRun(Run expected, Run actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Repository, actual.Repository);
        Assert.Equal(expected.Agent, actual.Agent);
        Assert.Equal(expected.CardNumber, actual.CardNumber);
        Assert.Equal(expected.CardTitle, actual.CardTitle);
        Assert.Equal(expected.CardUrl, actual.CardUrl);
        Assert.Equal(expected.ItemId, actual.ItemId);
        Assert.Equal(expected.StartedAt, actual.StartedAt);
        Assert.Equal(expected.Branch, actual.Branch);
        Assert.Equal(expected.Directory, actual.Directory);
        Assert.Equal(expected.BaseBranch, actual.BaseBranch);
        Assert.Equal(expected.BaseCommit, actual.BaseCommit);
        Assert.Equal(expected.PullRequestNumber, actual.PullRequestNumber);
        Assert.Equal(expected.PullRequestUrl, actual.PullRequestUrl);
        Assert.Equal(expected.Steps, actual.Steps);
    }
}
