using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Runs.BranchRecord;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetwork.Orchestration.Runs.StepRunning;

/// <summary>What one person's step amounted to.</summary>
public sealed record PersonStepResult
{
    public required bool Succeeded { get; init; }

    /// <summary>One sentence a person can read without opening anything. This is what the board shows.</summary>
    public required string Detail { get; init; }

    /// <summary>The commit the answer was sealed in, when it managed to write one.</summary>
    public string? Commit { get; init; }
}

/// <summary>Performs one person's step of kind approve: takes the answer and seals it.</summary>
public interface IPersonStepRunner
{
    /// <param name="position">
    /// Where the waiting step sits in the run, counted from 0. Its <em>name</em> and position make
    /// up the file the answer is written to (<c>ADR-007-step-words-live-in-files.md</c> §2).
    /// </param>
    /// <param name="answer">
    /// The choice at a decision, or null at an ordinary gate. Drop restores the locked files to the
    /// version the person last allowed, in the same commit as the answer.
    /// </param>
    /// <param name="heldFiles">
    /// Each open held file's Allow or Drop. Every file answered Drop is restored together in this
    /// same commit; an allowed file is kept as the run has it.
    /// </param>
    Task<PersonStepResult> AnswerAsync(
        Run run,
        int position,
        string words,
        CancellationToken cancellationToken = default,
        DecideAnswer? answer = null,
        IReadOnlyList<HeldFileAnswer>? heldFiles = null);
}

/// <summary>
/// Writes a person's answer where every other step's words live, and seals it with a commit.
/// </summary>
/// <remarks>
/// A person's words take the same path as an agent's (<c>ADR-007</c> §6): the tool writes them into
/// the step's file, commits it and pushes it, and the run carries on from the commit that sealed
/// them. Every later agent step reads them back from that commit and is handed them beside the plan
/// (<see cref="AgentStepRunner"/>, #153). The step itself records no agent, no session and no model
/// — there was none.
/// <para>
/// Deliberately not an <see cref="IAgentStepRunner"/>: nothing here launches a process, judges an
/// outcome or asks a model, and the only thing the two share is the commit shape, which lives in
/// <see cref="StepTrailers"/> and <see cref="IStepCommits"/>.
/// </para>
/// </remarks>
public sealed class PersonStepRunner(
    IStepCommits commits,
    IRunRecordFile record,
    ILogger<PersonStepRunner> logger,
    ILockedFilesGuard? lockedFiles = null,
    TimeProvider? time = null) : IPersonStepRunner
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<PersonStepResult> AnswerAsync(
        Run run,
        int position,
        string words,
        CancellationToken cancellationToken = default,
        DecideAnswer? answer = null,
        IReadOnlyList<HeldFileAnswer>? heldFiles = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, run.Steps.Count);

        if (run.Directory is not { } directory)
        {
            return Refused("There is no working copy to write the answer into.");
        }

        var step = run.Steps[position];
        string stepBase;

        try
        {
            stepBase = await commits.HeadAsync(directory, cancellationToken);
        }
        catch (GitCommandException ex)
        {
            // A waiting run's folder can be cleaned up between the stop and the answer. That is a
            // refusal rather than a crash: the endpoint hands on a sentence, the run stays waiting,
            // and a person who sends again once the folder is back is not answering a dead step.
            logger.LogWarning(ex, "Run {RunId} could not read its working copy", run.Id);

            return Refused("The run's working copy could not be read, so the answer was not taken.");
        }

        IReadOnlyList<string> dropped = [];

        if (lockedFiles is null
            && (answer == DecideAnswer.Drop
                || (heldFiles?.Any(one => one.Answer == DecideAnswer.Drop) ?? false)))
        {
            return Refused("There is no held change before this decision to drop.");
        }

        if (heldFiles is { Count: > 0 })
        {
            dropped = [.. heldFiles
                .Where(one => one.Answer == DecideAnswer.Drop)
                .Select(one => one.File)];
        }
        else if (answer == DecideAnswer.Drop)
        {
            dropped = run.Steps[position].HeldFiles
                ?? (position > 0 && run.Steps[position - 1].Commit is { } held
                    ? await lockedFiles!.HeldByAsync(directory, held, cancellationToken)
                    : []);

            // A decision that names nothing held would be dropped in words only.
            if (dropped.Count == 0)
            {
                return Refused("This decision names no held files, so nothing was dropped.");
            }
        }

        if (dropped.Count > 0)
        {
            if (lockedFiles is null)
            {
                return Refused("There is no held change before this decision to drop.");
            }

            try
            {
                await lockedFiles.RestoreAllowedAsync(directory, run, dropped, cancellationToken);
            }
            catch (GitCommandException ex)
            {
                logger.LogWarning(ex, "Run {RunId} could not put its locked files back", run.Id);

                await UndoDropAsync(directory, dropped);

                return Refused("The locked files could not be put back, so the run is still waiting.");
            }
        }

        var wordsFile = StepFiles.PathOf(run, step.Id, step.Name, "person");

        if (!await WriteWordsAsync(run, wordsFile, words, directory, cancellationToken))
        {
            if (dropped.Count > 0)
            {
                await UndoDropAsync(directory, dropped);
            }

            return Refused("The answer could not be written to its file.");
        }

        // The record is rebuilt before the commit, as it is before every step's commit, so the
        // commit can seal it — but only once the words are on disk: a refused answer must never
        // leave behind a record that says the step succeeded. This copy shows no commit and no
        // sentence yet, because the commit about to be written carries both — the same accepted
        // trade the agent runner makes, repaired by the next step's rebuild.
        await record.WriteAsync(
            run.WithStep(position, waiting => waiting with
            {
                State = RunStepState.Succeeded,
                FinishedAt = _time.GetUtcNow(),
            }),
            directory,
            cancellationToken);

        string commit;

        try
        {
            commit = await commits.WriteAsync(
                new StepCommitRequest
                {
                    Directory = directory,
                    Subject = Subject(run, step.Kind),
                    StageEverything = false,

                    // The step's file as well as the record: the commit is the seal on both, and the
                    // file has to ride in it or it is not read back from anywhere.
                    AlsoStage = [record.PathOf(run), wordsFile],

                    // No agent and no session: a person's step has neither, and leaving an empty
                    // trailer behind would record a fact that never happened.
                    Trailers = StepTrailers.For(
                        run,
                        step.Name.ToLowerInvariant(),
                        step.Id,
                        position,
                        stepBase,
                        StepOutcome.Succeeded),
                },
                cancellationToken);
        }
        catch (Exception ex)
        {
            // The record was rebuilt for a commit that never happened. Put the waiting one back, so
            // what a co-reviewer reads on the branch agrees with the board: on this path the step has
            // not been answered. Written with no cancellation token — the record goes back even when
            // this answer is being abandoned — and the writer logs its own refusal if it cannot.
            await record.WriteAsync(run, directory, CancellationToken.None);

            if (dropped.Count > 0)
            {
                await UndoDropAsync(directory, dropped);
            }

            logger.LogWarning(ex, "Run {RunId} could not commit the answer to {Step}", run.Id, step.Name);

            return Refused("The answer could not be committed, so the run is still waiting.");
        }

        // Whether the commit succeeded or not is the question above; this is only about GitHub
        // seeing it. A push that fails does not fail the step, and the next push carries it.
        if (run.Branch is { Length: > 0 } branch)
        {
            await commits.PushAsync(directory, branch, cancellationToken);
        }

        return new PersonStepResult
        {
            Succeeded = true,
            Detail = dropped.Count > 0
                ? "The person dropped the change to the locked files; they are back to the version last allowed, and the run carries on."
                : "The person answered; the run carries on.",
            Commit = commit,
        };
    }

    /// <summary>A drop that was not committed goes back, or the next answer would commit it.</summary>
    /// <remarks>Never throws: the answer is already being refused, and the log says what stayed.</remarks>
    private async Task UndoDropAsync(string directory, IReadOnlyList<string> dropped)
    {
        try
        {
            await lockedFiles!.PutBackAsync(directory, "HEAD", dropped, CancellationToken.None);
        }
        catch (GitCommandException ex)
        {
            logger.LogWarning(ex, "Could not undo a drop of locked files in {Directory}", directory);
        }
    }

    /// <summary>
    /// Writes the answer to the step's file, so the commit about to be written can seal it.
    /// </summary>
    /// <remarks>
    /// Unlike the agent runner's writer, a failure here is not survivable: a person's words are the
    /// whole step, so a file that could not be written means the answer was not taken at all and
    /// the run is still waiting.
    /// </remarks>
    /// <returns>Whether the file is on disk.</returns>
    private async Task<bool> WriteWordsAsync(
        Run run,
        string relative,
        string words,
        string directory,
        CancellationToken cancellationToken)
    {
        try
        {
            await StepFiles.WriteAsync(directory, relative, words, cancellationToken);

            return true;
        }
        catch (Exception ex) when (DiskErrors.Includes(ex))
        {
            logger.LogWarning(
                ex, "Run {RunId} could not write the person's answer to {Path}", run.Id, relative);

            return false;
        }
    }

    /// <summary>
    /// The one line a person scanning the branch reads: what the step was, and the card.
    /// </summary>
    /// <remarks>
    /// The kind's own word rather than the step's name, exactly as the agent runner writes its
    /// subjects — the step's name is free text a person can edit, while the word the engine
    /// dispatches on is fixed.
    /// </remarks>
    private static string Subject(Run run, RunStepKind kind)
    {
        var card = run.CardNumber is { } number ? $"#{number}" : "card";
        var title = run.CardTitle.Length > 0 ? $" — {run.CardTitle}" : "";

        return $"{kind} {card}{title}";
    }

    private static PersonStepResult Refused(string detail) => new() { Succeeded = false, Detail = detail };
}
