using System.Globalization;
using System.Text;

namespace KnowledgeNetworkCode.Orchestration.Workspaces;

/// <summary>
/// Works out what a run's branch and folder are called.
/// </summary>
/// <remarks>
/// Public rather than hidden, because what a card's branch will be called is a fact worth knowing
/// before the run starts — for a message, a link, or a person looking for it by hand.
/// <para>
/// Two requirements pull against each other. A name should be <em>predictable</em>, so anyone
/// reading it knows which card it belongs to. It must also be <em>unique</em>, because running
/// the same card twice is normal. The answer is both: the card number and a slug of its title
/// make it readable, and a short unique id on the end makes a collision impossible.
/// </para>
/// </remarks>
public static class WorkspaceNames
{
    /// <summary>
    /// Long enough for a title to stay recognisable, short enough that the whole branch name
    /// still fits comfortably in a terminal and a pull request header.
    /// </summary>
    private const int MaxSlugLength = 40;

    /// <summary>Eight hex characters. Collisions are not a practical concern at this length.</summary>
    public static string NewId() => Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// The branch a run works on, of the form <c>run/28-give-each-run-its-own-copy-a3f21b9c</c>.
    /// </summary>
    /// <remarks>
    /// The <c>run/</c> prefix keeps machine-made branches in their own namespace, so a person
    /// listing branches can tell at a glance which ones a human made.
    /// </remarks>
    public static string Branch(int? cardNumber, string cardTitle, string id)
    {
        var card = Card(cardNumber);
        var slug = Slug(cardTitle);

        return slug.Length == 0 ? $"run/{card}-{id}" : $"run/{card}-{slug}-{id}";
    }

    /// <summary>
    /// The folder a run works in, of the form <c>28-a3f21b9c</c>.
    /// </summary>
    /// <remarks>
    /// Deliberately shorter than the branch name: it becomes the prefix of every path inside the
    /// checked-out repository, and Windows still refuses paths beyond 260 characters unless the
    /// machine has been told otherwise. A build failing because of where we put the folder would
    /// be a miserable thing to debug, so the readable part lives in the branch name instead,
    /// where nothing is nested underneath it.
    /// </remarks>
    public static string Folder(int? cardNumber, string id) => $"{Card(cardNumber)}-{id}";

    /// <summary>
    /// A title reduced to lowercase letters, digits and single dashes.
    /// </summary>
    /// <remarks>
    /// Conservative on purpose. Git rejects a surprising set of branch names — anything with
    /// <c>..</c>, <c>~</c>, <c>^</c>, <c>:</c>, a space, or a trailing <c>.lock</c> — and rather
    /// than encode those rules, this keeps only characters that were never in question.
    /// <para>
    /// A consequence: a title written in a non-Latin script reduces to nothing, and the branch is
    /// named by its card number alone. That is a worse name, not a broken one.
    /// </para>
    /// </remarks>
    public static string Slug(string? cardTitle)
    {
        if (string.IsNullOrWhiteSpace(cardTitle))
        {
            return "";
        }

        var builder = new StringBuilder(cardTitle.Length);
        var pendingDash = false;

        foreach (var character in cardTitle)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
                pendingDash = false;
            }
            else if (!pendingDash && builder.Length > 0)
            {
                builder.Append('-');
                pendingDash = true;
            }
        }

        var slug = builder.ToString().Trim('-');

        if (slug.Length <= MaxSlugLength)
        {
            return slug;
        }

        // Cut at a word boundary when there is one reasonably far in, so the name does not end
        // mid-word for no reason.
        slug = slug[..MaxSlugLength];
        var lastDash = slug.LastIndexOf('-');

        return (lastDash > MaxSlugLength / 2 ? slug[..lastDash] : slug).Trim('-');
    }

    private static string Card(int? cardNumber) =>
        cardNumber is { } number ? number.ToString(CultureInfo.InvariantCulture) : "draft";
}
