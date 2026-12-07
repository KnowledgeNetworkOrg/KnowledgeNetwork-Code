using System.Text;

namespace KnowledgeNetworkCode.Orchestration.Runs.RunModel;

/// <summary>
/// The sections of a step's reply and the words each one opens with: the one reader the loop's
/// progress check and the pull request's body share, so they cannot disagree about where a
/// section starts or ends.
/// </summary>
/// <remarks>
/// A heading is the label alone or the label followed by a colon, after markdown is stripped. A
/// sentence that merely starts with the words, such as "Must fix the null check" or "Optionally,
/// ...", is not a heading.
/// </remarks>
public static class StepReply
{
    /// <summary>The heading a review writes its Must fix findings under.</summary>
    public const string MustFixHeading = "Must fix";

    /// <summary>The heading a review writes its Optional findings under.</summary>
    public const string OptionalHeading = "Optional";

    /// <summary>The heading a review writes its minor findings under.</summary>
    public const string NitHeading = "Nit";

    /// <summary>The line a step writes what it had to guess on.</summary>
    public const string AssumptionsHeading = "Assumptions";

    /// <summary>The line a Review or a Fix raises a stuck question on.</summary>
    public const string FlagHeading = "FLAG";

    /// <summary>
    /// The heading a Review or a Fix writes a non-blocking scope observation under, and the same
    /// heading the pull request's description repeats it under (#165).
    /// </summary>
    public const string ScopeNoticeHeading = "Noticed outside this card's scope";

    /// <summary>The section a reply line opens, or none when the line is not a heading.</summary>
    public enum Section
    {
        None,
        MustFix,
        Optional,
        Nit,
        Flag,
        Scope,
        Assumptions,
    }

    /// <summary>Which section a line opens, or none when it is not a heading.</summary>
    public static Section SectionOf(string line)
    {
        var bare = WithoutListHeadingAndEmphasisMarks(line);

        if (OpensHeading(bare, MustFixHeading)) return Section.MustFix;
        if (OpensHeading(bare, OptionalHeading)) return Section.Optional;
        // "Nits" too: the plural is natural English, and a Nit heading missed would leave its
        // findings read as Must fix ones.
        if (OpensHeading(bare, NitHeading) || OpensHeading(bare, NitHeading + "s")) return Section.Nit;
        if (OpensHeading(bare, FlagHeading)) return Section.Flag;
        if (OpensHeading(bare, AssumptionsHeading)) return Section.Assumptions;
        if (ScopeHeadingWords(bare) is not null) return Section.Scope;

        return Section.None;
    }

    /// <summary>The open Must fix findings of a review's reply, as they were written.</summary>
    /// <remarks>
    /// Only the findings themselves, and only when there are any: the "Must fix:" heading is left
    /// off, "none" is read as no findings, and the list stops at the Optional or Nit heading — or
    /// at the flag or the scope note or the assumptions, when a reply closed with those and no
    /// Optional or Nit. A clean reply ("PASS … Must fix: none") therefore yields nothing, and the
    /// pull request shows no "Continued with open findings" heading over an empty list.
    /// </remarks>
    public static IReadOnlyList<string> MustFixFindingsOf(string reply)
    {
        var found = new List<string>();
        var inMustFix = false;

        foreach (var raw in reply.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();

            switch (SectionOf(line))
            {
                case Section.MustFix:
                    inMustFix = true;

                    continue;

                case Section.Optional:
                case Section.Nit:
                case Section.Assumptions:
                case Section.Flag:
                case Section.Scope:
                    if (inMustFix)
                    {
                        return found;
                    }

                    continue;
            }

            if (!inMustFix)
            {
                continue;
            }

            var finding = line.Trim();

            if (finding.Length == 0 || IsNone(WithoutListHeadingAndEmphasisMarks(line)))
            {
                continue;
            }

            found.Add(finding);
        }

        return found;
    }

    /// <summary>Whether a review's reply lists at least one Nit, rather than "none" or nothing.</summary>
    /// <remarks>
    /// The Review prompt asks for the Nit heading every time, so the heading alone says nothing: a
    /// finding is a line under it, or words after it on its own line, that is not "none".
    /// </remarks>
    public static bool HasNitFindings(string reply)
    {
        var inNit = false;

        foreach (var raw in reply.Replace("\r\n", "\n").Split('\n'))
        {
            var bare = WithoutListHeadingAndEmphasisMarks(raw);
            var section = SectionOf(raw);

            if (section == Section.Nit)
            {
                inNit = true;

                var colon = bare.IndexOf(':');
                var said = colon < 0 ? "" : bare[(colon + 1)..].Trim();

                if (IsANit(said))
                {
                    return true;
                }

                continue;
            }

            if (section != Section.None)
            {
                inNit = false;

                continue;
            }

            if (inNit && IsANit(bare))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether words under the Nit heading are a finding: not empty, and not a way of saying there
    /// are none, numbered ("1. None.") or not.
    /// </summary>
    private static bool IsANit(string said)
    {
        var words = said.TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', '.', ')', ' ').Trim();
        var bare = words.TrimEnd('.', '!').Trim();

        return words.Length > 0
            && !IsNone(words)
            && !bare.Equals("no nits", StringComparison.OrdinalIgnoreCase)
            && !bare.Equals("n/a", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The words after an Assumptions heading on the heading's own line, empty when the heading
    /// stands alone, or null when the line is not that heading at all.
    /// </summary>
    public static string? AssumptionsWordsOf(string line)
    {
        if (SectionOf(line) != Section.Assumptions)
        {
            return null;
        }

        var bare = WithoutListHeadingAndEmphasisMarks(line);

        return bare[AssumptionsHeading.Length..].Trim(' ', '\t', ':', '*', '-');
    }

    /// <summary>
    /// The assumption lines found in the text of a run's step files.
    /// </summary>
    public static IReadOnlyList<string> AssumptionsIn(IReadOnlyList<string> files)
    {
        var found = new List<string>();

        foreach (var line in files.SelectMany(file => file.Split('\n')))
        {
            if (AssumptionsWordsOf(line) is not { } said)
            {
                continue;
            }

            // "Assumptions: none" is the agent answering honestly, and is worth nothing to a
            // reviewer. Only an actual guess is worth carrying to the pull request.
            if (said.Length == 0
                || IsNone(said)
                || found.Contains(said, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            found.Add(said);
        }

        return found;
    }

    /// <summary>
    /// The scope observations a run's steps wrote under their own heading, gathered out of each
    /// step's file just as assumptions are.
    /// </summary>
    /// <remarks>
    /// A Review or a Fix writes what it noticed outside the card under <see cref="ScopeNoticeHeading"/>
    /// rather than blocking on it, and the tool carries those words to the pull request and files
    /// nothing. Each heading's lines are one notice, stripped of the heading and its decoration.
    /// </remarks>
    public static IReadOnlyList<string> ScopeNoticesIn(IReadOnlyList<string> files)
    {
        var notices = new List<string>();

        foreach (var file in files)
        {
            var lines = file.Replace("\r\n", "\n").Split('\n');
            var collecting = false;
            var current = new StringBuilder();

            foreach (var raw in lines)
            {
                var line = raw.Trim().TrimEnd('\r');
                var bare = WithoutListHeadingAndEmphasisMarks(line);

                if (SectionOf(line) == Section.Scope)
                {
                    Flush(current, notices);
                    collecting = true;

                    // The heading may carry the notice's first words on its own line.
                    current.Append(ScopeHeadingWords(bare));

                    continue;
                }

                if (!collecting)
                {
                    continue;
                }

                // Any other heading, or the FLAG line that closes a reply, ends the notice: a scope
                // observation sits under its own heading and nowhere else.
                if (SectionOf(line) != Section.None)
                {
                    Flush(current, notices);
                    collecting = false;

                    continue;
                }

                if (line.Length > 0)
                {
                    if (current.Length > 0)
                    {
                        current.Append(' ');
                    }

                    current.Append(bare);
                }
            }

            Flush(current, notices);
        }

        return notices;
    }

    /// <summary>
    /// A line without the decoration an agent puts around a label it was asked for: a bullet, a
    /// markdown heading, bold markers, or a combination.
    /// </summary>
    internal static string WithoutListHeadingAndEmphasisMarks(string line) =>
        line
            .Replace("**", "")
            .Replace("__", "")
            .TrimStart('-', '*', '#', '>', ' ', '\t')
            .Trim();

    /// <summary>
    /// Adds a collected notice to the list, unless it is empty, says there was none, or was already
    /// written in another round.
    /// </summary>
    private static void Flush(StringBuilder current, List<string> notices)
    {
        var notice = current.ToString().Trim();

        current.Clear();

        if (notice.Length == 0
            || IsNone(notice)
            || notices.Contains(notice, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        notices.Add(notice);
    }

    private static bool IsNone(string said)
    {
        var bare = said.Trim().TrimEnd('.', '!').Trim();

        return bare.Equals("none", StringComparison.OrdinalIgnoreCase)
            || bare.Equals("no assumptions", StringComparison.OrdinalIgnoreCase)
            || bare.Equals("nothing", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a bare line is the heading alone or the heading followed by its colon.</summary>
    private static bool OpensHeading(string bare, string heading) =>
        bare.Equals(heading, StringComparison.OrdinalIgnoreCase)
        || bare.StartsWith(heading + ":", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The words after a scope heading on the heading's own line, empty when the heading stands
    /// alone, or null when the line is not that heading at all.
    /// </summary>
    private static string? ScopeHeadingWords(string bare)
    {
        if (!bare.StartsWith(ScopeNoticeHeading, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rest = bare[ScopeNoticeHeading.Length..];

        // Only the heading itself, or the heading followed by its colon or full stop, is the
        // heading: a sentence that merely begins with the same words is not.
        if (rest.Length > 0 && rest[0] is not (':' or '.'))
        {
            return null;
        }

        return rest.TrimStart(':', '.', ' ').Trim();
    }
}
