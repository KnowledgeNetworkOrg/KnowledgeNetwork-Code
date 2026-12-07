namespace KnowledgeNetworkCode.Orchestration.Board;

/// <summary>
/// One card on the board.
/// <para>
/// A card is a projection of something GitHub already owns — an issue, a pull request, or a
/// draft item on the project. Nothing here is invented locally, so the board cannot drift out
/// of sync with GitHub: if the two disagree, GitHub is right by definition.
/// </para>
/// </summary>
public sealed record BoardCard
{
    /// <summary>
    /// The project item's node id. This is the handle needed to move or archive a card on
    /// GitHub, and it is distinct from the issue number — an issue can sit on several projects.
    /// </summary>
    public required string ItemId { get; init; }

    /// <summary>Issue or pull request number. Null for draft items, which exist only on the project.</summary>
    public int? Number { get; init; }

    public required string Title { get; init; }

    /// <summary>The login that owns the board this card sits on, so a start can find its project.</summary>
    public string? BoardOwner { get; init; }

    /// <summary>The board's number, beside <see cref="BoardOwner"/>.</summary>
    public int? BoardNumber { get; init; }

    /// <summary>OPEN / CLOSED / MERGED as GitHub reports it. Null for draft items.</summary>
    public string? State { get; init; }

    /// <summary>True when the card is a pull request rather than an issue.</summary>
    public bool IsPullRequest { get; init; }

    /// <summary>owner/name of the repository the card belongs to. Null for draft items.</summary>
    public string? Repository { get; init; }

    public string? Url { get; init; }

    /// <summary>
    /// When GitHub made the issue, pull request or draft, as GitHub's own ISO 8601 moment. Null
    /// for content this token cannot read.
    /// </summary>
    /// <remarks>Carried unchanged: the board sorts a column by it.</remarks>
    public string? CreatedAt { get; init; }

    /// <summary>
    /// When GitHub last updated it, as GitHub's own ISO 8601 moment. Null for content this token
    /// cannot read. Carried unchanged, as <see cref="CreatedAt"/>.
    /// </summary>
    public string? UpdatedAt { get; init; }

    /// <summary>
    /// When GitHub closed the issue or pull request, as GitHub's own ISO 8601 moment, or null
    /// while it is open (and for drafts). Carried unchanged: the Done column groups by it.
    /// </summary>
    public string? ClosedAt { get; init; }

    /// <summary>
    /// The kanban column, taken from the project's Status field. Null means the card is on the
    /// project but has not been placed in a column yet.
    /// </summary>
    public string? Status { get; init; }

    public string? Priority { get; init; }

    public string? Size { get; init; }

    public IReadOnlyList<BoardLabel> Labels { get; init; } = [];

    public IReadOnlyList<string> Assignees { get; init; } = [];
}

/// <summary>
/// One archived item on a project, read when the Done column's search opens so it can reach what
/// the board no longer shows. Only issues and pull requests carry a number and a link, so drafts
/// are left out.
/// </summary>
public sealed record ArchivedItem
{
    public required int Number { get; init; }

    public required string Title { get; init; }

    public required string Url { get; init; }

    public required string Repository { get; init; }

    /// <summary>OPEN / CLOSED / MERGED as GitHub reports it, so the host keeps the closed ones.</summary>
    public string? State { get; init; }
}

/// <summary>
/// A card's label, with its colour as GitHub has it. Labels differ per repository, so the board
/// can only colour them from what GitHub says.
/// </summary>
public sealed record BoardLabel(string Name, string? Color);

/// <summary>
/// One option of the project's Status field: the name a person reads, and the id GitHub needs.
/// </summary>
/// <remarks>
/// Both halves are necessary and neither substitutes for the other. A person chooses a column by
/// its name, because that is the only thing on screen; GitHub refuses to move a card unless it is
/// told the option's id. This pairing is where one becomes the other.
/// </remarks>
public sealed record BoardStatusOption(string Id, string Name);

/// <summary>One kanban column, named after an option of the project's Status field.</summary>
public sealed record BoardColumn
{
    public required string Name { get; init; }

    public required IReadOnlyList<BoardCard> Cards { get; init; }
}

/// <summary>
/// One project board the app can show, as the header's project menu needs it.
/// </summary>
public sealed record ProjectSummary
{
    /// <summary>The project's node id; the key the app remembers the shown board by.</summary>
    public required string Id { get; init; }

    public required string Title { get; init; }

    /// <summary>The login that owns it, which is the menu's heading.</summary>
    public string? Owner { get; init; }

    /// <summary>The project's number under its owner, which with the owner is how settings name a board.</summary>
    public int? Number { get; init; }

    /// <summary>The first view's layout, lower-cased: board, table or roadmap.</summary>
    public string? Layout { get; init; }

    /// <summary>The first repository linked to the project, when GitHub names one.</summary>
    public string? Repository { get; init; }

    /// <summary>How many of the project's items are open.</summary>
    public int Open { get; init; }
}

/// <summary>Where a project lives: the login that owns it and the number GitHub gives it.</summary>
public sealed record ProjectLocation(string Owner, int Number);

/// <summary>
/// A snapshot of a GitHub project board at a moment in time. Columns appear in the order the
/// project defines them, and empty columns are kept — an empty "Ready" column is information,
/// not something to hide.
/// </summary>
public sealed record ProjectBoard
{
    public required string ProjectId { get; init; }

    public required string Title { get; init; }

    /// <summary>The login that owns this board, so the header can find its project's profile.</summary>
    public string? Owner { get; init; }

    /// <summary>The board's number, beside <see cref="Owner"/>.</summary>
    public int? Number { get; init; }

    /// <summary>
    /// True when a project's committed shared file names this board. Only such a board has a
    /// column mapping, so only here does a card offer a run.
    /// </summary>
    public bool Configured { get; init; }

    /// <summary>
    /// The missing-branch sentence when this board belongs to a project whose picked branch GitHub
    /// says does not exist, otherwise null.
    /// </summary>
    public string? SettingsRefusal { get; init; }

    /// <summary>The project's own page on GitHub, as GitHub reports it.</summary>
    public string? Url { get; init; }

    /// <summary>
    /// How many items the project has archived. GitHub's own total, not a count of cards this tool
    /// read — archived cards never reach the board.
    /// </summary>
    public int ArchivedCount { get; init; }

    public required IReadOnlyList<BoardColumn> Columns { get; init; }

    public required DateTimeOffset FetchedAt { get; init; }

    /// <summary>
    /// The Status field itself, which is the handle needed to move a card. Null for a project with
    /// no Status field at all, which is a project this tool cannot draw as a kanban board.
    /// </summary>
    public string? StatusFieldId { get; init; }

    /// <summary>
    /// The Status field's options, in the order the project defines them — the full set of columns
    /// this board offers, including any with no cards in them.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="Columns"/>. Columns are what the board looks like and can include a
    /// status no longer offered by the field, kept so a renamed column never silently loses its
    /// cards. This is what a person may legitimately <em>choose</em>, which is what a settings page
    /// has to offer and what a write-back has to be checked against.
    /// </remarks>
    public IReadOnlyList<BoardStatusOption> StatusChoices { get; init; } = [];

    /// <summary>
    /// Just the names of <see cref="StatusChoices"/>, which is all anything drawing the board needs.
    /// </summary>
    public IReadOnlyList<string> StatusOptions => [.. StatusChoices.Select(choice => choice.Name)];

    /// <summary>
    /// GitHub's archived-items page for this project, or null when the project's address is unknown.
    /// </summary>
    /// <remarks>
    /// A person restores a card there, not here. If GitHub ever moves that page, this line is the
    /// only thing to change.
    /// </remarks>
    public string? ArchivedUrl => Url is { Length: > 0 } ? $"{Url.TrimEnd('/')}/archive" : null;

    /// <summary>Column shown for cards that are on the project but have no Status set.</summary>
    public const string NoStatusColumnName = "No Status";

    /// <summary>
    /// The name this board gives the column of cards with no Status: <see cref="NoStatusColumnName"/>
    /// unless one of <see cref="StatusOptions"/> has it, in any case.
    /// </summary>
    /// <remarks>
    /// Kept apart from every option because a column is chosen by name, so a shared one would draw
    /// the option's cards in both columns and let a drop into either set the option.
    /// </remarks>
    public string UnsetColumnName => UnsetColumnNameAmong(StatusOptions);

    /// <summary>The <see cref="UnsetColumnName"/> of a board with these options.</summary>
    public static string UnsetColumnNameAmong(IReadOnlyList<string> statusOptions)
    {
        var name = NoStatusColumnName;

        while (statusOptions.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            name += " (unset)";
        }

        return name;
    }
}
