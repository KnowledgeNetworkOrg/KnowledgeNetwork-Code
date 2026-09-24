using System.Text.Json.Nodes;
using Dapper;
using KnowledgeNetwork.Orchestration.Runs;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace KnowledgeNetwork.Orchestration.Tests;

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
public sealed class SqliteRunStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("kn-runs-").FullName;
    private readonly string _path;

    public SqliteRunStoreTests()
    {
        _path = Path.Combine(_folder, "runs.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Find_AddedRun_ReturnsEveryField()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        AssertSameRun(run, found!);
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

        NewStore().Add(run);

        // A brand-new instance, as if the process had restarted, opening the same file.
        var afterRestart = NewStore();
        var found = afterRestart.Find(run.Id);

        Assert.NotNull(found);
        AssertSameRun(run, found!);
    }

    [Fact]
    public void Add_Always_StoresStepWordsNotNumbers()
    {
        var store = NewStore();
        var run = NewRun().Succeeded(0, "Copied the repository and cut a branch.");

        store.Add(run);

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
    public void Find_StepsWithoutStage_FillsDefaultStages()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveStageFromStoredSteps(run.Id);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        Assert.Equal(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Review, RunStage.Review, RunStage.Land],
            found!.Steps.Select(step => step.Stage));
    }

    [Fact]
    public void All_StepsWithoutStage_FillsDefaultStages()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveStageFromStoredSteps(run.Id);

        var all = store.All();
        var found = Assert.Single(all);

        Assert.Equal(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Review, RunStage.Review, RunStage.Land],
            found.Steps.Select(step => step.Stage));
    }

    [Fact]
    public void Find_StepsWithStages_KeepsStages()
    {
        var store = NewStore();

        var run = NewRun() with
        {
            Steps = Workflow.NewSteps(AgentStepRunnerTests.Kinds(
                RunStepKind.Prepare,
                RunStepKind.Plan,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Review,
                RunStepKind.Edit,
                RunStepKind.Check,
                RunStepKind.Land)),
        };

        store.Add(run);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        Assert.Equal(run.Steps.Select(step => step.Stage), found!.Steps.Select(step => step.Stage));
        AssertSameRun(run, found!);
    }

    [Fact]
    public void Constructor_UserVersionAboveTwo_Throws()
    {
        using (var connection = new SqliteConnection($"Data Source={_path}"))
        {
            connection.Open();
            connection.Execute("PRAGMA user_version = 3;");
        }

        var exception = Assert.Throws<InvalidOperationException>(NewStore);

        Assert.Contains("newer version of this tool", exception.Message);
    }

    [Fact]
    public void Find_AfterRestart_KeepsChosenAgent()
    {
        var run = NewRun() with { Agent = "opencode" };

        NewStore().Add(run);

        Assert.Equal("opencode", NewStore().Find(run.Id)!.Agent);
    }

    [Fact]
    public void Find_AfterRestart_KeepsTheReviewsBound()
    {
        // The review loop reads its bound off the run's own Review step, so a run resumed after a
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
    public void Constructor_VersionOneFile_AddsAgentColumnAsClaude()
    {
        // The layout exactly as version 1 wrote it, before a run named its agent.
        using (var connection = new SqliteConnection($"Data Source={_path}"))
        {
            connection.Open();
            connection.Execute(
                """
                CREATE TABLE Runs (
                    Id                TEXT    NOT NULL PRIMARY KEY COLLATE NOCASE,
                    Repository        TEXT    NOT NULL,
                    CardNumber        INTEGER,
                    CardTitle         TEXT    NOT NULL,
                    CardUrl           TEXT,
                    ItemId            TEXT,
                    StartedAt         TEXT    NOT NULL,
                    Branch            TEXT,
                    Directory         TEXT,
                    BaseBranch        TEXT,
                    BaseCommit        TEXT,
                    PullRequestNumber INTEGER,
                    PullRequestUrl    TEXT,
                    Steps             TEXT    NOT NULL
                );
                INSERT INTO Runs (Id, Repository, CardTitle, StartedAt, Steps)
                VALUES ('0ld0ne01', 'someone/some-repo', 'An old run', '2026-09-10T09:00:00+00:00', '[]');
                PRAGMA user_version = 1;
                """);
        }

        var store = NewStore();

        Assert.Equal("claude", store.Find("0ld0ne01")!.Agent);

        // And a second start, with the column already there, opens the file without trying to
        // add it again.
        Assert.NotNull(NewStore().Find("0ld0ne01"));
    }

    private SqliteRunStore NewStore() => new(_path, NullLogger<SqliteRunStore>.Instance);

    private void CorruptSteps(string id)
    {
        using var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();
        connection.Execute("UPDATE Runs SET Steps = @Steps WHERE Id = @Id", new { Steps = "not json", Id = id });
    }

    /// <summary>
    /// Rewrites a stored row's steps with the "stage" field stripped out of each one, standing in
    /// for a run written before this field existed.
    /// </summary>
    private void RemoveStageFromStoredSteps(string id)
    {
        using var connection = new SqliteConnection($"Data Source={_path}");
        connection.Open();

        var stepsText = connection.QuerySingle<string>(
            "SELECT Steps FROM Runs WHERE Id = @Id", new { Id = id });

        var steps = JsonNode.Parse(stepsText)!.AsArray();

        foreach (var step in steps)
        {
            step!.AsObject().Remove("stage");
        }

        connection.Execute(
            "UPDATE Runs SET Steps = @Steps WHERE Id = @Id",
            new { Steps = steps.ToJsonString(), Id = id });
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
