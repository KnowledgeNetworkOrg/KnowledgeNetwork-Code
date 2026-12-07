namespace KnowledgeNetworkCode.Orchestration.Runs.Storage;

/// <summary>How the start's offer to wipe a refused runs database ended.</summary>
public enum RunsDatabaseWipeOutcome
{
    /// <summary>The database was wiped and the store opened afresh: the start can carry on.</summary>
    Wiped,

    /// <summary>The person answered no, and nothing was deleted.</summary>
    Declined,

    /// <summary>There was no person to ask and no <c>--yes</c>, so nothing was deleted.</summary>
    NotAsked,

    /// <summary>The wipe could not finish, and the person has been told why in words.</summary>
    Failed,
}

/// <summary>
/// The start's conversation about a runs database this version will not read: it says what it
/// found, names the runs that may hold work, asks once, wipes on a yes, and then opens the store
/// again. Every way it can stop is said in a sentence, because the pane it runs in closes the
/// moment the program ends.
/// </summary>
/// <remarks>
/// Kept out of <c>Program.cs</c> so it can be run against a pretend screen and keyboard.
/// </remarks>
/// <param name="wipe">What actually removes the files.</param>
/// <param name="output">Where the sentences go.</param>
/// <param name="readAnswer">Reads one line the person typed, or null when there is no one to read from.</param>
public sealed class RunsDatabaseWipeDialogue(
    IRunsDatabaseWipe wipe,
    TextWriter output,
    Func<string?> readAnswer)
{
    /// <param name="refusal">The refusal the store gave, whose sentence says what was found.</param>
    /// <param name="canAsk">Whether a person is there to answer: true on the double-click path.</param>
    /// <param name="assumeYes">Whether <c>--yes</c> was given, which wipes without asking.</param>
    /// <param name="startAgain">Opens the store again once the files are gone.</param>
    public async Task<RunsDatabaseWipeOutcome> RunAsync(
        RunsDatabaseRefusedException refusal,
        bool canAsk,
        bool assumeYes,
        Func<Task> startAgain,
        CancellationToken cancellationToken = default)
    {
        output.WriteLine(refusal.Message);

        var preview = await wipe.PreviewAsync(refusal.DatabasePath, cancellationToken);

        Describe(preview, assumeYes);

        if (!assumeYes && !canAsk)
        {
            // No person to ask and no --yes, so refusing is the only answer that deletes nothing.
            output.WriteLine();
            output.WriteLine("Nothing was deleted. Run this with --yes to wipe and start fresh.");

            return RunsDatabaseWipeOutcome.NotAsked;
        }

        if (!assumeYes && !Asked())
        {
            output.WriteLine();
            output.WriteLine("Nothing was deleted.");

            return RunsDatabaseWipeOutcome.Declined;
        }

        var wiped = await wipe.WipeAsync(refusal.DatabasePath, cancellationToken);

        output.WriteLine();

        if (wiped.UndeletedFiles.Count > 0)
        {
            output.WriteLine("The runs database could not be wiped. These files were not deleted:");

            foreach (var file in wiped.UndeletedFiles)
            {
                output.WriteLine($"  {file}");
            }

            output.WriteLine(
                "The first file listed would not delete — something else may have it open, such as a " +
                "database viewer or antivirus software, or a permission setting may protect it. Any " +
                "files listed after it were left alone because of it. Close it or fix it and start " +
                "again. The tool did not start.");

            // Held files are found before anything is released, so normally nothing else changed.
            // A file that refuses only when the delete is tried comes after the copies are gone.
            var removed = Folders(wiped.Released);

            if (removed == 0 && wiped.NotReleased.Count == 0 && wiped.DeletedFiles.Count == 0)
            {
                output.WriteLine("Nothing else was changed.");
            }
            else
            {
                if (removed > 0)
                {
                    output.WriteLine($"{removed} working {(removed == 1 ? "copy" : "copies")} had already been removed.");
                }

                if (wiped.DeletedFiles.Count > 0)
                {
                    output.WriteLine(
                        $"{wiped.DeletedFiles.Count} database {(wiped.DeletedFiles.Count == 1 ? "file" : "files")} had already been deleted.");
                }
            }

            ReportWorkingCopies(wiped, startFollows: false);

            return RunsDatabaseWipeOutcome.Failed;
        }

        var folders = Folders(wiped.Released);

        output.WriteLine(
            $"Wiped the runs database, releasing {folders} working " +
            $"{(folders == 1 ? "copy" : "copies")} and deleting {wiped.DeletedFiles.Count} " +
            $"{(wiped.DeletedFiles.Count == 1 ? "file" : "files")}.");

        ReportWorkingCopies(wiped, startFollows: true);

        try
        {
            // A fresh store now opens the empty file and starts it afresh at this version. This
            // also runs the start-up clean-up, which removes every working copy no stored run owns.
            await startAgain();
        }
        catch (Exception again) when (again is not OperationCanceledException)
        {
            // Said here rather than left to escape: this runs inside the handler for the first
            // refusal, where an exception would end the program with a stack trace in a pane that
            // closes at once.
            output.WriteLine(again.Message);

            output.WriteLine(again is RunsDatabaseRefusedException
                ? "The files were deleted, but the database was refused again. The tool did not start."
                : "The files were deleted, but the fresh database could not be opened. The tool did not start.");

            return RunsDatabaseWipeOutcome.Failed;
        }

        output.WriteLine("This start carries on with no runs.");

        return RunsDatabaseWipeOutcome.Wiped;
    }

    private void Describe(RunsDatabasePreview preview, bool assumeYes)
    {
        if (!preview.RunsListed)
        {
            output.WriteLine();
            output.WriteLine(
                "The list of runs in this file could not be read, so the wipe cannot tell which working " +
                $"copies those runs left behind. The clean-up that follows the start removes every working " +
                $"copy in {preview.RunsFolder} that no run owns, which is all of them once the file is gone; " +
                "any that may hold work are named below.");
        }

        if (preview.UnlistedWork.Count > 0)
        {
            output.WriteLine();
            output.WriteLine(assumeYes
                ? $"--yes was given, so these working copies in {preview.RunsFolder} are removed by the clean-up that follows the start, although they hold, or may hold, work that is not on GitHub:"
                : preview.RunsListed
                    ? $"These working copies in {preview.RunsFolder} are not listed by any run in the file. They hold, or may hold, work that is not on GitHub, and the clean-up that follows the start removes them:"
                    : $"These working copies in {preview.RunsFolder} hold, or may hold, work that is not on GitHub, and the clean-up that follows the start removes them:");

            foreach (var folder in preview.UnlistedWork)
            {
                output.WriteLine($"  {folder}");
            }
        }

        if (preview.LeftInPlace.Count > 0)
        {
            output.WriteLine();
            output.WriteLine(
                $"These working copies are not directly inside {preview.RunsFolder}, so the wipe leaves them where they are:");

            foreach (var run in preview.LeftInPlace)
            {
                output.WriteLine($"  {run.Directory} — {run.CardTitle}");
            }
        }

        if (preview.PendingWork.Count > 0)
        {
            output.WriteLine();
            output.WriteLine(assumeYes
                ? "--yes was given, so these runs' working copies are removed although they hold, or may hold, work that is not on GitHub. Anything uncommitted in them is lost; commits stay on the run's branch in the shared clone:"
                : "These runs hold, or may hold, work that is not on GitHub. Their working copies go with the wipe, so anything uncommitted in them is lost; commits stay on the run's branch in the shared clone:");

            foreach (var run in preview.PendingWork)
            {
                output.WriteLine($"  {run.Directory} — {run.CardTitle}");
            }
        }
    }

    /// <summary>Counted by folder, not by row: two runs can name one folder, and one can name none left.</summary>
    private static int Folders(IReadOnlyList<RefusedRunWorkspace> runs) =>
        runs.Select(run => run.Directory).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    private void ReportWorkingCopies(RunsDatabaseWipeResult wiped, bool startFollows)
    {
        if (wiped.NotReleased.Count > 0)
        {
            output.WriteLine();
            output.WriteLine(startFollows
                ? "These working copies could not be removed by the wipe itself. The clean-up that follows " +
                  "the start tries them again, and any it cannot remove stay on disk:"
                : "These working copies could not be removed, and are still on disk:");

            foreach (var run in wiped.NotReleased)
            {
                output.WriteLine($"  {run.Directory} — {run.CardTitle}");
            }
        }

        if (wiped.LeftInPlace.Count > 0)
        {
            output.WriteLine();
            output.WriteLine("These working copies are not directly inside the runs folder and were not touched:");

            foreach (var run in wiped.LeftInPlace)
            {
                output.WriteLine($"  {run.Directory} — {run.CardTitle}");
            }
        }
    }

    private bool Asked()
    {
        output.Write("Wipe the runs database and start fresh? [y/N] ");

        return readAnswer()?.Trim().ToLowerInvariant() is "y" or "yes";
    }
}
