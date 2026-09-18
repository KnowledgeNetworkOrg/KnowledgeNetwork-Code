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
    public void Add_and_find_round_trip_every_field()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        AssertSameRun(run, found!);
    }

    [Fact]
    public void Find_matches_the_id_in_a_different_letter_case()
    {
        var store = NewStore();
        var run = NewRun("A3F21B9C");

        store.Add(run);

        var found = store.Find("a3f21b9c");

        Assert.NotNull(found);
        Assert.Equal("A3F21B9C", found!.Id);
    }

    [Fact]
    public void All_returns_every_run_newest_first()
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
    public void Update_applies_the_change_and_returns_the_stored_run()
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
    public void Update_returns_null_when_there_is_no_such_run()
    {
        var store = NewStore();

        Assert.Null(store.Update("deadbeef", current => current));
    }

    [Fact]
    public void Remove_deletes_the_row_and_reports_whether_one_was_there()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);

        Assert.True(store.Remove(run.Id));
        Assert.Null(store.Find(run.Id));
        Assert.False(store.Remove(run.Id));
    }

    [Fact]
    public void A_run_written_by_one_store_instance_reads_back_identically_from_a_new_one()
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
    public void The_steps_column_holds_the_vocabulary_words_not_numbers()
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
    public void All_skips_a_row_whose_steps_are_not_valid_json_and_still_returns_the_rest()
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
    public void Find_skips_a_row_whose_steps_are_not_valid_json()
    {
        var store = NewStore();
        var damaged = NewRun();

        store.Add(damaged);
        CorruptSteps(damaged.Id);

        Assert.Null(store.Find(damaged.Id));
    }

    [Fact]
    public void A_run_stored_with_no_stage_on_its_steps_reads_back_with_each_steps_default_stage()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveStageFromStoredSteps(run.Id);

        var found = store.Find(run.Id);

        Assert.NotNull(found);
        Assert.Equal(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Implementation, RunStage.Land],
            found!.Steps.Select(step => step.Stage));
    }

    [Fact]
    public void All_also_fills_in_default_stages_for_a_run_stored_with_none()
    {
        var store = NewStore();
        var run = NewRun();

        store.Add(run);
        RemoveStageFromStoredSteps(run.Id);

        var all = store.All();
        var found = Assert.Single(all);

        Assert.Equal(
            [RunStage.Plan, RunStage.Plan, RunStage.Implementation, RunStage.Implementation, RunStage.Land],
            found.Steps.Select(step => step.Stage));
    }

    [Fact]
    public void A_runs_stages_survive_being_written_and_read_back()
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
    public void A_file_whose_user_version_is_higher_than_two_is_refused()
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
    public void A_run_keeps_the_agent_it_chose_through_a_restart()
    {
        var run = NewRun() with { Agent = "opencode" };

        NewStore().Add(run);

        Assert.Equal("opencode", NewStore().Find(run.Id)!.Agent);
    }

    [Fact]
    public void A_version_one_file_gains_the_agent_column_and_its_runs_read_back_as_claude()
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
