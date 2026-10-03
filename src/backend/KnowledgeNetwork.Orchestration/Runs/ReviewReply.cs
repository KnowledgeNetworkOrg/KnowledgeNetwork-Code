namespace KnowledgeNetwork.Orchestration.Runs;

/// <summary>
/// Reads a review's verdict out of its reply. The step's judgement, its sentence and the pull
/// request's reviewer section all use this one reader, so they cannot disagree.
/// </summary>
/// <remarks>
/// The verdict may follow an opening sentence on a line of its own (#217), but not a <c>Must fix</c>
/// or <c>Optional</c> heading, and a verdict mentioned in a sentence does not count.
/// </remarks>
public static class ReviewReply
{
    /// <summary>
    /// The index of the line a reply's verdict stands on, or null when the reply holds no verdict.
    /// </summary>
    public static int? VerdictLineOf(IReadOnlyList<string> lines)
    {
        var first = true;
        var inFence = false;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index].Trim();

            if (line.Length == 0)
            {
                continue;
            }

            // Quoted output such as a test run's PASS is not the reviewer's verdict.
            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
            }
            else if (!inFence)
            {
                if (IsFindingsHeading(line))
                {
                    return null;
                }

                // Only the first line may start with a verdict and go on, as "REVISE — two gaps" does.
                if (IsVerdictAlone(line) || (first && StartsWithVerdict(line)))
                {
                    return index;
                }
            }

            first = false;
        }

        return null;
    }

    /// <summary>The verdict a reply gave, or null when it gave none.</summary>
    public static ReviewVerdict? VerdictOf(string message)
    {
        var lines = message.Replace("\r\n", "\n").Split('\n');

        if (VerdictLineOf(lines) is not { } at)
        {
            return null;
        }

        var said = Markless(lines[at]);

        foreach (var verdict in Enum.GetValues<ReviewVerdict>())
        {
            if (said.StartsWith(verdict.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return verdict;
            }
        }

        return null;
    }

    /// <summary>Whether a trimmed line starts with one of the three verdicts.</summary>
    private static bool StartsWithVerdict(string line) =>
        Enum.GetValues<ReviewVerdict>()
            .Any(verdict => line.StartsWith(verdict.ToString(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether a line says a verdict and nothing else, its decoration aside.</summary>
    private static bool IsVerdictAlone(string line)
    {
        var said = Markless(line);

        return Enum.GetValues<ReviewVerdict>()
            .Any(verdict => said.Equals(verdict.ToString(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether a line opens the findings, where the search for a verdict stops.</summary>
    private static bool IsFindingsHeading(string line)
    {
        var bare = PullRequestWords.Bare(line);

        return bare.StartsWith("Must fix:", StringComparison.OrdinalIgnoreCase)
            || bare.StartsWith("Optional:", StringComparison.OrdinalIgnoreCase)
            || bare.TrimEnd(':').Equals("Must fix", StringComparison.OrdinalIgnoreCase)
            || bare.TrimEnd(':').Equals("Optional", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A line without the bold, italic, heading or code marks around it.</summary>
    internal static string Markless(string line) => line.Trim().Trim('*', '_', '#', '`').Trim();
}
