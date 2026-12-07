using System.Text.RegularExpressions;

namespace KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;

/// <summary>How freely a run's agent may change a file (ADR-010, addendum of 2026-10-13).</summary>
public enum FileTier
{
    /// <summary>Anything the list does not name: a run changes it as the card needs.</summary>
    Free,

    /// <summary>A run may change it only when the card names the file.</summary>
    NamedByCard,

    /// <summary>A run never changes it until a person presses Allow.</summary>
    Locked,
}

/// <summary>
/// The repository's list of locked files, read from <see cref="ListPath"/>, and which of a step's
/// changed files it holds for a person.
/// </summary>
/// <remarks>
/// Only decides. Reading the list out of a commit and the changed paths out of the working copy is
/// <see cref="LockedFilesGuard"/>'s. A repository without the file has no locked files.
/// <para>
/// One pattern a line, under a <c>[locked]</c> or a <c>[named by the card]</c> heading. <c>*</c>
/// matches within a folder, <c>**</c> across folders, and a pattern ending in <c>/</c> is the whole
/// folder. A line starting with <c>#</c> is a comment. When a path matches both, it is locked.
/// </para>
/// </remarks>
public sealed class LockedFiles
{
    /// <summary>
    /// Inside the tool's own folder, so every repository the tool runs against keeps it in one known
    /// place. It is not bookkeeping: the guard reads changes to it like any other file.
    /// </summary>
    public const string ListPath = RunRecordFile.Folder + "/locked-files";

    public static readonly LockedFiles None = new([], []);

    private readonly IReadOnlyList<Regex> _locked;
    private readonly IReadOnlyList<Regex> _namedByCard;

    private LockedFiles(IReadOnlyList<Regex> locked, IReadOnlyList<Regex> namedByCard)
    {
        _locked = locked;
        _namedByCard = namedByCard;
    }

    /// <summary>The list as the file spells it. Lines before any heading, and under an unknown one, are ignored.</summary>
    public static LockedFiles Parse(string text)
    {
        var locked = new List<Regex>();
        var namedByCard = new List<Regex>();
        List<Regex>? section = null;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim().ToLowerInvariant() switch
                {
                    "locked" => locked,
                    "named by the card" => namedByCard,
                    _ => null,
                };

                continue;
            }

            section?.Add(PatternOf(line));
        }

        return new LockedFiles(locked, namedByCard);
    }

    public bool IsEmpty => _locked.Count == 0 && _namedByCard.Count == 0;

    /// <param name="path">Relative to the repository's root, with forward slashes, as git prints it.</param>
    public FileTier TierOf(string path) =>
        path == ListPath || _locked.Any(pattern => pattern.IsMatch(path)) ? FileTier.Locked
        : _namedByCard.Any(pattern => pattern.IsMatch(path)) ? FileTier.NamedByCard
        : FileTier.Free;

    /// <summary>
    /// The changed paths a person must allow before the run keeps them: every locked one, and every
    /// one named by the card that the card does not name. In the order given.
    /// </summary>
    /// <remarks>
    /// The list file itself is always locked, once it exists, so a run cannot unlock a file by
    /// editing the list in the same change.
    /// </remarks>
    /// <param name="card">The card's title and words, which may name a file by its path or by its name.</param>
    public IReadOnlyList<string> Held(IEnumerable<string> changed, string card) =>
        changed
            .Where(path => TierOf(path) switch
            {
                FileTier.Locked => true,
                FileTier.NamedByCard => !Names(card, path),
                _ => false,
            })
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>Whether the card names a file, by its whole path or by its name, as a word of its own.</summary>
    public static bool Names(string card, string path)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];

        return Mentions(card, path) || Mentions(card, name);
    }

    private static bool Mentions(string text, string word)
    {
        if (word.Length == 0)
        {
            return false;
        }

        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
        {
            var end = at + word.Length;
            var before = at == 0 ? ' ' : text[at - 1];
            var after = end >= text.Length ? ' ' : text[end];

            // A file's name inside a longer one is not that file: "Rules.cs" is not named by
            // "LoopRules.cs", nor "appsettings.json" by "appsettings.json.bak". A full stop that
            // ends the sentence does not make the name go on.
            var goesOn = IsPartOfAName(after) && !(after == '.' && EndsASentence(text, end));

            if (!IsPartOfAName(before) && !goesOn)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsPartOfAName(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '/' or '\\';

    /// <summary>A full stop after the name and then nothing, or a space: the sentence ends, the name does not go on.</summary>
    private static bool EndsASentence(string text, int dot) => dot + 1 >= text.Length || char.IsWhiteSpace(text[dot + 1]);

    private static Regex PatternOf(string pattern)
    {
        var folder = pattern.EndsWith('/');
        var body = pattern.TrimStart('/').TrimEnd('/');
        var regex = new System.Text.StringBuilder("^");

        for (var at = 0; at < body.Length; at++)
        {
            var c = body[at];

            if (c == '*' && at + 1 < body.Length && body[at + 1] == '*')
            {
                var slash = at + 2 < body.Length && body[at + 2] == '/';

                regex.Append(slash ? "(?:.*/)?" : ".*");
                at += slash ? 2 : 1;
            }
            else if (c == '*')
            {
                regex.Append("[^/]*");
            }
            else if (c == '?')
            {
                regex.Append("[^/]");
            }
            else
            {
                regex.Append(Regex.Escape(c.ToString()));
            }
        }

        regex.Append(folder ? "/.*$" : "$");

        return new Regex(regex.ToString(), RegexOptions.CultureInvariant);
    }
}
