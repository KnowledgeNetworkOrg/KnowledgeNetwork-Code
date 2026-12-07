using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Buttons;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeNetworkCode.Orchestration.Runs.Coordination;

/// <summary>Runs one conflict judge session and records what it saw (ADR-014 §2, §3).</summary>
public interface IConflictJudge
{
    /// <summary>
    /// Runs one session for a run at a moment, unless the same run, moment, step and attempt
    /// already has one. Never throws. The coordinator calls it only through <see cref="JudgeAsking"/>,
    /// which also catches, so a stand-in that throws cannot fail a run either.
    /// </summary>
    /// <param name="round">
    /// For an <see cref="JudgeMoment.AfterRound"/> session, the round that ended, as its caller
    /// decided it: the walk's <c>decision.Loop</c> and the step's round, or the Land loop and the
    /// round its trial merge added. Null at every other moment, where the session takes the
    /// followed step's own loop and round.
    /// </param>
    Task<IReadOnlyList<JudgeQuestion>> RunAsync(
        string runId,
        JudgeMoment moment,
        int followedPosition,
        JudgeRound? round,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads a person's answer to the decision at a position against the questions it asked, unless
    /// that decision's answer already has a session. Never throws.
    /// </summary>
    Task<AnswerReading> ReadAnswerAsync(
        string runId,
        int decisionPosition,
        CancellationToken cancellationToken = default);

    /// <summary>Removes judge folders a stopped tool left behind.</summary>
    void RemoveLeftoverFolders();
}

/// <summary>A loop round that ended, as the caller that ended it names it.</summary>
public sealed record JudgeRound(RunStepOrigin Loop, int? Round);

/// <summary>One question an answer left open, by the id of its concern, and what the answer did not answer.</summary>
public sealed record OpenQuestion(string Concern, string Missing);

/// <summary>
/// What reading an answer found. <paramref name="Read"/> is true only for a session that ended
/// done; an answer that was not read leaves every question counted as answered (ADR-014 §6).
/// </summary>
public sealed record AnswerReading(bool Read, IReadOnlyList<OpenQuestion> StillOpen)
{
    public static AnswerReading NotRead { get; } = new(false, []);
}

/// <summary>
/// The conflict judge: a reading agent beside a run, whose presses become a report file and a row.
/// </summary>
/// <remarks>
/// Every call is wrapped, because nothing about the judge may fail the run. Its working folder is
/// outside the run's working copy, and the agent is launched through the same harness as every
/// step, so it has the same isolation (ADR-010 §6).
/// </remarks>
public sealed class ConflictJudge(
    IRunStore runs,
    IRunRecordFile runRecord,
    ITaskBriefBuilder briefs,
    IStepCommits commits,
    ILockedFilesGuard lockedFiles,
    IJudgeSessions sessions,
    IAgentHarnessRegistry agents,
    IAgentModels agentModels,
    ButtonServer buttons,
    IOptionsMonitor<JudgeOptions> judgeOptions,
    DataFolder data,
    TimeProvider time,
    ILogger<ConflictJudge> logger,
    IGitRunner? git = null) : IConflictJudge
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public async Task<IReadOnlyList<JudgeQuestion>> RunAsync(
        string runId,
        JudgeMoment moment,
        int followedPosition,
        JudgeRound? round,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var run = runs.Find(runId);

            if (run?.Judge is null || followedPosition < 0 || followedPosition >= run.Steps.Count)
            {
                return [];
            }

            var followed = run.Steps[followedPosition];

            // A retry, a resume or an answer walks the run again; a session that already ran for
            // this moment, step and attempt is never run twice (ADR-014 §6).
            if (sessions.Has(runId, moment, followed.Id, followed.Attempt))
            {
                return StoredAsked(runId, moment, followed.Id, followed.Attempt);
            }

            // Only the caller knows a round's loop and number: by now the round's change has been
            // written, so the steps around the followed one no longer show where it ended (a trial
            // merge's Resolve or decision already sits before Land).
            var given = moment == JudgeMoment.AfterRound ? round : null;

            await RunSessionAsync(
                run,
                moment,
                followedPosition,
                followed,
                given?.Loop ?? LoopRules.OwnerOf(followed)?.Name,
                given is not null ? given.Round : followed.Round,
                cancellationToken);

            return StoredAsked(runId, moment, followed.Id, followed.Attempt);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not run its conflict judge at {Moment}", runId, moment);

            return [];
        }
    }

    public async Task<AnswerReading> ReadAnswerAsync(
        string runId,
        int decisionPosition,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var run = runs.Find(runId);

            if (run?.Judge is null || decisionPosition < 0 || decisionPosition >= run.Steps.Count)
            {
                return AnswerReading.NotRead;
            }

            var decision = run.Steps[decisionPosition];

            // One reading for each answer, however often the run is walked again (ADR-014 §6).
            if (!sessions.Has(runId, JudgeMoment.AfterAnswer, decision.Id, decision.Attempt))
            {
                await RunSessionAsync(
                    run, JudgeMoment.AfterAnswer, decisionPosition, decision, null, null, cancellationToken);
            }

            return StoredReading(runId, decision.Id, decision.Attempt);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not read the answer at position {Position}", runId, decisionPosition);

            return AnswerReading.NotRead;
        }
    }

    /// <summary>
    /// Whether this session is offered the paragraph press: only a block run, and only just before
    /// Land or reading the pause directly before it, where the table it sits above will post.
    /// </summary>
    internal static bool Summarizes(Run run, JudgeMoment moment, int followedPosition) =>
        LoopRules.IsBlockRun(run)
            && (moment == JudgeMoment.BeforeLand
                || (moment == JudgeMoment.AfterAnswer
                    && followedPosition == run.Steps.Count - 2
                    && run.Steps[^1].Kind == RunStepKind.Land));

    private AnswerReading StoredReading(string runId, int stepId, int attempt) =>
        sessions.Of(runId)
            .LastOrDefault(session => session.Moment == JudgeMoment.AfterAnswer
                && session.StepId == stepId
                && session.StepAttempt == attempt
                && session.Outcome == JudgeSessionOutcome.Done)
            is { } done
                ? new AnswerReading(
                    true,
                    [.. done.Situations
                        .Where(situation => situation.StillOpen is not null)
                        .Select(situation => new OpenQuestion(situation.StillOpen!, situation.Seen))])
                : AnswerReading.NotRead;

    /// <summary>The questions a completed session already stored, or none when it did not run.</summary>
    private IReadOnlyList<JudgeQuestion> StoredAsked(string runId, JudgeMoment moment, int stepId, int attempt) =>
        sessions.Of(runId)
            .LastOrDefault(session => session.Moment == moment
                && session.StepId == stepId
                && session.StepAttempt == attempt
                && session.Outcome == JudgeSessionOutcome.Done)
            is { } done
                ? JudgeQuestions.AskedIn(done.Number, done.Situations)
                : [];

    private async Task RunSessionAsync(
        Run run,
        JudgeMoment moment,
        int followedPosition,
        RunStep followed,
        RunStepOrigin? loop,
        int? round,
        CancellationToken cancellationToken)
    {
        var options = judgeOptions.CurrentValue;
        var startedAt = time.GetUtcNow();
        var harness = agents.Get(run.Judge!.Agent);
        var numbers = NumbersFor(run, moment, followedPosition, loop);
        var launchEffort = await LaunchEffortAsync(run.Judge, cancellationToken);
        var usedEffort = launchEffort ?? harness.Effort;
        var number = sessions.Begin(new JudgeSessionStart
        {
            RunId = run.Id,
            Moment = moment,
            Loop = loop,
            Round = round,
            StepId = followed.Id,
            StepAttempt = followed.Attempt,
            StartedAt = startedAt,
            Agent = run.Judge.Agent,
            Model = run.Judge.Model,
            Effort = usedEffort,
        });

        var folder = Path.Combine(data.Judge, run.Id, number.ToString(CultureInfo.InvariantCulture));
        JudgeSessionButtons? pressed = null;
        var situations = new List<JudgeSituation>();
        IReadOnlyList<string> filesLeft = [];
        IReadOnlyList<string> filesPutBack = [];
        var outcome = JudgeSessionOutcome.DidNotRun;
        var reason = "The session failed: the agent did not finish.";
        AgentRunFinished? finished = null;
        string? actualModel = null;
        var cancelled = false;
        IReadOnlyList<string>? changedBefore = null;
        Exception? failure = null;

        try
        {
            // What the working copy already held, so only what the session itself left is the
            // judge's: a failed step can leave files behind that are not.
            changedBefore = await ChangedNowAsync(run, cancellationToken);

            Directory.CreateDirectory(folder);

            try
            {
                await File.WriteAllTextAsync(
                    Path.Combine(folder, "numbers.json"),
                    JsonSerializer.Serialize(numbers, JsonOptions),
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Run {RunId} could not write the numbers for judge session {Session}", run.Id, number);
            }

            try
            {
                await JudgeFindingsFile.WriteFileAsync(run, folder, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Run {RunId} could not write the findings for judge session {Session}", run.Id, number);
            }

            if (moment is JudgeMoment.AfterRound or JudgeMoment.BeforeLand)
            {
                try
                {
                    await WriteQuestionsAsync(run, folder, number, cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Run {RunId} could not write the questions for judge session {Session}", run.Id, number);
                }
            }

            await CopyRecordAsync(run, folder, cancellationToken);
            await CopyWordsAsync(run, folder, cancellationToken);
            await WriteCardAsync(run, folder, cancellationToken);
            await WriteChangeAsync(run, folder, cancellationToken);

            if (moment is JudgeMoment.AfterRound or JudgeMoment.BeforeLand)
            {
                await WriteHeldFilesAsync(run, folder, cancellationToken);
            }

            var questionIds = new List<string>();

            if (moment == JudgeMoment.AfterAnswer)
            {
                await WriteAnswerAsync(run, followed, folder, cancellationToken);

                questionIds.AddRange(LoopRules.QuestionsOf(followed).Select(question => question.Id));
            }

            pressed = buttons.OpenJudge(
                run.Id,
                number,
                moment,
                questionIds,
                Summarizes(run, moment, followedPosition));

            var request = new AgentRunRequest
            {
                WorkingDirectory = folder,
                Prompt = AgentPrompts.Judge(await SafeBriefAsync(run, cancellationToken), moment),
                Model = run.Judge.Model,
                Effort = launchEffort,
                Timeout = TimeSpan.FromMinutes(options.TimeLimitMinutes),
                ButtonsAddress = pressed.Address,
            };

            try
            {
                await foreach (var next in harness.RunAsync(request, cancellationToken))
                {
                    switch (next)
                    {
                        case AgentRunStarted started:
                            actualModel = started.Model ?? actualModel;
                            break;

                        case AgentRunFinished ended:
                            finished = ended;
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
            }
            catch (Exception ex)
            {
                failure = ex;
                reason = $"The session failed: {ex.Message}";
            }

            situations.AddRange(pressed.Situations);

            if (numbers.StepsWithoutCost is null or <= 0)
            {
                foreach (var named in situations
                    .Where(situation => situation.Criterion == JudgeCriteria.NoCostFigure
                        && situation.WrittenBy == "judge")
                    .ToList())
                {
                    situations.Remove(named);

                    logger.LogInformation(
                        "Run {RunId} judge session {Session} named {Criterion} while the tool has no count of steps without a cost",
                        run.Id,
                        number,
                        JudgeCriteria.NoCostFigure);
                }
            }

            if (cancelled)
            {
                outcome = JudgeSessionOutcome.Dropped;
            }
            else if (finished is null)
            {
                outcome = JudgeSessionOutcome.DidNotRun;
            }
            else if (finished.Outcome != AgentOutcome.Succeeded)
            {
                reason = finished.Outcome switch
                {
                    AgentOutcome.TimedOut =>
                        $"The session ran past its time limit of {options.TimeLimitMinutes} minutes and was stopped.",
                    AgentOutcome.CouldNotRun => "The session failed: the agent could not start.",
                    AgentOutcome.OutOfAllowance => "The session failed: the account's allowance ran out.",
                    _ => "The session failed: the agent reported a failure.",
                };
            }
            else if (!pressed.Done)
            {
                reason = "The session ended without pressing done.";
            }
            else
            {
                outcome = JudgeSessionOutcome.Done;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancelled = true;
            outcome = JudgeSessionOutcome.Dropped;
        }
        catch (Exception ex)
        {
            failure = ex;
            reason = $"The session failed: {ex.Message}";
            outcome = JudgeSessionOutcome.Dropped == outcome ? JudgeSessionOutcome.Dropped : JudgeSessionOutcome.DidNotRun;
        }
        finally
        {
            if (outcome == JudgeSessionOutcome.DidNotRun)
            {
                logger.LogWarning(
                    failure,
                    "Run {RunId} judge session {Session} did not run: {Reason}",
                    run.Id,
                    number,
                    reason);
            }

            pressed?.Dispose();

            // Checked after a stopped session too, on a token of its own: a retry would otherwise
            // commit what the judge left as the failed step's, a locked file included.
            try
            {
                (filesLeft, filesPutBack) = await HandleWorkingCopyAsync(
                    run, number, changedBefore, cancelled ? CancellationToken.None : cancellationToken);

                if (filesLeft.Count > 0 || filesPutBack.Count > 0)
                {
                    situations.Add(ReaderEdited(filesLeft, filesPutBack));
                }
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not check what judge session {Session} left", run.Id, number);
            }

            if (outcome == JudgeSessionOutcome.DidNotRun)
            {
                situations.Add(new JudgeSituation
                {
                    Criterion = JudgeCriteria.DidNotRun,
                    Seen = reason,
                    Evidence = "The tool wrote this; the judge did not run to completion.",
                    WrittenBy = "tool",
                });
            }

            var endedAt = time.GetUtcNow();

            // A reading names no situation, so only one that failed has anything to report.
            if (outcome != JudgeSessionOutcome.Dropped
                && !(moment == JudgeMoment.AfterAnswer && outcome == JudgeSessionOutcome.Done))
            {
                try
                {
                    await WriteReportAsync(
                        run, moment, followed, loop, round, number, outcome,
                        [.. situations.Where(situation => situation.StillOpen is null)],
                        actualModel ?? run.Judge!.Model, usedEffort, numbers, endedAt);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Run {RunId} could not write the report for judge session {Session}", run.Id, number);
                }
            }

            try
            {
                sessions.Complete(run.Id, number, new JudgeSessionEnd
                {
                    FinishedAt = endedAt,
                    Outcome = outcome,
                    Situations = situations,
                    FilesLeft = filesLeft,
                    FilesPutBack = filesPutBack,
                    Summary = pressed?.Summary,
                    Turns = finished?.Turns,
                    DurationMs = finished is null ? null : (long)finished.Duration.TotalMilliseconds,
                    SizeInDollars = finished?.SizeInDollars,
                    Usage = finished?.Usage,
                });
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not complete judge session {Session}", run.Id, number);
            }

            DeleteFolder(folder);
            DeleteEmptyRunFolder(Path.GetDirectoryName(folder));
        }
    }

    /// <summary>The tool's numbers for one session, or every number empty when one cannot be worked out.</summary>
    private JudgeNumbers NumbersFor(Run run, JudgeMoment moment, int followedPosition, RunStepOrigin? loop)
    {
        try
        {
            var numbers = new JudgeNumbers
            {
                RoundsSinceLastDecision =
                    moment == JudgeMoment.AfterRound && loop is { } named && named != RunStepOrigin.LockedFiles
                        ? LoopRules.RoundsSinceLastDecision(run, followedPosition, named)
                        : null,
            };

            if (!LoopRules.IsBlockRun(run))
            {
                return numbers;
            }

            var (open, low) = FindingsLedger.RequiredOpen(run);

            return numbers with
            {
                OpenFindings = open,
                LowestOpenFindings = low,
                ReturnsToTheTests = BlockReturns.Count(run),
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Run {RunId} could not work out the numbers for its conflict judge", run.Id);

            return new JudgeNumbers();
        }
    }

    /// <summary>
    /// The pick's effort in the agent's own spelling, or null when it cannot be checked or is not
    /// listed. A hand-edited setting must not make the judge record an effort it never ran at.
    /// </summary>
    private async Task<string?> LaunchEffortAsync(JudgePick pick, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pick.Effort))
        {
            return null;
        }

        try
        {
            var entries = await agentModels.ListAsync(cancellationToken);
            var entry = entries.FirstOrDefault(one =>
                string.Equals(one.Name, pick.Agent, StringComparison.OrdinalIgnoreCase));

            if (entry is not { Available: true })
            {
                logger.LogWarning(
                    "The conflict judge's effort {Effort} was dropped: agent {Agent} could not be read",
                    pick.Effort,
                    pick.Agent);

                return null;
            }

            var listed = entry.Efforts.FirstOrDefault(one =>
                string.Equals(one, pick.Effort, StringComparison.OrdinalIgnoreCase));

            if (listed is null)
            {
                logger.LogWarning(
                    "The conflict judge's effort {Effort} was dropped: agent {Agent} does not list it",
                    pick.Effort,
                    pick.Agent);
            }

            return listed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                ex,
                "The conflict judge's effort {Effort} was dropped: the agents could not be read",
                pick.Effort);

            return null;
        }
    }

    private void DeleteEmptyRunFolder(string? folder)
    {
        if (folder is null
            || string.Equals(
                Path.TrimEndingDirectorySeparator(folder),
                Path.TrimEndingDirectorySeparator(data.Judge),
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "A conflict judge run folder could not be removed at {Folder}", folder);
        }
    }

    private async Task<TaskBrief> SafeBriefAsync(Run run, CancellationToken cancellationToken) =>
        OutsideCardApproval.ForAgents(run, await ReadBriefAsync(run, cancellationToken));

    private async Task<TaskBrief> ReadBriefAsync(Run run, CancellationToken cancellationToken)
    {
        try
        {
            return await briefs.BuildAsync(run, cancellationToken);
        }
        catch (Exception ex)
        {
            return new TaskBrief { Repository = run.Repository, Title = run.CardTitle, Body = $"(The card could not be read: {ex.Message})" };
        }
    }

    private async Task CopyRecordAsync(Run run, string folder, CancellationToken cancellationToken)
    {
        try
        {
            await runRecord.WriteAsync(run, folder, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The conflict judge could not copy run {RunId}'s page", run.Id);
        }
    }

    /// <summary>The earlier questions in this run, once each, with every asking's answer and the person's words.</summary>
    private async Task WriteQuestionsAsync(Run run, string folder, int session, CancellationToken cancellationToken)
    {
        var earlier = new List<object>();
        var order = new List<(int Session, int Place)>();
        var grouped =
            new Dictionary<(int Session, int Place), List<(PauseConcern Concern, DecideAnswer? Answer, string? Words)>>();

        foreach (var step in run.Steps)
        {
            foreach (var concern in step.Concerns ?? [])
            {
                if (concern is not { Kind: PauseConcernKind.JudgeQuestion, Session: { } asked, Place: { } place })
                {
                    continue;
                }

                var key = (asked, place);

                if (!grouped.TryGetValue(key, out var askings))
                {
                    askings = [];
                    grouped.Add(key, askings);
                    order.Add(key);
                }

                askings.Add((concern, step.Decision, await DecisionWordsAsync(run, step, cancellationToken)));
            }
        }

        foreach (var key in order)
        {
            var askings = grouped[key];
            var first = askings[0].Concern;

            earlier.Add(new
            {
                id = first.Id,
                session = key.Session,
                place = key.Place,
                question = first.Sentence,
                reason = first.Reason,
                seen = first.Seen,
                askings = askings
                    .Select((asking, index) => new
                    {
                        answer = asking.Answer,
                        words = asking.Words,
                        leftUnanswered = index + 1 < askings.Count
                            && !string.IsNullOrEmpty(askings[index + 1].Concern.Missing)
                                ? askings[index + 1].Concern.Missing
                                : null,
                    })
                    .ToList(),
                state = askings[^1].Answer switch
                {
                    DecideAnswer.ContinueWithFeedback => "answered",
                    DecideAnswer.ContinueWithoutResolution => "leftOpen",
                    _ => "notAnsweredYet",
                },
            });
        }

        // A tool stopped between a session and its pause lost no question: the stored session still
        // has it, even though no concern carried it yet.
        foreach (var stored in sessions.Of(run.Id))
        {
            if (stored.Number >= session || stored.Outcome != JudgeSessionOutcome.Done)
            {
                continue;
            }

            foreach (var question in JudgeQuestions.AskedIn(stored.Number, stored.Situations))
            {
                if (!grouped.ContainsKey((question.Session, question.Place)))
                {
                    grouped.Add((question.Session, question.Place), []);
                    earlier.Add(new
                    {
                        id = (string?)null,
                        session = question.Session,
                        place = question.Place,
                        question = question.Question,
                        reason = question.Reason,
                        seen = question.Seen,
                        askings = Array.Empty<object>(),
                        state = "notAnsweredYet",
                    });
                }
            }
        }

        await File.WriteAllTextAsync(
            Path.Combine(folder, "questions.json"),
            JsonSerializer.Serialize(earlier, JsonOptions),
            cancellationToken);
    }

    /// <summary>The pause's questions, by id, with the person's choice and words.</summary>
    /// <remarks>
    /// Words that cannot be read fail the session: read as nothing, they would have the judge press
    /// every question as unanswered.
    /// </remarks>
    private async Task WriteAnswerAsync(Run run, RunStep decision, string folder, CancellationToken cancellationToken)
    {
        var words = await DecisionWordsAsync(run, decision, cancellationToken)
            ?? throw new InvalidOperationException("The person's words could not be read.");

        var answer = new
        {
            questions = LoopRules.QuestionsOf(decision).Select(question => new
            {
                id = question.Id,
                kind = question.Kind,
                sentence = question.Sentence,
                seen = question.Seen,
                missingBefore = question.Missing,
            }),
            choice = decision.Decision,
            words,
        };

        await File.WriteAllTextAsync(
            Path.Combine(folder, "answer.json"),
            JsonSerializer.Serialize(answer, JsonOptions),
            cancellationToken);
    }

    private async Task<string?> DecisionWordsAsync(Run run, RunStep step, CancellationToken cancellationToken)
    {
        if (step.Commit is not { Length: > 0 } commit || run.Directory is not { Length: > 0 } directory)
        {
            return null;
        }

        try
        {
            return StepFiles.WithoutFindings(await commits.FileAsync(
                directory, commit, StepFiles.PathOf(run, step.Id, step), cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Run {RunId} could not read the answer at {Step}", run.Id, step.Name);

            return null;
        }
    }

    private async Task CopyWordsAsync(Run run, string folder, CancellationToken cancellationToken)
    {
        if (run.Directory is not { Length: > 0 } directory)
        {
            return;
        }

        var relative = StepFiles.FolderOf(run).Replace('/', Path.DirectorySeparatorChar);
        var source = Path.Combine(directory, relative);

        if (!Directory.Exists(source))
        {
            return;
        }

        var target = Path.Combine(folder, relative);
        Directory.CreateDirectory(target);

        foreach (var file in Directory.EnumerateFiles(source))
        {
            var name = Path.GetFileName(file);
            await using var from = File.OpenRead(file);
            await using var to = File.Create(Path.Combine(target, name));
            await from.CopyToAsync(to, cancellationToken);
        }
    }

    private async Task WriteCardAsync(Run run, string folder, CancellationToken cancellationToken)
    {
        string text;

        try
        {
            var brief = OutsideCardApproval.ForAgents(run, await briefs.BuildAsync(run, cancellationToken));
            text = $"# {brief.Title}\n\n{brief.Body}";
        }
        catch (Exception ex)
        {
            text = $"(The card could not be read: {ex.Message})";
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "card.md"), text, cancellationToken);
    }

    private async Task WriteChangeAsync(Run run, string folder, CancellationToken cancellationToken)
    {
        var change = "";

        if (run.Directory is { Length: > 0 } directory && run.BaseCommit is { Length: > 0 } baseCommit)
        {
            try
            {
                change = await commits.DiffAsync(directory, baseCommit, cancellationToken);
            }
            catch (Exception ex)
            {
                change = $"(The change could not be read: {ex.Message})";
            }
        }

        await File.WriteAllTextAsync(Path.Combine(folder, "change.diff"), change, cancellationToken);
    }

    /// <summary>Each locked file still unanswered, whether an earlier Allow lapsed, and its change.</summary>
    private async Task WriteHeldFilesAsync(Run run, string folder, CancellationToken cancellationToken)
    {
        if (run.Directory is not { Length: > 0 } directory || !Directory.Exists(directory))
        {
            return;
        }

        IReadOnlyList<string> held;

        try
        {
            var card = (await ReadBriefAsync(run, cancellationToken)).CardText;

            held = await lockedFiles.UnallowedAsync(directory, run, card, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Run {RunId} could not list its locked files for the judge", run.Id);

            return;
        }

        var listed = new List<object>();

        foreach (var file in held)
        {
            AllowedVersion allowed;

            try
            {
                allowed = await lockedFiles.AllowedVersionAsync(directory, run, file, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Run {RunId} could not read the allowed version of {Path}", run.Id, file);

                allowed = new AllowedVersion(null, false);
            }

            listed.Add(new
            {
                file,
                earlierAllowNoLongerApplies = allowed.EarlierAllowNoLongerApplies,
                change = await DifferenceAsync(directory, file, allowed, cancellationToken),
            });
        }

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(folder, "held-files.json"),
                JsonSerializer.Serialize(listed, JsonOptions),
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Run {RunId} could not write the held files for judge session", run.Id);
        }
    }

    /// <summary>How the run's file differs from its allowed version, the whole file when it was absent.</summary>
    private async Task<string> DifferenceAsync(
        string directory,
        string file,
        AllowedVersion allowed,
        CancellationToken cancellationToken)
    {
        var working = Path.Combine(directory, file.Replace('/', Path.DirectorySeparatorChar));

        if (allowed.ObjectId is not { } objectId)
        {
            return File.Exists(working)
                ? $"The file was absent from the version you allowed; the run has it as:\n{await File.ReadAllTextAsync(working, cancellationToken)}"
                : "(The file is absent in both.)";
        }

        if (git is null)
        {
            return "(The change could not be written.)";
        }

        if (!File.Exists(working))
        {
            return "(The run removed the file.)";
        }

        try
        {
            // Both versions are compared as git's own objects, never as decoded text, and git names
            // them by their ids, which are swapped for the file's path: a path on disk would be
            // printed quoted on Windows and never match.
            var stored = await git.RunAsync(
                directory, ["hash-object", "-w", "--", file], cancellationToken: cancellationToken);
            var workingId = stored.StandardOutput.Trim();

            // The same bytes held all the same: the guard holds a change to the mode alone.
            if (string.Equals(workingId, objectId, StringComparison.Ordinal))
            {
                return "(Only the file's mode differs from the version you allowed.)";
            }

            var diff = await git.TryRunAsync(
                directory,
                ["diff", "--no-color", objectId, workingId],
                cancellationToken: cancellationToken);

            return diff.StandardOutput
                .Replace($"a/{objectId}", $"a/{file}", StringComparison.Ordinal)
                .Replace($"b/{workingId}", $"b/{file}", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "A locked file could not be diffed for the judge: {Path}", file);

            return "(The change could not be written.)";
        }
    }

    /// <summary>
    /// Commits apart what a judge left, and puts back what the locked list holds. After a successful
    /// run nothing is changed: the files are only recorded.
    /// </summary>
    private async Task<(IReadOnlyList<string> Left, IReadOnlyList<string> PutBack)> HandleWorkingCopyAsync(
        Run run,
        int number,
        IReadOnlyList<string>? changedBefore,
        CancellationToken cancellationToken)
    {
        // Without knowing what was there before, nothing can be told apart as the judge's.
        if (changedBefore is null
            || run.Directory is not { Length: > 0 } directory
            || !Directory.Exists(directory))
        {
            return ([], []);
        }

        var changed = (await commits.ChangedPathsAsync(directory, cancellationToken))
            .Except(changedBefore, StringComparer.Ordinal)
            .ToList();

        if (changed.Count == 0)
        {
            return ([], []);
        }

        if (run.State is RunState.Finished)
        {
            return (changed, []);
        }

        // An empty card holds every locked file, a file the card names included, because the judge
        // is not a step and may edit nothing (ADR-014 §3, decision 2).
        var locked = await lockedFiles.HeldAsync(directory, run, "", cancellationToken);
        var putBack = changed.Intersect(locked, StringComparer.Ordinal).ToList();

        if (putBack.Count > 0)
        {
            await lockedFiles.PutBackAsync(directory, "HEAD", putBack, cancellationToken);
        }

        var left = changed.Except(putBack, StringComparer.Ordinal).ToList();

        if (left.Count > 0)
        {
            await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = $"Left by the conflict judge, session {number} {StepSeal.CardWords(run)}",
                    AlsoStage = left,
                    Trailers = StepTrailers.ForJudgeSession(run, number),
                },
                cancellationToken);
        }

        return (left, putBack);
    }

    /// <summary>The files the run's working copy has changed and not committed, or none without one.</summary>
    private async Task<IReadOnlyList<string>> ChangedNowAsync(Run run, CancellationToken cancellationToken) =>
        run.Directory is { Length: > 0 } directory && Directory.Exists(directory)
            ? await commits.ChangedPathsAsync(directory, cancellationToken)
            : [];

    private static JudgeSituation ReaderEdited(
        IReadOnlyList<string> left,
        IReadOnlyList<string> putBack)
    {
        var parts = new List<string>();

        if (left.Count > 0)
        {
            parts.Add($"It changed {FileListText.FilesNamed(left)}, which the tool committed apart.");
        }

        if (putBack.Count > 0)
        {
            parts.Add($"It changed the locked file {FileListText.FilesNamed(putBack)}, which was put back.");
        }

        return new JudgeSituation
        {
            Criterion = "reader-edited",
            Seen = string.Join(" ", parts),
            Evidence = string.Join(", ", left.Concat(putBack)),
            WrittenBy = "tool",
        };
    }

    private async Task WriteReportAsync(
        Run run,
        JudgeMoment moment,
        RunStep followed,
        RunStepOrigin? loop,
        int? round,
        int number,
        JudgeSessionOutcome outcome,
        IReadOnlyList<JudgeSituation> situations,
        string? model,
        string? effort,
        JudgeNumbers numbers,
        DateTimeOffset writtenAt)
    {
        Directory.CreateDirectory(data.ConflictReports);

        var edit = run.Steps.FirstOrDefault(step => step.Kind == RunStepKind.Edit);
        var review = run.Steps.FirstOrDefault(step => step.Kind == RunStepKind.Review);

        var report = new
        {
            formatVersion = 1,
            writtenAt = writtenAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            repository = run.Repository,
            cardNumber = run.CardNumber,
            cardTitle = run.CardTitle,
            runId = run.Id,
            session = number,
            judge = new
            {
                agent = run.Judge!.Agent,
                model,
                effort,
            },
            moment,
            followed = new
            {
                id = followed.Id,
                attempt = followed.Attempt,
                name = followed.Name,
                kind = followed.Kind,
            },
            loop = StepNaming.LoopWord(loop),
            round,
            level = run.Level,
            picks = new
            {
                writer = new { agent = run.Agent, model = edit?.Model },
                reviewer = new { agent = review?.Agent, model = review?.Model },
                // The pick, not a step: the second reviewer has no step until it joins.
                secondReviewer = run.Picks is null
                    ? (object?)null
                    : new { agent = run.Picks.SecondReviewer.Agent, model = run.Picks.SecondReviewer.Model },
            },
            numbers = new
            {
                roundsSinceLastDecision = numbers.RoundsSinceLastDecision,
                openFindings = numbers.OpenFindings,
                lowestOpenFindings = numbers.LowestOpenFindings,
                returnsToTheTests = numbers.ReturnsToTheTests,
                runCostSoFar = numbers.RunCostSoFar,
                stepsWithoutCost = numbers.StepsWithoutCost,
            },
            outcome = outcome == JudgeSessionOutcome.Done ? "done" : "didNotRun",
            situations,
        };

        var name = $"{writtenAt.ToUniversalTime().ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture)}-{run.Id}-{number}.json";

        await File.WriteAllTextAsync(
            Path.Combine(data.ConflictReports, name),
            JsonSerializer.Serialize(report, JsonOptions));
    }

    public void RemoveLeftoverFolders()
    {
        if (!Directory.Exists(data.Judge))
        {
            return;
        }

        foreach (var folder in Directory.EnumerateDirectories(data.Judge))
        {
            DeleteFolder(folder);
        }
    }

    private void DeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "A conflict judge folder could not be removed at {Folder}", folder);
        }
    }
}
