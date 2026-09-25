using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// Where the runs database file lives.
/// </summary>
/// <remarks>
/// Modelled exactly on <c>SettingsFile</c>: a location a person can override, defaulting to the
/// same local application-data folder everything else this tool owns already lives in. Since
/// 2026-09-14 this store is the one <c>IRunStore</c> the tool registers, and the path it is
/// given comes from here.
/// </remarks>
public static class RunsDatabaseFile
{
    /// <summary>Configuration key that overrides the location, mainly so tests need not touch a real one.</summary>
    public const string PathKey = "RunsDatabase";

    public static string Resolve(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var baseFolder = string.IsNullOrWhiteSpace(appData) ? Path.GetTempPath() : appData;

        return Path.Combine(baseFolder, "KnowledgeNetwork-Code", "runs.db");
    }
}

/// <summary>
/// The durable half of <see cref="IRunStore"/>: a SQLite file instead of a dictionary.
/// </summary>
/// <remarks>
/// See <c>docs/RUN_STORE_DESIGN.md</c> sections 4, 5, 6 and 10, which this class is those
/// sections turned into code. No in-memory mirror: every read opens its own connection and goes
/// to the file, because a cache in front of a database is a second copy of the same field.
/// </remarks>
public sealed class SqliteRunStore : IRunStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _connectionString;
    private readonly ILogger<SqliteRunStore> _logger;

    public SqliteRunStore(string databasePath, ILogger<SqliteRunStore> logger)
    {
        _logger = logger;

        var fullPath = Path.GetFullPath(databasePath);
        var folder = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        _connectionString = new SqliteConnectionStringBuilder { DataSource = fullPath }.ToString();

        using var connection = OpenConnection();

        var version = connection.ExecuteScalar<long>("PRAGMA user_version");

        if (version > 2)
        {
            throw new InvalidOperationException(
                $"The runs database at '{fullPath}' was written by a newer version of this tool " +
                "and cannot be opened here.");
        }

        connection.Execute(
            """
            CREATE TABLE IF NOT EXISTS Runs (
                Id                TEXT    NOT NULL PRIMARY KEY COLLATE NOCASE,
                Repository        TEXT    NOT NULL,
                Agent             TEXT    NOT NULL DEFAULT 'claude',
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
            """);

        // Version 2 added the Agent column. A database written before that has no column, and
        // CREATE TABLE IF NOT EXISTS will not add one, so it is added here and every old run is
        // backfilled to Claude Code. The column and the version number are written in one
        // transaction: a crash between the two would otherwise leave a version-1 file that already
        // has the column, and every later start would fail trying to add it again.
        using (var upgrade = connection.BeginTransaction())
        {
            if (version == 1)
            {
                connection.Execute("ALTER TABLE Runs ADD COLUMN Agent TEXT NOT NULL DEFAULT 'claude';", transaction: upgrade);
            }

            connection.Execute("PRAGMA user_version = 2;", transaction: upgrade);

            upgrade.Commit();
        }

        connection.Execute("PRAGMA journal_mode = 'WAL';");
    }

    public Run Add(Run run)
    {
        using var connection = OpenConnection();

        connection.Execute(
            """
            INSERT OR REPLACE INTO Runs
                (Id, Repository, Agent, CardNumber, CardTitle, CardUrl, ItemId, StartedAt,
                 Branch, Directory, BaseBranch, BaseCommit, PullRequestNumber, PullRequestUrl, Steps)
            VALUES
                (@Id, @Repository, @Agent, @CardNumber, @CardTitle, @CardUrl, @ItemId, @StartedAt,
                 @Branch, @Directory, @BaseBranch, @BaseCommit, @PullRequestNumber, @PullRequestUrl, @Steps)
            """,
            RunRow.From(run));

        return run;
    }

    public Run? Find(string id)
    {
        using var connection = OpenConnection();

        var row = connection.QuerySingleOrDefault<RunRow>(
            "SELECT * FROM Runs WHERE Id = @Id",
            new { Id = id });

        return row is not null && TryToRun(row, out var run) ? run : null;
    }

    public IReadOnlyList<Run> All()
    {
        using var connection = OpenConnection();

        var rows = connection.Query<RunRow>("SELECT * FROM Runs ORDER BY StartedAt DESC");
        var runs = new List<Run>();

        foreach (var row in rows)
        {
            if (TryToRun(row, out var run))
            {
                runs.Add(run);
            }
        }

        return runs;
    }

    public Run? Update(string id, Func<Run, Run> change)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        var row = connection.QuerySingleOrDefault<RunRow>(
            "SELECT * FROM Runs WHERE Id = @Id",
            new { Id = id },
            transaction);

        if (row is null || !TryToRun(row, out var current))
        {
            transaction.Rollback();

            return null;
        }

        var next = change(current);

        connection.Execute(
            """
            UPDATE Runs SET
                Repository = @Repository,
                Agent = @Agent,
                CardNumber = @CardNumber,
                CardTitle = @CardTitle,
                CardUrl = @CardUrl,
                ItemId = @ItemId,
                StartedAt = @StartedAt,
                Branch = @Branch,
                Directory = @Directory,
                BaseBranch = @BaseBranch,
                BaseCommit = @BaseCommit,
                PullRequestNumber = @PullRequestNumber,
                PullRequestUrl = @PullRequestUrl,
                Steps = @Steps
            WHERE Id = @Id
            """,
            RunRow.From(next),
            transaction);

        transaction.Commit();

        return next;
    }

    public bool Remove(string id)
    {
        using var connection = OpenConnection();

        var affected = connection.Execute("DELETE FROM Runs WHERE Id = @Id", new { Id = id });

        return affected > 0;
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();

        return connection;
    }

    /// <summary>
    /// Reads one row as a <see cref="Run"/>, or logs and refuses if its step list will not parse.
    /// </summary>
    /// <remarks>
    /// One damaged row must not blank the board, so this is never allowed to throw out of
    /// <see cref="All"/> or <see cref="Find"/> — a bad row is skipped, not fatal.
    /// </remarks>
    private bool TryToRun(RunRow row, [NotNullWhen(true)] out Run? run)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<List<StoredStep>>(row.Steps, JsonOptions) ?? [];
            var stages = Workflow.DefaultStages(stored.Select(step => (step.Kind, step.Stage)));

            var steps = stored
                .Select((step, index) => new RunStep
                {
                    Name = step.Name,
                    Kind = step.Kind,
                    Performer = step.Performer,
                    Stage = stages[index],
                    State = step.State,
                    StartedAt = step.StartedAt,
                    FinishedAt = step.FinishedAt,
                    Detail = step.Detail,
                    Commit = step.Commit,
                    SessionId = step.SessionId,
                    Agent = step.Agent,
                    Model = step.Model,
                    MaxFixes = step.MaxFixes,
                    RanWith = step.RanWith,
                    AcceptedOpenFindings = step.AcceptedOpenFindings,
                })
                .ToList();

            run = row.ToRun(steps);

            return true;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Run {RunId} has steps that could not be read and was skipped", row.Id);

            run = null;

            return false;
        }
    }

    /// <summary>
    /// A step exactly as <see cref="RunStep"/>, except its stage is nullable.
    /// </summary>
    /// <remarks>
    /// Deserializing straight into <see cref="RunStep"/> would silently turn a missing stage — the
    /// shape every row written before this card has — into stage Plan, its zero value, with nothing
    /// to say whether that was actually stored or just defaulted. Reading into this shape first
    /// keeps the two apart, so <see cref="Workflow.DefaultStages"/> can fill in only the ones that
    /// are genuinely missing, computed over the row's own list.
    /// </remarks>
    private sealed record StoredStep
    {
        public required string Name { get; init; }

        public required RunStepKind Kind { get; init; }

        public required RunPerformer Performer { get; init; }

        public RunStage? Stage { get; init; }

        /// <summary>
        /// The step's own agent, or null for the run's default. Null in every row written before a
        /// step could name one; no database upgrade is needed, because the step list is one JSON
        /// column and a list grows a field.
        /// </summary>
        public string? Agent { get; init; }

        /// <summary>The step's own model, or null for the configured one.</summary>
        public string? Model { get; init; }

        /// <summary>
        /// A Review's bound on its loop, or null — in every row written before the loop existed, by
        /// the same no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public int? MaxFixes { get; init; }

        public RunStepState State { get; init; } = RunStepState.Waiting;

        public DateTimeOffset? StartedAt { get; init; }

        public DateTimeOffset? FinishedAt { get; init; }

        public string? Detail { get; init; }

        public string? Commit { get; init; }

        public string? SessionId { get; init; }

        /// <summary>
        /// What the agent ran with, or null in every row written before it was recorded — the same
        /// no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public StepRanWith? RanWith { get; init; }

        /// <summary>
        /// A Decide step's accepted-open-findings flag, or false in every row written before a pause
        /// could accept, by the same no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public bool AcceptedOpenFindings { get; init; }
    }

    /// <summary>
    /// The plain strings and numbers one row of the <c>Runs</c> table holds, and the one place a
    /// <see cref="Run"/> is converted to and from them.
    /// </summary>
    private sealed class RunRow
    {
        public required string Id { get; init; }

        public required string Repository { get; init; }

        public string Agent { get; init; } = "claude";

        public int? CardNumber { get; init; }

        public required string CardTitle { get; init; }

        public string? CardUrl { get; init; }

        public string? ItemId { get; init; }

        /// <summary>UTC, formatted with the round-trip ("O") format.</summary>
        public required string StartedAt { get; init; }

        public string? Branch { get; init; }

        public string? Directory { get; init; }

        public string? BaseBranch { get; init; }

        public string? BaseCommit { get; init; }

        public int? PullRequestNumber { get; init; }

        public string? PullRequestUrl { get; init; }

        /// <summary>The step list, serialised with the same options the web endpoints use.</summary>
        public required string Steps { get; init; }

        public static RunRow From(Run run) => new()
        {
            Id = run.Id,
            Repository = run.Repository,
            Agent = run.Agent,
            CardNumber = run.CardNumber,
            CardTitle = run.CardTitle,
            CardUrl = run.CardUrl,
            ItemId = run.ItemId,
            StartedAt = run.StartedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            Branch = run.Branch,
            Directory = run.Directory,
            BaseBranch = run.BaseBranch,
            BaseCommit = run.BaseCommit,
            PullRequestNumber = run.PullRequestNumber,
            PullRequestUrl = run.PullRequestUrl,
            Steps = JsonSerializer.Serialize(run.Steps, JsonOptions),
        };

        public Run ToRun(IReadOnlyList<RunStep> steps) => new()
        {
            Id = Id,
            Repository = Repository,
            Agent = Agent,
            CardNumber = CardNumber,
            CardTitle = CardTitle,
            CardUrl = CardUrl,
            ItemId = ItemId,
            StartedAt = DateTimeOffset.Parse(StartedAt, CultureInfo.InvariantCulture),
            Steps = steps,
            Branch = Branch,
            Directory = Directory,
            BaseBranch = BaseBranch,
            BaseCommit = BaseCommit,
            PullRequestNumber = PullRequestNumber,
            PullRequestUrl = PullRequestUrl,
        };
    }
}
