using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Dapper;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepMoves;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.Storage;

/// <summary>
/// The runs database is a file this version will not open. Its message is a sentence for the
/// person, and its fields say which refusal it is, so a start can act on a layout mismatch while
/// printing the rest as they stand.
/// </summary>
public sealed class RunsDatabaseRefusedException(
    string message,
    RunsDatabaseProblem problem,
    string databasePath,
    long version) : Exception(message)
{
    /// <summary>Which refusal this is, so a caller can tell a wipeable mismatch from a foreign file.</summary>
    public RunsDatabaseProblem Problem { get; } = problem;

    /// <summary>The database file that was refused, as the store resolved it.</summary>
    public string DatabasePath { get; } = databasePath;

    /// <summary>The layout version the file carries.</summary>
    public long Version { get; } = version;
}

/// <summary>
/// The durable half of <see cref="IRunStore"/>: a SQLite file instead of a dictionary.
/// </summary>
/// <remarks>
/// See <c>docs/RUN_STORE_DESIGN.md</c> sections 4, 5, 6, 10 and 11, which this class is those
/// sections turned into code. No in-memory mirror: every read opens its own connection and goes
/// to the file, because a cache in front of a database is a second copy of the same field.
/// </remarks>
public sealed class SqliteRunStore : IRunStore, IStepCosts, IJudgeSessions
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Writing is <see cref="JsonOptions"/>; only reading asks a step for its identity and stage.</summary>
    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { RequireStepIdentityAndStage },
        },
    };

    private static readonly string IdentityName = JsonNamingPolicy.CamelCase.ConvertName(nameof(RunStep.Id));

    private static readonly string StageName = JsonNamingPolicy.CamelCase.ConvertName(nameof(RunStep.Stage));

    private static void RequireStepIdentityAndStage(JsonTypeInfo typeInfo)
    {
        // A concern has an identity of its own; only a step's absence makes a row damaged.
        if (typeInfo.Type != typeof(RunStep))
        {
            return;
        }

        foreach (var property in typeInfo.Properties)
        {
            if (property.Name == IdentityName || property.Name == StageName)
            {
                property.IsRequired = true;
            }
        }
    }

    /// <summary>The layout this code reads and writes: <c>RUN_STORE_DESIGN.md</c> §11, §14 and §29.</summary>
    private const long Version = RunsDatabaseLayout.Version;

    /// <summary>Prepare is always the first step, and a new run's first move is its start.</summary>
    private const int PreparePosition = 0;

    /// <summary>The StepCosts table the fresh start makes (§14).</summary>
    private const string StepCostsTable =
        """
        CREATE TABLE StepCosts (
            RunId               TEXT    NOT NULL COLLATE NOCASE,
            Number              INTEGER NOT NULL,
            PositionWhenWritten INTEGER NOT NULL,
            StepId              INTEGER NOT NULL,
            Attempt             INTEGER NOT NULL,
            Kind                TEXT    NOT NULL,
            Name                TEXT    NOT NULL,
            Origin              TEXT    NOT NULL,
            Round               INTEGER,
            Agent               TEXT    NOT NULL,
            Program             TEXT    NOT NULL,
            Model               TEXT,
            Effort              TEXT,
            Outcome             TEXT    NOT NULL,
            FinishedAt          TEXT    NOT NULL,
            DurationMs          INTEGER NOT NULL,
            ModelMs             INTEGER,
            Turns               INTEGER NOT NULL,
            SizeInDollars       REAL,
            InputTokens         INTEGER,
            OutputTokens        INTEGER,
            CacheReadTokens     INTEGER,
            CacheWriteTokens    INTEGER,
            ReasoningTokens     INTEGER,
            PRIMARY KEY (RunId, Number)
        );
        """;

    /// <summary>The JudgeSessions table the fresh start makes (§19).</summary>
    private const string JudgeSessionsTable =
        """
        CREATE TABLE JudgeSessions (
            RunId               TEXT    NOT NULL COLLATE NOCASE,
            Number              INTEGER NOT NULL,
            Moment              TEXT    NOT NULL,
            Loop                TEXT,
            Round               INTEGER,
            StepId              INTEGER NOT NULL,
            StepAttempt         INTEGER NOT NULL,
            StartedAt           TEXT    NOT NULL,
            FinishedAt          TEXT,
            Agent               TEXT    NOT NULL,
            Model               TEXT,
            Effort              TEXT,
            Outcome             TEXT,
            Situations          TEXT    NOT NULL,
            FilesLeft           TEXT    NOT NULL,
            FilesPutBack        TEXT    NOT NULL,
            Summary             TEXT,
            Turns               INTEGER,
            DurationMs          INTEGER,
            ModelMs             INTEGER,
            SizeInDollars       REAL,
            InputTokens         INTEGER,
            OutputTokens        INTEGER,
            CacheReadTokens     INTEGER,
            CacheWriteTokens    INTEGER,
            ReasoningTokens     INTEGER,
            PRIMARY KEY (RunId, Number)
        );
        """;

    private readonly string _connectionString;
    private readonly ILogger<SqliteRunStore> _logger;
    private readonly TimeProvider _time;

    public SqliteRunStore(string databasePath, ILogger<SqliteRunStore> logger, TimeProvider time)
    {
        _logger = logger;
        _time = time;

        var fullPath = Path.GetFullPath(databasePath);
        var folder = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        _connectionString = new SqliteConnectionStringBuilder { DataSource = fullPath }.ToString();

        using var connection = OpenConnection();

        var version = connection.ExecuteScalar<long>("PRAGMA user_version");

        // The version is not enough on its own: another program keeps its own number in the same
        // place, so the tables are read too, at every version.
        var tables = connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table'").ToList();

        var holdsTables = tables.Count > 0;

        var holdsRunsTable = tables.Contains("Runs", StringComparer.OrdinalIgnoreCase)
            && RunsDatabaseLayout.LooksLikeRunsTable(
                connection.Query<string>("SELECT name FROM pragma_table_info('Runs')"));

        // A file at any version but this one is one this code cannot read: the new words are not the
        // old ones, and an old Resume row must never be read as un-pausing a run. Rather than map
        // them, the person starts again and loses only working memory. A restored dump carries
        // tables and no version, and another program's file carries a version and no Runs table;
        // neither is this tool's, and both are left alone.
        switch (RunsDatabaseLayout.Classify(version, holdsTables, holdsRunsTable))
        {
            case RunsDatabaseProblem.Newer:
                throw new RunsDatabaseRefusedException(
                    $"The runs database at '{fullPath}' was written by a newer version of this tool. " +
                    "Wiping it would lose a newer checkout's working memory — runs a newer copy of the " +
                    "tool is ahead on — and remove each run's working copy.",
                    RunsDatabaseProblem.Newer, fullPath, version);

            case RunsDatabaseProblem.Older:
                throw new RunsDatabaseRefusedException(
                    $"The runs database at '{fullPath}' was written by an older version of this tool " +
                    "and cannot be read here. Wiping it loses only this checkout's working memory and " +
                    "removes each run's working copy: whatever was pushed stays on GitHub, and commits that " +
                    "were never pushed stay on the run's branch in the shared clone, but changes that " +
                    "were never committed, and files git is told to ignore, are lost with the copy.",
                    RunsDatabaseProblem.Older, fullPath, version);

            case RunsDatabaseProblem.ForeignTables:
                throw new RunsDatabaseRefusedException(
                    $"The runs database at '{fullPath}' was not made by this tool (it holds tables but no " +
                    "layout version, or a layout version but no Runs table), so it is left alone. Delete " +
                    "it by hand, along with its runs.db-wal and runs.db-shm files, and start the tool again.",
                    RunsDatabaseProblem.ForeignTables, fullPath, version);
        }

        if (version == 0)
        {
            StartAfresh(connection);
        }

        connection.Execute("PRAGMA journal_mode = 'WAL';");
    }

    public void Record(StepCost cost)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        InsertCost(connection, transaction, cost);

        transaction.Commit();
    }

    public RunSpend SpentBy(string runId)
    {
        using var connection = OpenConnection();

        var rows = connection.Query<StepCostRow>(
            "SELECT * FROM StepCosts WHERE RunId = @RunId ORDER BY Number",
            new { RunId = runId });

        return RunSpend.Of(rows.Select(row => row.ToCost()));
    }

    /// <summary>Writes one cost row inside the caller's transaction (§14).</summary>
    private static void InsertCost(SqliteConnection connection, SqliteTransaction transaction, StepCost cost) =>
        connection.Execute(
            """
            INSERT INTO StepCosts
                (RunId, Number, PositionWhenWritten, StepId, Attempt, Kind, Name, Origin, Round, Agent, Program, Model,
                 Effort, Outcome, FinishedAt, DurationMs, ModelMs, Turns, SizeInDollars,
                 InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens, ReasoningTokens)
            VALUES
                (@RunId,
                 (SELECT COALESCE(MAX(Number), 0) + 1 FROM StepCosts WHERE RunId = @RunId),
                 @PositionWhenWritten, @StepId, @Attempt, @Kind, @Name, @Origin, @Round, @Agent, @Program, @Model,
                 @Effort, @Outcome, @FinishedAt, @DurationMs, @ModelMs, @Turns, @SizeInDollars,
                 @InputTokens, @OutputTokens, @CacheReadTokens, @CacheWriteTokens, @ReasoningTokens)
            """,
            new
            {
                RunId = cost.RunId,
                cost.PositionWhenWritten,
                cost.StepId,
                cost.Attempt,
                Kind = cost.Kind.ToString(),
                cost.Name,
                Origin = cost.Origin.ToString(),
                cost.Round,
                cost.Agent,
                cost.Program,
                cost.Model,
                cost.Effort,
                Outcome = cost.Outcome.ToString(),
                FinishedAt = cost.FinishedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                DurationMs = (long)cost.Duration.TotalMilliseconds,
                ModelMs = cost.Usage?.ModelTime is { } modelTime ? (long)modelTime.TotalMilliseconds : (long?)null,
                cost.Turns,
                // The driver binds a decimal as text, which sums and sorts wrongly.
                SizeInDollars = (double?)cost.SizeInDollars,
                InputTokens = cost.Usage?.InputTokens,
                OutputTokens = cost.Usage?.OutputTokens,
                CacheReadTokens = cost.Usage?.CacheReadTokens,
                CacheWriteTokens = cost.Usage?.CacheWriteTokens,
                ReasoningTokens = cost.Usage?.ReasoningTokens,
            },
            transaction);

    public int Begin(JudgeSessionStart start)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        var number = connection.ExecuteScalar<int>(
            "SELECT COALESCE(MAX(Number), 0) + 1 FROM JudgeSessions WHERE RunId = @RunId",
            new { start.RunId },
            transaction);

        connection.Execute(
            """
            INSERT INTO JudgeSessions
                (RunId, Number, Moment, Loop, Round, StepId, StepAttempt, StartedAt, FinishedAt, Agent, Model, Effort,
                 Outcome, Situations, FilesLeft, FilesPutBack)
            VALUES
                (@RunId, @Number, @Moment, @Loop, @Round, @StepId, @StepAttempt, @StartedAt, NULL, @Agent, @Model, @Effort,
                 NULL, '[]', '[]', '[]')
            """,
            new
            {
                start.RunId,
                Number = number,
                Moment = start.Moment.ToString(),
                Loop = start.Loop?.ToString(),
                start.Round,
                start.StepId,
                StepAttempt = start.StepAttempt,
                StartedAt = start.StartedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                start.Agent,
                start.Model,
                start.Effort,
            },
            transaction);

        transaction.Commit();

        return number;
    }

    public void Complete(string runId, int number, JudgeSessionEnd end)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        connection.Execute(
            """
            UPDATE JudgeSessions SET
                FinishedAt = @FinishedAt,
                Outcome = @Outcome,
                Situations = @Situations,
                FilesLeft = @FilesLeft,
                FilesPutBack = @FilesPutBack,
                Summary = @Summary,
                Turns = @Turns,
                DurationMs = @DurationMs,
                ModelMs = @ModelMs,
                SizeInDollars = @SizeInDollars,
                InputTokens = @InputTokens,
                OutputTokens = @OutputTokens,
                CacheReadTokens = @CacheReadTokens,
                CacheWriteTokens = @CacheWriteTokens,
                ReasoningTokens = @ReasoningTokens
            WHERE RunId = @RunId AND Number = @Number
            """,
            new
            {
                RunId = runId,
                Number = number,
                FinishedAt = end.FinishedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                Outcome = end.Outcome.ToString(),
                Situations = JsonSerializer.Serialize(end.Situations, JsonOptions),
                FilesLeft = JsonSerializer.Serialize(end.FilesLeft, JsonOptions),
                FilesPutBack = JsonSerializer.Serialize(end.FilesPutBack, JsonOptions),
                end.Summary,
                end.Turns,
                end.DurationMs,
                ModelMs = end.Usage?.ModelTime is { } modelTime ? (long)modelTime.TotalMilliseconds : (long?)null,
                SizeInDollars = (double?)end.SizeInDollars,
                InputTokens = end.Usage?.InputTokens,
                OutputTokens = end.Usage?.OutputTokens,
                CacheReadTokens = end.Usage?.CacheReadTokens,
                CacheWriteTokens = end.Usage?.CacheWriteTokens,
                ReasoningTokens = end.Usage?.ReasoningTokens,
            },
            transaction);

        transaction.Commit();
    }

    public bool Has(string runId, JudgeMoment moment, int stepId, int attempt)
    {
        using var connection = OpenConnection();

        return connection.ExecuteScalar<long>(
            """
            SELECT COUNT(*) FROM JudgeSessions
            WHERE RunId = @RunId AND Moment = @Moment AND StepId = @StepId AND StepAttempt = @Attempt
            """,
            new { RunId = runId, Moment = moment.ToString(), StepId = stepId, Attempt = attempt }) > 0;
    }

    public IReadOnlyList<JudgeSession> Of(string runId)
    {
        using var connection = OpenConnection();

        var rows = connection.Query<JudgeSessionRow>(
            "SELECT * FROM JudgeSessions WHERE RunId = @RunId ORDER BY Number",
            new { RunId = runId });

        return rows.Select(row => row.ToSession()).ToList();
    }

    public void DropUnfinished()
    {
        using var connection = OpenConnection();

        connection.Execute(
            "UPDATE JudgeSessions SET Outcome = @Outcome WHERE Outcome IS NULL",
            new { Outcome = JudgeSessionOutcome.Dropped.ToString() });
    }

    public Run Add(Run run, bool start = true)
    {
        if (run.Steps.Count == 0)
        {
            throw new ArgumentException("A run needs at least one step.", nameof(run));
        }

        // Every state a step reaches is reached by a recorded move, so a run arrives with none made.
        if (run.Steps.FirstOrDefault(step => step.State != RunStepState.Waiting) is { } moved)
        {
            throw new ArgumentException(
                $"A new run's steps must all be waiting, and its {moved.Name} step is {moved.State}.",
                nameof(run));
        }

        // A queued run starts later by the same move, so the same runs are refused either way.
        if (StepMoveTable.To(run.Steps[PreparePosition], StepEvent.Start) is null)
        {
            throw new ArgumentException(
                $"A run's first step must be one the tool or an agent runs, and {run.Steps[PreparePosition].Name} is not.",
                nameof(run));
        }

        if (NewRunIdentityProblem(run) is { } identity)
        {
            throw new ArgumentException(identity, nameof(run));
        }

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        connection.Execute(
            """
            INSERT INTO Runs
                (Id, Repository, Agent, Level, Judge, Picks, CardNumber, CardTitle, CardUrl, ItemId, StartedFromStatus, StartedAt,
                 Branch, Directory, BaseBranch, BaseCommit, PullRequestNumber, PullRequestUrl, ReviewComment, Steps, NextStepId,
                 DroppedSteps)
            VALUES
                (@Id, @Repository, @Agent, @Level, @Judge, @Picks, @CardNumber, @CardTitle, @CardUrl, @ItemId, @StartedFromStatus, @StartedAt,
                 @Branch, @Directory, @BaseBranch, @BaseCommit, @PullRequestNumber, @PullRequestUrl, @ReviewComment, @Steps, @NextStepId,
                 @DroppedSteps)
            """,
            RunRow.From(run),
            transaction);

        // Unless told not to, saved with its first step already running, so a run is never briefly
        // shown as idle between being created and its prepare step being picked up (ADR-009 §4).
        // Prepare has no starting point: there is no working copy yet.
        var stored = start
            ? MoveWithin(connection, transaction, run, PreparePosition, StepEvent.Start, null, null, null, _time.GetUtcNow())
            : run;

        transaction.Commit();

        return stored;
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

    public IReadOnlyList<string> Directories()
    {
        using var connection = OpenConnection();

        return [.. connection.Query<string>(
            "SELECT Directory FROM Runs WHERE Directory IS NOT NULL AND Directory <> ''")];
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

        // A throw leaves the transaction uncommitted, and disposing it rolls it back.
        if (!SameStates(current, next))
        {
            throw new InvalidOperationException("A step's state changes only through Move.");
        }

        if (!SameStartedSteps(current, next))
        {
            throw new InvalidOperationException(
                "A started step's attempt, starting point and times change only through Move.");
        }

        if (!StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(current, next))
        {
            throw new InvalidOperationException(
                "Steps are added or dropped only directly after the step that just finished, or after a waiting pause outside a loop.");
        }

        // An update moves no step, so it may only redraw the list between steps: nothing running,
        // and the next step not yet begun. A step that just ended writes its loop's steps itself.
        if (StepListChanged(current, next) && !BetweenSteps(current))
        {
            throw new InvalidOperationException(
                "Steps are added or dropped only directly after the step that just finished, "
                + "before the next one starts.");
        }

        if (!DropsOnlyWaitingLoopSteps(current, next))
        {
            throw new InvalidOperationException(
                "Only a waiting step of a loop is dropped, never a step from the person's list or Land.");
        }

        if (IdentityProblem(current, next) is { } identity)
        {
            throw new InvalidOperationException(identity);
        }

        WriteRow(connection, transaction, next);

        transaction.Commit();

        return next;
    }

    public MoveResult Move(
        string id,
        int position,
        StepEvent @event,
        string? detail = null,
        string? startCommit = null,
        Func<Run, Run>? otherChanges = null)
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

            return new MoveResult.NoSuchRun();
        }

        if (position < 0 || position >= current.Steps.Count)
        {
            transaction.Rollback();

            return new MoveResult.Refused(
                current, null, $"The run has {current.Steps.Count} steps, and none at position {position}.");
        }

        var step = current.Steps[position];

        if (StepMoveTable.To(step, @event) is null)
        {
            transaction.Rollback();

            return new MoveResult.Refused(
                current, step.State, $"The {step.Name} step is {step.State}, and {@event} is not a move it can make from there.");
        }

        // The table sees one step; the order is the run's (STEP_MOVES_SPEC.md §2). The second
        // Review of a pair is the one exception, because it starts with its partner.
        if (Begins(@event)
            && FirstUndoneBefore(current.Steps, position) is { } before
            && !ReviewPair.SecondMayStartWhileBeforeRuns(current, position))
        {
            transaction.Rollback();

            return new MoveResult.Refused(
                current,
                step.State,
                $"The {step.Name} step cannot begin while the {current.Steps[before].Name} step before it is {current.Steps[before].State}.");
        }

        // An exception from otherChanges leaves the transaction uncommitted, and disposing it rolls
        // it back, so nothing is written.
        var moved = MoveWithin(
            connection, transaction, current, position, @event, detail, startCommit, otherChanges, _time.GetUtcNow());

        transaction.Commit();

        return new MoveResult.Moved(moved);
    }

    public MoveResult MoveAll(
        string id,
        IReadOnlyList<StepMoveWrite> moves,
        Func<Run, Run>? otherChanges = null,
        IReadOnlyList<StepCost>? costs = null)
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

            return new MoveResult.NoSuchRun();
        }

        var moved = current;
        var written = new List<(int Position, int StepId, RunStepState From, StepEvent Event, RunStepState To)>();

        for (var index = 0; index < moves.Count; index++)
        {
            var write = moves[index];

            if (write.Position < 0 || write.Position >= moved.Steps.Count)
            {
                transaction.Rollback();

                return new MoveResult.Refused(
                    current, null, $"The run has {current.Steps.Count} steps, and none at position {write.Position}.");
            }

            var step = moved.Steps[write.Position];

            if (StepMoveTable.To(step, write.Event) is null)
            {
                transaction.Rollback();

                return new MoveResult.Refused(
                    current,
                    step.State,
                    $"The {step.Name} step is {step.State}, and {write.Event} is not a move it can make from there.");
            }

            if (Begins(write.Event)
                && FirstUndoneBefore(moved.Steps, write.Position) is { } before
                && !ReviewPair.SecondMayStartWhileBeforeRuns(moved, write.Position))
            {
                transaction.Rollback();

                return new MoveResult.Refused(
                    current,
                    step.State,
                    $"The {step.Name} step cannot begin while the {moved.Steps[before].Name} step before it is {moved.Steps[before].State}.");
            }

            var to = StepMoveTable.To(step, write.Event)!.Value;

            written.Add((write.Position, step.Id, step.State, write.Event, to));

            moved = MoveWithin(
                connection,
                transaction,
                moved,
                write.Position,
                write.Event,
                write.Detail,
                write.StartCommit,
                index == moves.Count - 1 ? otherChanges : null,
                _time.GetUtcNow(),
                writeMove: false);
        }

        // Every row is written after the whole run is known, so a pair's earlier ending records the
        // commit that ending made even though its loop's change rides the later move.
        foreach (var (position, stepId, from, @event, to) in written)
        {
            var step = moved.Steps[position];

            InsertMoveRow(
                connection,
                transaction,
                moved.Id,
                position,
                stepId,
                from,
                @event,
                to,
                to == RunStepState.Running ? step.StartCommit : step.Commit,
                _time.GetUtcNow());
        }

        if (costs is not null)
        {
            foreach (var cost in costs)
            {
                InsertCost(connection, transaction, cost);
            }
        }

        transaction.Commit();

        return new MoveResult.Moved(moved);
    }

    public IReadOnlyList<StepMove> Moves(string id)
    {
        using var connection = OpenConnection();

        var rows = connection.Query<StepMoveRow>(
            "SELECT * FROM StepMoves WHERE RunId = @Id ORDER BY Number",
            new { Id = id });

        var moves = new List<StepMove>();

        foreach (var row in rows)
        {
            // Skipped and logged, never fatal, as an unreadable run is (RUN_STORE_DESIGN.md §5).
            if (row.ToMove() is { } move)
            {
                moves.Add(move);
            }
            else
            {
                _logger.LogWarning(
                    "Run {RunId}'s move {Number} could not be read and was skipped", row.RunId, row.Number);
            }
        }

        return moves;
    }

    public bool Remove(string id)
    {
        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        // The run's row goes first: the database refuses to delete a live run's history (§17).
        var affected = connection.Execute("DELETE FROM Runs WHERE Id = @Id", new { Id = id }, transaction);

        connection.Execute("DELETE FROM StepMoves WHERE RunId = @Id", new { Id = id }, transaction);
        connection.Execute("DELETE FROM StepCosts WHERE RunId = @Id", new { Id = id }, transaction);
        connection.Execute("DELETE FROM JudgeSessions WHERE RunId = @Id", new { Id = id }, transaction);

        transaction.Commit();

        return affected > 0;
    }

    /// <summary>
    /// Makes version 12's four tables, and the triggers that keep their history as written, in one
    /// transaction, for a brand-new file (<c>RUN_STORE_DESIGN.md</c> §11, §14, §17, §19 and §21, ADR-009 §8).
    /// </summary>
    /// <remarks>
    /// Reached only for an empty file at version 0. A file at any other version is refused before
    /// this, so the renamed and retired words never meet a row written with the old ones.
    /// </remarks>
    private void StartAfresh(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction(deferred: false);

        connection.Execute(
            """
            CREATE TABLE Runs (
                Id                TEXT    NOT NULL PRIMARY KEY COLLATE NOCASE,
                Repository        TEXT    NOT NULL,
                Agent             TEXT    NOT NULL,
                Level             TEXT,
                Judge             TEXT,
                Picks             TEXT,
                CardNumber        INTEGER,
                CardTitle         TEXT    NOT NULL,
                CardUrl           TEXT,
                ItemId            TEXT,
                StartedFromStatus TEXT,
                StartedAt         TEXT    NOT NULL,
                Branch            TEXT,
                Directory         TEXT,
                BaseBranch        TEXT,
                BaseCommit        TEXT,
                PullRequestNumber INTEGER,
                PullRequestUrl    TEXT,
                ReviewComment     TEXT,
                Steps             TEXT    NOT NULL,
                NextStepId        INTEGER NOT NULL,
                DroppedSteps      TEXT    NOT NULL
            );

            CREATE TABLE StepMoves (
                RunId               TEXT    NOT NULL COLLATE NOCASE,
                Number              INTEGER NOT NULL,
                PositionWhenWritten INTEGER NOT NULL,
                StepId              INTEGER NOT NULL,
                FromState           TEXT    NOT NULL,
                Event               TEXT    NOT NULL,
                ToState             TEXT    NOT NULL,
                MovedAt             TEXT    NOT NULL,
                BranchCommit        TEXT,
                PRIMARY KEY (RunId, Number)
            );
            """,
            transaction: transaction);

        connection.Execute(StepCostsTable, transaction: transaction);
        connection.Execute(JudgeSessionsTable, transaction: transaction);

        // A run's history is written once (#373; RUN_STORE_DESIGN.md §17).
        connection.Execute(
            """
            CREATE TRIGGER StepMovesAreNeverChanged BEFORE UPDATE ON StepMoves
            BEGIN
                SELECT RAISE(ABORT, 'A step move is written once and never changed.');
            END;

            CREATE TRIGGER StepMovesStayWhileTheirRunDoes BEFORE DELETE ON StepMoves
            WHEN EXISTS (SELECT 1 FROM Runs WHERE Id = OLD.RunId)
            BEGIN
                SELECT RAISE(ABORT, 'A step move is deleted only with its run.');
            END;

            CREATE TRIGGER StepCostsAreNeverChanged BEFORE UPDATE ON StepCosts
            BEGIN
                SELECT RAISE(ABORT, 'A step cost is written once and never changed.');
            END;

            CREATE TRIGGER StepCostsStayWhileTheirRunDoes BEFORE DELETE ON StepCosts
            WHEN EXISTS (SELECT 1 FROM Runs WHERE Id = OLD.RunId)
            BEGIN
                SELECT RAISE(ABORT, 'A step cost is deleted only with its run.');
            END;

            CREATE TRIGGER JudgeSessionsAreCompletedOnce BEFORE UPDATE ON JudgeSessions
            WHEN OLD.Outcome IS NOT NULL
            BEGIN
                SELECT RAISE(ABORT, 'A judge session is completed once and never changed.');
            END;

            CREATE TRIGGER JudgeSessionsStayWhileTheirRunDoes BEFORE DELETE ON JudgeSessions
            WHEN EXISTS (SELECT 1 FROM Runs WHERE Id = OLD.RunId)
            BEGIN
                SELECT RAISE(ABORT, 'A judge session is deleted only with its run.');
            END;
            """,
            transaction: transaction);

        connection.Execute($"PRAGMA user_version = {Version};", transaction: transaction);

        transaction.Commit();

        _logger.LogInformation("The runs database was started afresh at version {Version}", Version);
    }

    /// <summary>
    /// Whether an event begins a step, or ends it in success, which a step may do only once every
    /// step before it is done.
    /// </summary>
    private static bool Begins(StepEvent @event) =>
        @event is StepEvent.Start or StepEvent.Retry or StepEvent.Answer or StepEvent.ContinueWithFeedback
            or StepEvent.ContinueWithoutResolution;

    /// <summary>Whether a step is not yet done: neither succeeded nor asked for its fix.</summary>
    private static bool Undone(RunStep step) =>
        step.State is not (RunStepState.Succeeded or RunStepState.FixRequested);

    /// <summary>The first position before <paramref name="position"/> whose step is not done.</summary>
    private static int? FirstUndoneBefore(IReadOnlyList<RunStep> steps, int position)
    {
        for (var at = 0; at < position; at++)
        {
            if (Undone(steps[at]))
            {
                return at;
            }
        }

        return null;
    }

    /// <summary>
    /// Makes one move the table has already allowed: writes the run's row and appends the move, inside
    /// the caller's transaction.
    /// </summary>
    /// <returns>The run as written.</returns>
    /// <exception cref="InvalidOperationException"><paramref name="otherChanges"/> changed a step's state.</exception>
    private static Run MoveWithin(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Run current,
        int position,
        StepEvent @event,
        string? detail,
        string? startCommit,
        Func<Run, Run>? otherChanges,
        DateTimeOffset now,
        bool writeMove = true)
    {
        var from = current.Steps[position];
        var to = StepMoveTable.To(from, @event)
            ?? throw new InvalidOperationException($"The table does not allow {from.State} {@event}.");

        var moved = current.WithStep(position, step => MovedStep(step, @event, to, detail, startCommit, now));
        var next = otherChanges is null ? moved : otherChanges(moved);

        if (!SameStates(moved, next))
        {
            throw new InvalidOperationException("A move's other changes may not change any step's state.");
        }

        // A move's other changes are the moved step's own loop, which adds and drops only directly
        // after it (ADR-008 §2). The walk goes by position, so nothing in front of the moved step
        // may move, even when a move back to waiting leaves an earlier step the last that left waiting.
        if (!StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(moved, next)
            || FirstShapeDifference(moved.Steps, next.Steps) <= position)
        {
            throw new InvalidOperationException(
                "A move's other changes may add or drop steps only directly after the moved step.");
        }

        // An answer drops only the loop it ends, as RunEdits.RemovingLoopStepsAfter does: its own,
        // or the one a judge's decision names in EndedLoop.
        var dropLoop = next.Steps[position].EndedLoop ?? moved.Steps[position].Origin;

        if (!DropsOnlyWaitingLoopSteps(moved, next)
            || DroppedAfter(moved, next, LastLeftWaiting(moved)).Any(
                dropped => dropped.Origin != dropLoop))
        {
            throw new InvalidOperationException(
                "A move's other changes may drop only waiting steps of the moved step's own loop, "
                + "or the loop a judge's decision ends, never a step from the person's list or Land.");
        }

        if (IdentityProblem(moved, next) is { } identity)
        {
            throw new InvalidOperationException(identity);
        }

        WriteRow(connection, transaction, next);

        if (writeMove)
        {
            InsertMoveRow(
                connection,
                transaction,
                next.Id,
                position,
                from.Id,
                from.State,
                @event,
                to,
                to == RunStepState.Running ? next.Steps[position].StartCommit : next.Steps[position].Commit,
                now);
        }

        return next;
    }

    /// <summary>Appends one move row, inside the caller's transaction (RUN_STORE_DESIGN.md §5).</summary>
    private static void InsertMoveRow(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string runId,
        int position,
        int stepId,
        RunStepState from,
        StepEvent @event,
        RunStepState to,
        string? branchCommit,
        DateTimeOffset now) =>
        connection.Execute(
            """
            INSERT INTO StepMoves
                (RunId, Number, PositionWhenWritten, StepId, FromState, Event, ToState, MovedAt, BranchCommit)
            VALUES (
                @RunId,
                (SELECT COALESCE(MAX(Number), 0) + 1 FROM StepMoves WHERE RunId = @RunId),
                @PositionWhenWritten, @StepId, @FromState, @Event, @ToState, @MovedAt, @BranchCommit)
            """,
            new
            {
                RunId = runId,
                PositionWhenWritten = position,
                StepId = stepId,
                FromState = from.ToString(),
                Event = @event.ToString(),
                ToState = to.ToString(),
                MovedAt = now.ToString("O", CultureInfo.InvariantCulture),

                // Where the branch stood: the starting point on a start, and otherwise the commit this
                // attempt ended on, which a retry clears so an earlier attempt's is never carried.
                BranchCommit = branchCommit,
            },
            transaction);

    /// <summary>Writes a run's row, inside the caller's transaction. Its moves are not touched.</summary>
    private static void WriteRow(SqliteConnection connection, SqliteTransaction transaction, Run run) =>
        connection.Execute(
            """
            UPDATE Runs SET
                Repository = @Repository,
                Agent = @Agent,
                Level = @Level,
                Judge = @Judge,
                Picks = @Picks,
                CardNumber = @CardNumber,
                CardTitle = @CardTitle,
                CardUrl = @CardUrl,
                ItemId = @ItemId,
                StartedFromStatus = @StartedFromStatus,
                StartedAt = @StartedAt,
                Branch = @Branch,
                Directory = @Directory,
                BaseBranch = @BaseBranch,
                BaseCommit = @BaseCommit,
                PullRequestNumber = @PullRequestNumber,
                PullRequestUrl = @PullRequestUrl,
                ReviewComment = @ReviewComment,
                Steps = @Steps,
                NextStepId = @NextStepId,
                DroppedSteps = @DroppedSteps
            WHERE Id = @Id
            """,
            RunRow.From(run),
            transaction);

    /// <summary>A step with a move's own fields applied (<c>RUN_STORE_DESIGN.md</c> §11).</summary>
    private static RunStep MovedStep(
        RunStep step, StepEvent @event, RunStepState to, string? detail, string? startCommit, DateTimeOffset now)
    {
        return @event switch
        {
            StepEvent.Start => step with { State = to, StartedAt = now, StartCommit = startCommit },

            // A step's fields are its current attempt's, so a retry clears what the ended one left.
            // A person's step goes back to waiting already reached, so it can be answered again.
            // A tool's or an agent's step sent back to waiting starts afresh, so its start time is
            // cleared with its starting point: it reads as never started however often it is
            // retried, even a Land that had started (#270).
            StepEvent.Retry => step with
            {
                State = to,
                Attempt = step.Attempt + 1,
                StartedAt = to == RunStepState.Waiting && step.Performer != RunPerformer.Person ? null : now,
                StartCommit = to == RunStepState.Running ? startCommit : null,
                FinishedAt = null,
                Detail = to == RunStepState.Waiting && step.Performer == RunPerformer.Person
                    ? step.AskedWhenCancelled
                    : null,
                AskedWhenCancelled = null,
                Commit = null,
                SessionId = null,
                RanWith = null,
                CheckVerdict = null,
                ReviewVerdict = null,
                Flag = null,
                EndedAtNitCutoff = false,
                Findings = null,
                FilesCommittedApart = Array.Empty<string>(),
            },

            // Pausing rests the run and resuming rouses it: neither ends the step, so its times and
            // its reached state are kept and only the state moves.
            StepEvent.Pause or StepEvent.Resume => step with { State = to },

            // The cancel's sentence replaces what a person's step was asking, so that is kept for a
            // retry to put back.
            StepEvent.Cancel when step.Performer == RunPerformer.Person => step with
            {
                State = to,
                FinishedAt = now,
                Detail = detail ?? step.Detail,
                AskedWhenCancelled = step.Detail,
            },

            _ => step with { State = to, FinishedAt = now, Detail = detail ?? step.Detail },
        };
    }

    /// <summary>
    /// Whether every position that has left waiting is still the same position, in the same state.
    /// </summary>
    /// <remarks>
    /// So a loop may add or drop its waiting steps, and a person's step may be marked reached, while
    /// no state moves (ADR-009 §1).
    /// </remarks>
    internal static bool SameStates(Run before, Run after)
    {
        var anchor = LastLeftWaiting(before);

        if (LastLeftWaiting(after) != anchor)
        {
            return false;
        }

        for (var position = 0; position <= anchor; position++)
        {
            if (before.Steps[position].State != after.Steps[position].State)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether every step added or dropped sits in one run directly after the last step that has
    /// left waiting, which is the only place a loop may add or drop its steps (ADR-009 §1; #269).
    /// </summary>
    /// <remarks>
    /// The lists must first differ there, and the change must not keep a waiting step while adding
    /// on both sides of it: <c>[X, Land]</c> to <c>[N, X, M, Land]</c> first differs in the right
    /// place, yet puts <c>M</c> deeper in the tail. Read from the end, such a change drops <c>X</c>
    /// and adds it back, so a step both dropped and added is the sign.
    /// </remarks>
    internal static bool StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(Run before, Run after)
    {
        if (FirstShapeDifference(before.Steps, after.Steps) is not { } changed)
        {
            return true;
        }

        var anchor = changed - 1;
        var lastFinished = LastLeftWaiting(before);

        if (anchor < lastFinished)
        {
            return false;
        }

        // An anchor past the last finished step must itself be a pause outside a loop, so an add
        // sits under a decision rather than deeper in the waiting tail.
        if (anchor != lastFinished && !IsWaitingPauseOutsideALoop(before.Steps[anchor]))
        {
            return false;
        }

        for (var position = lastFinished + 1; position < anchor; position++)
        {
            if (!IsWaitingPauseOutsideALoop(before.Steps[position]))
            {
                return false;
            }
        }

        var added = AddedAfter(before, after, anchor);

        return !DroppedAfter(before, after, anchor).Any(dropped => added.Any(step => SameShape(step, dropped)));
    }

    /// <summary>Whether a step is a locked-files or judge's decision still waiting to be reached.</summary>
    private static bool IsWaitingPauseOutsideALoop(RunStep step) =>
        step is { State: RunStepState.Waiting, StartedAt: null }
        && step.Origin is RunStepOrigin.LockedFiles or RunStepOrigin.ConflictJudge;

    /// <summary>
    /// The step a change adds or drops after: the one before the first shape difference, or the last
    /// that left waiting when only a state changed.
    /// </summary>
    private static int ChangeAnchor(Run before, Run after) =>
        FirstShapeDifference(before.Steps, after.Steps) is { } changed
            ? changed - 1
            : LastLeftWaiting(before);

    /// <summary>
    /// Whether a change drops only waiting steps a loop added, never a workflow step.
    /// </summary>
    /// <remarks>
    /// The anchor is the step the change sits after. A workflow step is the person's own list —
    /// Land included — and is never dropped, so an answer cannot take one off that list; only a
    /// step a loop inserted may go, and only while it still waits (ADR-009 §1; #269). A pure add
    /// drops nothing and always passes.
    /// </remarks>
    internal static bool DropsOnlyWaitingLoopSteps(Run before, Run after)
    {
        var anchor = ChangeAnchor(before, after);

        return DroppedAfter(before, after, anchor)
            .All(step => step.State == RunStepState.Waiting && step.Origin != RunStepOrigin.Workflow);
    }

    /// <summary>The last position whose step has left waiting, or -1 when every step still waits.</summary>
    private static int LastLeftWaiting(Run run)
    {
        for (var position = run.Steps.Count - 1; position >= 0; position--)
        {
            if (run.Steps[position].State != RunStepState.Waiting)
            {
                return position;
            }
        }

        return -1;
    }

    /// <summary>Whether the two lists hold a different step, or a different length, at any position.</summary>
    internal static int? FirstShapeDifference(IReadOnlyList<RunStep> before, IReadOnlyList<RunStep> after)
    {
        var count = Math.Max(before.Count, after.Count);

        for (var position = 0; position < count; position++)
        {
            if (position >= before.Count || position >= after.Count || !SameShape(before[position], after[position]))
            {
                return position;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether two positions hold the same step, ignoring the fields a step gains by moving.
    /// </summary>
    /// <remarks>
    /// A move may keep the list and change a state; a loop's added step is told apart by its kind,
    /// name, origin, round and performer, so a step inserted directly after the last one that left
    /// waiting is seen as an addition rather than a redraw of the steps after it.
    /// </remarks>
    private static bool SameShape(RunStep first, RunStep second) =>
        first.Kind == second.Kind
        && first.Name == second.Name
        && first.Origin == second.Origin
        && first.Round == second.Round
        && first.Performer == second.Performer;

    /// <summary>
    /// The steps a change dropped directly after the anchor: the before tail, with the tail it
    /// still shares with the after list taken off. Additions and drops both land directly after the
    /// anchor, so comparing from the end tells a dropped step from one that only moved up.
    /// </summary>
    internal static IReadOnlyList<RunStep> DroppedAfter(Run before, Run after, int anchor) =>
        TailNotShared(before, after, anchor);

    /// <summary>
    /// The steps a change added directly after the anchor: <see cref="DroppedAfter"/> read the
    /// other way round.
    /// </summary>
    private static IReadOnlyList<RunStep> AddedAfter(Run before, Run after, int anchor) =>
        TailNotShared(after, before, anchor);

    /// <summary>The first list's steps after the anchor, less the tail it shares with the second.</summary>
    private static IReadOnlyList<RunStep> TailNotShared(Run before, Run after, int anchor)
    {
        var beforeTail = before.Steps.Skip(anchor + 1).ToList();
        var afterTail = after.Steps.Skip(anchor + 1).ToList();

        var shared = 0;

        while (shared < beforeTail.Count
            && shared < afterTail.Count
            && SameShape(
                beforeTail[beforeTail.Count - 1 - shared],
                afterTail[afterTail.Count - 1 - shared]))
        {
            shared++;
        }

        return beforeTail.Take(beforeTail.Count - shared).ToList();
    }

    /// <summary>
    /// Whether a change adds, drops or replaces a step, as opposed to changing a field of one
    /// already there.
    /// </summary>
    /// <remarks>
    /// Any change in a step's shape is the signal, not only the count: replacing a reached gate in
    /// place is the same redraw of the list as inserting one (ADR-009 §1; #269).
    /// </remarks>
    internal static bool StepListChanged(Run before, Run after) =>
        FirstShapeDifference(before.Steps, after.Steps) is not null;

    /// <summary>
    /// Whether nothing is running and the next step has not begun, which is the only moment an
    /// update may redraw the list.
    /// </summary>
    internal static bool BetweenSteps(Run run)
    {
        if (run.Steps.Any(step => step.State == RunStepState.Running))
        {
            return false;
        }

        var next = LastLeftWaiting(run) + 1;

        return next >= run.Steps.Count || run.Steps[next].StartedAt is null;
    }

    /// <summary>
    /// Why a new run's step identities are wrong, or null when each step has its own number from 1,
    /// the run's next number is past them all, and nothing has been dropped yet (#373).
    /// </summary>
    internal static string? NewRunIdentityProblem(Run run)
    {
        if (run.DroppedSteps.Count > 0)
        {
            return "A new run cannot have dropped steps.";
        }

        return IdsProblem(run);
    }

    /// <summary>
    /// Why a change breaks its run's step identities, or null when it keeps them (#373).
    /// </summary>
    /// <remarks>
    /// Run after the list rules, and read from the same tails they read. Steps are paired by shape,
    /// as those rules pair them, so one write that drops a waiting step and adds another of the same
    /// shape is refused as a changed identity; no loop does that today, since an added step takes the
    /// next round.
    /// </remarks>
    internal static string? IdentityProblem(Run before, Run after)
    {
        if (after.NextStepId < before.NextStepId)
        {
            return $"A run's next step identity only rises, and this change takes it from {before.NextStepId} to {after.NextStepId}.";
        }

        if (IdsProblem(after) is { } ids)
        {
            return ids;
        }

        var anchor = ChangeAnchor(before, after);
        var dropped = DroppedAfter(before, after, anchor);
        var added = AddedAfter(before, after, anchor);

        var keptBefore = before.Steps.Where((_, position) => position <= anchor || position > anchor + dropped.Count);
        var keptAfter = after.Steps.Where((_, position) => position <= anchor || position > anchor + added.Count);

        foreach (var (was, now) in keptBefore.Zip(keptAfter))
        {
            if (was.Id != now.Id)
            {
                return $"The {was.Name} step's identity is {was.Id}, and this change makes it {now.Id}. A step keeps its identity for good.";
            }
        }

        if (added.FirstOrDefault(step => step.Id < before.NextStepId) is { } reused)
        {
            return $"The added {reused.Name} step has identity {reused.Id}, which this run has already given. "
                + $"A new step takes the run's next one, {before.NextStepId}.";
        }

        if (after.DroppedSteps.Count != before.DroppedSteps.Count + dropped.Count
            || !before.DroppedSteps.Concat(dropped).Zip(after.DroppedSteps).All(pair => SameStep(pair.First, pair.Second)))
        {
            return "A step that leaves the list joins the run's dropped steps as it was, and a step dropped earlier stays there as it was.";
        }

        return null;
    }

    /// <summary>
    /// Why a run's identities are wrong, or null when every step it holds or dropped has its own
    /// identity from 1, below the run's next one.
    /// </summary>
    private static string? IdsProblem(Run run)
    {
        var seen = new HashSet<int>();

        foreach (var step in run.Steps.Concat(run.DroppedSteps))
        {
            if (step.Id < 1)
            {
                return $"Every step has an identity of 1 or more, and the {step.Name} step's is {step.Id}.";
            }

            if (!seen.Add(step.Id))
            {
                return $"Two steps share the identity {step.Id}.";
            }

            if (step.Id >= run.NextStepId)
            {
                return $"The {step.Name} step's identity is {step.Id}, and the run's next one is {run.NextStepId}, which must be past it.";
            }
        }

        return null;
    }

    /// <summary>Whether two steps are the same in every field, as the store writes them.</summary>
    private static bool SameStep(RunStep first, RunStep second) =>
        JsonSerializer.Serialize(first, JsonOptions) == JsonSerializer.Serialize(second, JsonOptions);

    /// <summary>
    /// Whether every step that has left waiting keeps the attempt, starting point and times it had.
    /// </summary>
    /// <remarks>
    /// Run after <see cref="SameStates"/>, which has already seen that each such position is in both
    /// lists. A waiting step is left free, because a person's step is marked reached by setting its
    /// start time, without a move.
    /// </remarks>
    internal static bool SameStartedSteps(Run before, Run after)
    {
        for (var position = 0; position < before.Steps.Count; position++)
        {
            var was = before.Steps[position];

            if (was.State == RunStepState.Waiting)
            {
                continue;
            }

            var now = after.Steps[position];

            if (was.Attempt != now.Attempt
                || was.StartCommit != now.StartCommit
                || was.StartedAt != now.StartedAt
                || was.FinishedAt != now.FinishedAt)
            {
                return false;
            }
        }

        return true;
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
            run = row.ToRun(ToSteps(row.Steps), ToSteps(row.DroppedSteps));

            return true;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Run {RunId} has steps that could not be read and was skipped", row.Id);

            run = null;

            return false;
        }
    }

    /// <summary>A step list as the store wrote it: the step itself, read by the serializer that wrote it.</summary>
    /// <remarks>
    /// A field a later card adds reads as the step's own default, with no version change
    /// (<c>RUN_STORE_DESIGN.md</c> §11), and a key the step no longer has is skipped. An identity and
    /// a stage are required through <see cref="ReadOptions"/>, so a row without one is damaged and
    /// skipped rather than read as identity 0 or stage Plan, their zero values.
    /// </remarks>
    /// <exception cref="JsonException">The list will not parse, or a step lacks a required field.</exception>
    private static List<RunStep> ToSteps(string json) =>
        JsonSerializer.Deserialize<List<RunStep>>(json, ReadOptions) ?? [];

    /// <summary>
    /// The plain strings and numbers one row of the <c>StepMoves</c> table holds, and the one place a
    /// <see cref="StepMove"/> is read from them.
    /// </summary>
    /// <remarks>
    /// Plain strings rather than the enums, because Dapper would store and read an enum as a number,
    /// and every stored word is its name (<c>RUN_STORE_DESIGN.md</c> §5).
    /// </remarks>
    private sealed class StepMoveRow
    {
        public required string RunId { get; init; }

        public required long Number { get; init; }

        public required long PositionWhenWritten { get; init; }

        public required long StepId { get; init; }

        public required string FromState { get; init; }

        public required string Event { get; init; }

        public required string ToState { get; init; }

        /// <summary>UTC, formatted with the round-trip ("O") format.</summary>
        public required string MovedAt { get; init; }

        public string? BranchCommit { get; init; }

        /// <summary>The move this row holds, or null when a word or its time cannot be read.</summary>
        public StepMove? ToMove()
        {
            if (!Enum.TryParse<RunStepState>(FromState, out var from)
                || !Enum.TryParse<StepEvent>(Event, out var @event)
                || !Enum.TryParse<RunStepState>(ToState, out var to)
                || !DateTimeOffset.TryParse(MovedAt, CultureInfo.InvariantCulture, out var movedAt))
            {
                return null;
            }

            return new StepMove
            {
                RunId = RunId,
                Number = checked((int)Number),
                PositionWhenWritten = checked((int)PositionWhenWritten),
                StepId = checked((int)StepId),
                FromState = from,
                Event = @event,
                ToState = to,
                MovedAt = movedAt,
                BranchCommit = BranchCommit,
            };
        }
    }

    /// <summary>One row of <c>StepCosts</c>, read back as a <see cref="StepCost"/>.</summary>
    private sealed class StepCostRow
    {
        public required string RunId { get; init; }

        public required int PositionWhenWritten { get; init; }

        public required int StepId { get; init; }

        public required int Attempt { get; init; }

        public required string Kind { get; init; }

        public required string Name { get; init; }

        public required string Origin { get; init; }

        public int? Round { get; init; }

        public required string Agent { get; init; }

        public required string Program { get; init; }

        public string? Model { get; init; }

        public string? Effort { get; init; }

        public required string Outcome { get; init; }

        public required string FinishedAt { get; init; }

        public required long DurationMs { get; init; }

        public long? ModelMs { get; init; }

        public required int Turns { get; init; }

        public double? SizeInDollars { get; init; }

        public long? InputTokens { get; init; }

        public long? OutputTokens { get; init; }

        public long? CacheReadTokens { get; init; }

        public long? CacheWriteTokens { get; init; }

        public long? ReasoningTokens { get; init; }

        public StepCost ToCost() => new()
        {
            RunId = RunId,
            PositionWhenWritten = PositionWhenWritten,
            StepId = StepId,
            Attempt = Attempt,
            Kind = Enum.Parse<RunStepKind>(Kind),
            Name = Name,
            Origin = Enum.Parse<RunStepOrigin>(Origin),
            Round = Round,
            Agent = Agent,
            Program = Program,
            Model = Model,
            Effort = Effort,
            Outcome = Enum.Parse<AgentOutcome>(Outcome),
            FinishedAt = DateTimeOffset.Parse(FinishedAt, CultureInfo.InvariantCulture),
            Duration = TimeSpan.FromMilliseconds(DurationMs),
            Turns = Turns,
            SizeInDollars = (decimal?)SizeInDollars,
            Usage = ModelMs is null
                && InputTokens is null
                && OutputTokens is null
                && CacheReadTokens is null
                && CacheWriteTokens is null
                && ReasoningTokens is null
                ? null
                : new AgentUsage(
                    InputTokens,
                    OutputTokens,
                    CacheReadTokens,
                    CacheWriteTokens,
                    ReasoningTokens,
                    ModelMs is { } modelMs ? TimeSpan.FromMilliseconds(modelMs) : null),
        };
    }

    /// <summary>One row of <c>JudgeSessions</c>, read back as a <see cref="JudgeSession"/>.</summary>
    private sealed class JudgeSessionRow
    {
        public required string RunId { get; init; }

        public required int Number { get; init; }

        public required string Moment { get; init; }

        public string? Loop { get; init; }

        public int? Round { get; init; }

        public required int StepId { get; init; }

        public required int StepAttempt { get; init; }

        public required string StartedAt { get; init; }

        public string? FinishedAt { get; init; }

        public required string Agent { get; init; }

        public string? Model { get; init; }

        public string? Effort { get; init; }

        public string? Outcome { get; init; }

        public required string Situations { get; init; }

        public required string FilesLeft { get; init; }

        public required string FilesPutBack { get; init; }

        public string? Summary { get; init; }

        public int? Turns { get; init; }

        public long? DurationMs { get; init; }

        public long? ModelMs { get; init; }

        public double? SizeInDollars { get; init; }

        public long? InputTokens { get; init; }

        public long? OutputTokens { get; init; }

        public long? CacheReadTokens { get; init; }

        public long? CacheWriteTokens { get; init; }

        public long? ReasoningTokens { get; init; }

        public JudgeSession ToSession() => new()
        {
            RunId = RunId,
            Number = Number,
            Moment = Enum.Parse<JudgeMoment>(Moment),
            Loop = string.IsNullOrWhiteSpace(Loop) ? null : Enum.Parse<RunStepOrigin>(Loop),
            Round = Round,
            StepId = StepId,
            StepAttempt = StepAttempt,
            StartedAt = DateTimeOffset.Parse(StartedAt, CultureInfo.InvariantCulture),
            FinishedAt = string.IsNullOrWhiteSpace(FinishedAt)
                ? null
                : DateTimeOffset.Parse(FinishedAt, CultureInfo.InvariantCulture),
            Agent = Agent,
            Model = Model,
            Effort = Effort,
            Outcome = string.IsNullOrWhiteSpace(Outcome) ? null : Enum.Parse<JudgeSessionOutcome>(Outcome),
            Situations = JsonSerializer.Deserialize<List<JudgeSituation>>(Situations, JsonOptions) ?? [],
            FilesLeft = JsonSerializer.Deserialize<List<string>>(FilesLeft, JsonOptions) ?? [],
            FilesPutBack = JsonSerializer.Deserialize<List<string>>(FilesPutBack, JsonOptions) ?? [],
            Summary = Summary,
            Turns = Turns,
            DurationMs = DurationMs,
            SizeInDollars = (decimal?)SizeInDollars,
            Usage = ModelMs is null
                && InputTokens is null
                && OutputTokens is null
                && CacheReadTokens is null
                && CacheWriteTokens is null
                && ReasoningTokens is null
                ? null
                : new AgentUsage(
                    InputTokens,
                    OutputTokens,
                    CacheReadTokens,
                    CacheWriteTokens,
                    ReasoningTokens,
                    ModelMs is { } modelMs ? TimeSpan.FromMilliseconds(modelMs) : null),
        };
    }

    /// <summary>
    /// The plain strings and numbers one row of the <c>Runs</c> table holds, and the one place a
    /// <see cref="Run"/> is converted to and from them.
    /// </summary>
    private sealed class RunRow
    {
        public required string Id { get; init; }

        public required string Repository { get; init; }

        public required string Agent { get; init; }

        /// <summary>The review level's name, or null for a row written before levels existed.</summary>
        public string? Level { get; init; }

        /// <summary>The judge pick as JSON, or null when the run has no judge.</summary>
        public string? Judge { get; init; }

        /// <summary>The three picks as JSON, or null for a row written without them.</summary>
        public string? Picks { get; init; }

        public int? CardNumber { get; init; }

        public required string CardTitle { get; init; }

        public string? CardUrl { get; init; }

        public string? ItemId { get; init; }

        public string? StartedFromStatus { get; init; }

        /// <summary>UTC, formatted with the round-trip ("O") format.</summary>
        public required string StartedAt { get; init; }

        public string? Branch { get; init; }

        public string? Directory { get; init; }

        public string? BaseBranch { get; init; }

        public string? BaseCommit { get; init; }

        public int? PullRequestNumber { get; init; }

        public string? PullRequestUrl { get; init; }

        /// <summary>The review comment's record as JSON, or null when posting was never tried.</summary>
        public string? ReviewComment { get; init; }

        /// <summary>The step list, serialised with the same options the web endpoints use.</summary>
        public required string Steps { get; init; }

        public required int NextStepId { get; init; }

        /// <summary>The steps the run dropped, serialised as <see cref="Steps"/> is.</summary>
        public required string DroppedSteps { get; init; }

        public static RunRow From(Run run) => new()
        {
            Id = run.Id,
            Repository = run.Repository,
            Agent = run.Agent,
            Level = run.Level,
            Judge = run.Judge is null ? null : JsonSerializer.Serialize(run.Judge, JsonOptions),
            Picks = run.Picks is null ? null : JsonSerializer.Serialize(run.Picks, JsonOptions),
            CardNumber = run.CardNumber,
            CardTitle = run.CardTitle,
            CardUrl = run.CardUrl,
            ItemId = run.ItemId,
            StartedFromStatus = run.StartedFromStatus,
            StartedAt = run.StartedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            Branch = run.Branch,
            Directory = run.Directory,
            BaseBranch = run.BaseBranch,
            BaseCommit = run.BaseCommit,
            PullRequestNumber = run.PullRequestNumber,
            PullRequestUrl = run.PullRequestUrl,
            ReviewComment = run.ReviewComment is null
                ? null
                : JsonSerializer.Serialize(run.ReviewComment, JsonOptions),
            Steps = JsonSerializer.Serialize(run.Steps, JsonOptions),
            NextStepId = run.NextStepId,
            DroppedSteps = JsonSerializer.Serialize(run.DroppedSteps, JsonOptions),
        };

        public Run ToRun(IReadOnlyList<RunStep> steps, IReadOnlyList<RunStep> droppedSteps) => new()
        {
            Id = Id,
            Repository = Repository,
            Agent = Agent,
            Level = string.IsNullOrWhiteSpace(Level) ? ReviewLevels.MinimalName : Level,
            Judge = string.IsNullOrWhiteSpace(Judge)
                ? null
                : JsonSerializer.Deserialize<JudgePick>(Judge, JsonOptions),
            Picks = string.IsNullOrWhiteSpace(Picks)
                ? null
                : JsonSerializer.Deserialize<RunPicks>(Picks, JsonOptions),
            CardNumber = CardNumber,
            CardTitle = CardTitle,
            CardUrl = CardUrl,
            ItemId = ItemId,
            StartedFromStatus = StartedFromStatus,
            StartedAt = DateTimeOffset.Parse(StartedAt, CultureInfo.InvariantCulture),
            Steps = steps,
            NextStepId = NextStepId,
            DroppedSteps = droppedSteps,
            Branch = Branch,
            Directory = Directory,
            BaseBranch = BaseBranch,
            BaseCommit = BaseCommit,
            PullRequestNumber = PullRequestNumber,
            PullRequestUrl = PullRequestUrl,
            ReviewComment = string.IsNullOrWhiteSpace(ReviewComment)
                ? null
                : JsonSerializer.Deserialize<ReviewComment>(ReviewComment, JsonOptions),
        };
    }
}
