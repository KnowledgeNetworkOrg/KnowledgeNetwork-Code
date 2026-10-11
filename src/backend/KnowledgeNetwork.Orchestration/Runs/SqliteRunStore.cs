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
/// The runs database is a file this version will not open. Its message is a sentence for the
/// person, printed as it stands, so a start catches this type and nothing wider.
/// </summary>
public sealed class RunsDatabaseRefusedException(string message) : Exception(message);

/// <summary>
/// The durable half of <see cref="IRunStore"/>: a SQLite file instead of a dictionary.
/// </summary>
/// <remarks>
/// See <c>docs/RUN_STORE_DESIGN.md</c> sections 4, 5, 6, 10 and 11, which this class is those
/// sections turned into code. No in-memory mirror: every read opens its own connection and goes
/// to the file, because a cache in front of a database is a second copy of the same field.
/// </remarks>
public sealed class SqliteRunStore : IRunStore, IStepCosts
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>The layout this code reads and writes: <c>RUN_STORE_DESIGN.md</c> §11 and §14.</summary>
    private const long Version = 7;

    /// <summary>Prepare is always the first step, and a new run's first move is its start.</summary>
    private const int PreparePosition = 0;

    /// <summary>The StepCosts table the fresh start makes (§14).</summary>
    private const string StepCostsTable =
        """
        CREATE TABLE StepCosts (
            RunId            TEXT    NOT NULL COLLATE NOCASE,
            Number           INTEGER NOT NULL,
            Position         INTEGER NOT NULL,
            Attempt          INTEGER NOT NULL,
            Kind             TEXT    NOT NULL,
            Name             TEXT    NOT NULL,
            Origin           TEXT    NOT NULL,
            Round            INTEGER,
            Agent            TEXT    NOT NULL,
            Program          TEXT    NOT NULL,
            Model            TEXT,
            Effort           TEXT,
            Outcome          TEXT    NOT NULL,
            FinishedAt       TEXT    NOT NULL,
            DurationMs       INTEGER NOT NULL,
            ModelMs          INTEGER,
            Turns            INTEGER NOT NULL,
            SizeInDollars    REAL,
            InputTokens      INTEGER,
            OutputTokens     INTEGER,
            CacheReadTokens  INTEGER,
            CacheWriteTokens INTEGER,
            ReasoningTokens  INTEGER,
            PRIMARY KEY (RunId, Number)
        );
        """;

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

        if (version > Version)
        {
            throw new RunsDatabaseRefusedException(
                $"The runs database at '{fullPath}' was written by a newer version of this tool " +
                "and cannot be opened here.");
        }

        // A file at any other version is one this code cannot read: the new words are not the old
        // ones, and an old Resume row must never be read as un-pausing a run. Rather than map them,
        // the person deletes the file and loses only execution history.
        if (version != 0 && version != Version)
        {
            throw new RunsDatabaseRefusedException(
                $"The runs database at '{fullPath}' was written by an older version of this tool, " +
                "and this one cannot read it. Delete it (and its '-wal' and '-shm' side files) and " +
                "start the tool again. A run still live in it keeps its working copy, branch and " +
                "draft pull request, but the tool will no longer know it.");
        }

        // A restored dump carries tables and no version. Dropping them to start afresh would lose
        // rows nobody asked to lose.
        if (version == 0 && connection.ExecuteScalar<long>(
                "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table'") > 0)
        {
            throw new RunsDatabaseRefusedException(
                $"The runs database at '{fullPath}' holds tables but no layout version, so it was " +
                "not made by this tool and is left alone. Move or delete it and start the tool again.");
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

        connection.Execute(
            """
            INSERT INTO StepCosts
                (RunId, Number, Position, Attempt, Kind, Name, Origin, Round, Agent, Program, Model,
                 Effort, Outcome, FinishedAt, DurationMs, ModelMs, Turns, SizeInDollars,
                 InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens, ReasoningTokens)
            VALUES
                (@RunId,
                 (SELECT COALESCE(MAX(Number), 0) + 1 FROM StepCosts WHERE RunId = @RunId),
                 @Position, @Attempt, @Kind, @Name, @Origin, @Round, @Agent, @Program, @Model,
                 @Effort, @Outcome, @FinishedAt, @DurationMs, @ModelMs, @Turns, @SizeInDollars,
                 @InputTokens, @OutputTokens, @CacheReadTokens, @CacheWriteTokens, @ReasoningTokens)
            """,
            new
            {
                RunId = cost.RunId,
                cost.Position,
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

        transaction.Commit();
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

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        connection.Execute(
            """
            INSERT INTO Runs
                (Id, Repository, Agent, CardNumber, CardTitle, CardUrl, ItemId, StartedFromStatus, StartedAt,
                 Branch, Directory, BaseBranch, BaseCommit, PullRequestNumber, PullRequestUrl, Steps)
            VALUES
                (@Id, @Repository, @Agent, @CardNumber, @CardTitle, @CardUrl, @ItemId, @StartedFromStatus, @StartedAt,
                 @Branch, @Directory, @BaseBranch, @BaseCommit, @PullRequestNumber, @PullRequestUrl, @Steps)
            """,
            RunRow.From(run),
            transaction);

        // Unless told not to, saved with its first step already running, so a run is never briefly
        // shown as idle between being created and its prepare step being picked up (ADR-009 §4).
        // Prepare has no starting point: there is no working copy yet.
        var stored = start
            ? MoveWithin(connection, transaction, run, PreparePosition, StepEvent.Start, null, null, null)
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
                "Steps are added or dropped only directly after the step that just finished.");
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

        ShiftMovePositions(connection, transaction, current, next);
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

        // The table sees one step; the order is the run's (STEP_MOVES_SPEC.md §2).
        if (Begins(@event) && current.Steps.Take(position).FirstOrDefault(Undone) is { } before)
        {
            transaction.Rollback();

            return new MoveResult.Refused(
                current, step.State, $"The {step.Name} step cannot begin while the {before.Name} step before it is {before.State}.");
        }

        // An exception from otherChanges leaves the transaction uncommitted, and disposing it rolls
        // it back, so nothing is written.
        var moved = MoveWithin(connection, transaction, current, position, @event, detail, startCommit, otherChanges);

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

        connection.Execute("DELETE FROM StepMoves WHERE RunId = @Id", new { Id = id }, transaction);
        connection.Execute("DELETE FROM StepCosts WHERE RunId = @Id", new { Id = id }, transaction);

        var affected = connection.Execute("DELETE FROM Runs WHERE Id = @Id", new { Id = id }, transaction);

        transaction.Commit();

        return affected > 0;
    }

    /// <summary>
    /// Makes version 7's three tables in one transaction, for a brand-new file
    /// (<c>RUN_STORE_DESIGN.md</c> §11 and §14, ADR-009 §8).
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
                Steps             TEXT    NOT NULL
            );

            CREATE TABLE StepMoves (
                RunId        TEXT    NOT NULL COLLATE NOCASE,
                Number       INTEGER NOT NULL,
                Position     INTEGER NOT NULL,
                FromState    TEXT    NOT NULL,
                Event        TEXT    NOT NULL,
                ToState      TEXT    NOT NULL,
                MovedAt      TEXT    NOT NULL,
                BranchCommit TEXT,
                PRIMARY KEY (RunId, Number)
            );
            """,
            transaction: transaction);

        connection.Execute(StepCostsTable, transaction: transaction);
        connection.Execute("PRAGMA user_version = 7;", transaction: transaction);

        transaction.Commit();

        _logger.LogInformation("The runs database was started afresh at version {Version}", Version);
    }

    /// <summary>
    /// Whether an event begins a step, or ends it in success, which a step may do only once every
    /// step before it is done.
    /// </summary>
    private static bool Begins(StepEvent @event) =>
        @event is StepEvent.Start or StepEvent.Retry or StepEvent.Answer or StepEvent.ContinueWithFeedback or StepEvent.ContinueWithoutResolution;

    /// <summary>Whether a step is not yet done: neither succeeded nor asked for its fix.</summary>
    private static bool Undone(RunStep step) =>
        step.State is not (RunStepState.Succeeded or RunStepState.FixRequested);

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
        Func<Run, Run>? otherChanges)
    {
        var from = current.Steps[position];
        var to = StepMoveTable.To(from, @event)
            ?? throw new InvalidOperationException($"The table does not allow {from.State} {@event}.");

        var moved = current.WithStep(position, step => MovedStep(step, @event, to, detail, startCommit));
        var next = otherChanges is null ? moved : otherChanges(moved);

        if (!SameStates(moved, next))
        {
            throw new InvalidOperationException("A move's other changes may not change any step's state.");
        }

        // A move back to waiting leaves the last step that left waiting before the moved one, and
        // its move is filed under its position, so nothing may be added or dropped in front of it.
        if (!StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(moved, next)
            || FirstShapeDifference(moved.Steps, next.Steps) <= position)
        {
            throw new InvalidOperationException(
                "A move's other changes may add or drop steps only directly after the moved step.");
        }

        // An answer drops only its own loop's steps, as RunEdits.RemovingLoopStepsAfter does.
        if (!DropsOnlyWaitingLoopSteps(moved, next)
            || DroppedAfter(moved, next, LastLeftWaiting(moved)).Any(
                dropped => dropped.Origin != moved.Steps[position].Origin))
        {
            throw new InvalidOperationException(
                "A move's other changes may drop only waiting steps of the moved step's own loop, "
                + "never a step from the person's list or Land.");
        }

        var step = next.Steps[position];

        ShiftMovePositions(connection, transaction, current, next);
        WriteRow(connection, transaction, next);

        // Written by name, never as the enum's number (RUN_STORE_DESIGN.md §5).
        connection.Execute(
            """
            INSERT INTO StepMoves (RunId, Number, Position, FromState, Event, ToState, MovedAt, BranchCommit)
            VALUES (
                @RunId,
                (SELECT COALESCE(MAX(Number), 0) + 1 FROM StepMoves WHERE RunId = @RunId),
                @Position, @FromState, @Event, @ToState, @MovedAt, @BranchCommit)
            """,
            new
            {
                RunId = current.Id,
                Position = position,
                FromState = from.State.ToString(),
                Event = @event.ToString(),
                ToState = to.ToString(),
                MovedAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),

                // Where the branch stood: the starting point on a start, and otherwise the commit this
                // attempt ended on, which a retry clears so an earlier attempt's is never carried.
                BranchCommit = to == RunStepState.Running ? step.StartCommit : step.Commit,
            },
            transaction);

        return next;
    }

    /// <summary>Writes a run's row, inside the caller's transaction. Its moves are not touched.</summary>
    private static void WriteRow(SqliteConnection connection, SqliteTransaction transaction, Run run) =>
        connection.Execute(
            """
            UPDATE Runs SET
                Repository = @Repository,
                Agent = @Agent,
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
                Steps = @Steps
            WHERE Id = @Id
            """,
            RunRow.From(run),
            transaction);

    /// <summary>A step with a move's own fields applied (<c>RUN_STORE_DESIGN.md</c> §11).</summary>
    private static RunStep MovedStep(RunStep step, StepEvent @event, RunStepState to, string? detail, string? startCommit)
    {
        var now = DateTimeOffset.UtcNow;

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
    private static bool SameStates(Run before, Run after)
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
    private static bool StepsAddedOrDroppedOnlyDirectlyAfterTheLastFinished(Run before, Run after)
    {
        if (FirstShapeDifference(before.Steps, after.Steps) is not { } changed)
        {
            return true;
        }

        var anchor = LastLeftWaiting(before);

        if (changed != anchor + 1)
        {
            return false;
        }

        var added = AddedAfter(before, after, anchor);

        return !DroppedAfter(before, after, anchor).Any(dropped => added.Any(step => SameShape(step, dropped)));
    }

    /// <summary>
    /// Whether a change drops only waiting steps a loop added, never a workflow step.
    /// </summary>
    /// <remarks>
    /// The anchor is the last step that has left waiting. A workflow step is the person's own list —
    /// Land included — and is never dropped, so an answer cannot take one off that list; only a
    /// step a loop inserted may go, and only while it still waits (ADR-009 §1; #269). A pure add
    /// drops nothing and always passes.
    /// </remarks>
    private static bool DropsOnlyWaitingLoopSteps(Run before, Run after)
    {
        var anchor = LastLeftWaiting(before);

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
    private static int? FirstShapeDifference(IReadOnlyList<RunStep> before, IReadOnlyList<RunStep> after)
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
    private static IReadOnlyList<RunStep> DroppedAfter(Run before, Run after, int anchor) =>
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
    private static bool StepListChanged(Run before, Run after) =>
        FirstShapeDifference(before.Steps, after.Steps) is not null;

    /// <summary>
    /// Whether nothing is running and the next step has not begun, which is the only moment an
    /// update may redraw the list.
    /// </summary>
    private static bool BetweenSteps(Run run)
    {
        if (run.Steps.Any(step => step.State == RunStepState.Running))
        {
            return false;
        }

        var next = LastLeftWaiting(run) + 1;

        return next >= run.Steps.Count || run.Steps[next].StartedAt is null;
    }

    /// <summary>
    /// Moves each recorded move's and cost's position with its step when the list is redrawn around it.
    /// </summary>
    /// <remarks>
    /// A step a retry returned to Waiting keeps its moves though it is no longer the last step that
    /// left waiting, so the Land loop's Resolve and its Check, inserted before Land, would otherwise
    /// leave Land's own history filed under them. Shifting it in the same write keeps the history
    /// with its step, and the cost rows shift by the same rule so the two tables never disagree
    /// (ADR-009 §5; #280).
    /// </remarks>
    private static void ShiftMovePositions(
        SqliteConnection connection, SqliteTransaction transaction, Run before, Run after)
    {
        if (FirstShapeDifference(before.Steps, after.Steps) is not { } changed)
        {
            return;
        }

        var dropped = DroppedAfter(before, after, changed - 1).Count;
        var added = AddedAfter(before, after, changed - 1).Count;
        var kept = changed + dropped;

        // A dropped step may be waiting and still carry history from an earlier attempt, so the
        // drop is refused rather than losing it.
        if (dropped > 0 && HasRecordedHistory(connection, transaction, before.Id, changed, kept))
        {
            throw new InvalidOperationException("A step with recorded history cannot be dropped.");
        }

        if (added != dropped)
        {
            var delta = added - dropped;

            connection.Execute(
                "UPDATE StepMoves SET Position = Position + @Delta WHERE RunId = @RunId AND Position >= @Kept",
                new { RunId = before.Id, Delta = delta, Kept = kept },
                transaction);

            connection.Execute(
                "UPDATE StepCosts SET Position = Position + @Delta WHERE RunId = @RunId AND Position >= @Kept",
                new { RunId = before.Id, Delta = delta, Kept = kept },
                transaction);
        }
    }

    /// <summary>Whether any move or cost row sits at a position a change drops.</summary>
    private static bool HasRecordedHistory(
        SqliteConnection connection, SqliteTransaction transaction, string runId, int from, int to) =>
        connection.ExecuteScalar<long>(
            """
            SELECT EXISTS(SELECT 1 FROM StepMoves WHERE RunId = @RunId AND Position >= @From AND Position < @To)
                OR EXISTS(SELECT 1 FROM StepCosts WHERE RunId = @RunId AND Position >= @From AND Position < @To)
            """,
            new { RunId = runId, From = from, To = to },
            transaction) != 0;

    /// <summary>
    /// Whether every step that has left waiting keeps the attempt, starting point and times it had.
    /// </summary>
    /// <remarks>
    /// Run after <see cref="SameStates"/>, which has already seen that each such position is in both
    /// lists. A waiting step is left free, because a person's step is marked reached by setting its
    /// start time, without a move.
    /// </remarks>
    private static bool SameStartedSteps(Run before, Run after)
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
            var stored = JsonSerializer.Deserialize<List<StoredStep>>(row.Steps, JsonOptions) ?? [];

            var steps = stored
                .Select(step => new RunStep
                {
                    Name = step.Name,
                    Kind = step.Kind,
                    Performer = step.Performer,
                    Stage = step.Stage,
                    State = step.State,
                    Attempt = step.Attempt,
                    StartCommit = step.StartCommit,
                    StartedAt = step.StartedAt,
                    FinishedAt = step.FinishedAt,
                    Detail = step.Detail,
                    AskedWhenCancelled = step.AskedWhenCancelled,
                    Commit = step.Commit,
                    SessionId = step.SessionId,
                    Agent = step.Agent,
                    Model = step.Model,
                    MaxFixes = step.MaxFixes,
                    Origin = step.Origin,
                    Round = step.Round,
                    CheckVerdict = step.CheckVerdict,
                    RanWith = step.RanWith,
                    Decision = step.Decision,
                    QueueReleasedAt = step.QueueReleasedAt,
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
    /// A step exactly as it is stored, read before it becomes a <see cref="RunStep"/>.
    /// </summary>
    /// <remarks>
    /// A field a later card adds reads here as its default, with no version change
    /// (<c>RUN_STORE_DESIGN.md</c> §11). A stage is required: every row since the fresh start has
    /// one, and a row without one is damaged, and skipped, rather than read as stage Plan, its zero
    /// value.
    /// </remarks>
    private sealed record StoredStep
    {
        public required string Name { get; init; }

        public required RunStepKind Kind { get; init; }

        public required RunPerformer Performer { get; init; }

        public required RunStage Stage { get; init; }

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

        /// <summary>
        /// Where the step came from, or <see cref="RunStepOrigin.Workflow"/> in a list written before
        /// an origin was recorded — the same no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public RunStepOrigin Origin { get; init; } = RunStepOrigin.Workflow;

        /// <summary>
        /// The round of the loop that inserted this step, or null — in every row written before a
        /// round was recorded, and on every workflow step.
        /// </summary>
        public int? Round { get; init; }

        /// <summary>
        /// What a Check said, or null — in every row written before a Check could be blocked, by the
        /// same no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public CheckVerdict? CheckVerdict { get; init; }

        public RunStepState State { get; init; } = RunStepState.Waiting;

        /// <summary>
        /// How many times the step has been started. A step list written without it reads as 1, by
        /// the same no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public int Attempt { get; init; } = 1;

        /// <summary>The current attempt's starting point, or null — in a list written without it too.</summary>
        public string? StartCommit { get; init; }

        public DateTimeOffset? StartedAt { get; init; }

        public DateTimeOffset? FinishedAt { get; init; }

        public string? Detail { get; init; }

        /// <summary>What a cancelled person's step was asking, or null — the same no-upgrade reasoning as <see cref="Agent"/>.</summary>
        public string? AskedWhenCancelled { get; init; }

        public string? Commit { get; init; }

        public string? SessionId { get; init; }

        /// <summary>
        /// What the agent ran with, or null in every row written before it was recorded — the same
        /// no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public StepRanWith? RanWith { get; init; }

        /// <summary>
        /// The answer a person gave at a decision, or null — in every row written before it was
        /// recorded, by the same no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public DecideAnswer? Decision { get; init; }

        /// <summary>
        /// When a person released the queue this step's allowance interruption held, or null in every
        /// row written before a queue could be held — the same no-upgrade reasoning as <see cref="Agent"/>.
        /// </summary>
        public DateTimeOffset? QueueReleasedAt { get; init; }
    }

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

        public required long Position { get; init; }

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
                Position = checked((int)Position),
                FromState = from,
                Event = @event,
                ToState = to,
                MovedAt = movedAt,
                BranchCommit = BranchCommit,
            };
        }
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
            StartedFromStatus = run.StartedFromStatus,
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
            StartedFromStatus = StartedFromStatus,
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
