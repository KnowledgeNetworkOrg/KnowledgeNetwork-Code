using System.Text.Json;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>What a project is known by everywhere: its board owner and number.</summary>
public sealed record ProjectKey(string Owner, int Number);

/// <summary>One project: a checkout and the board its shared settings name.</summary>
public sealed record ListedProject
{
    /// <summary>The checkout, as a full path.</summary>
    public required string Path { get; init; }

    /// <summary>The committed settings file this project reads its board from.</summary>
    public required string SharedFile { get; init; }

    /// <summary>This checkout's personal settings file, which is never committed.</summary>
    public required string PersonalFile { get; init; }

    /// <summary>The board and mapping, or null when the shared file names no board.</summary>
    public BoardEntry? Entry { get; init; }

    /// <summary>The key when this project is listed, or null when it has no board or is left out.</summary>
    public ProjectKey? Key { get; init; }

    /// <summary>Why there is no board, in a sentence a person reads.</summary>
    public string? Problem { get; init; }

    /// <summary>The same-board sentence when this project is left out, otherwise null.</summary>
    public string? Clash { get; init; }
}

/// <summary>A checkout's GitHub repository, or why it has none.</summary>
public sealed record ProjectRepository(string? Repository, string? Problem);

/// <summary>A value in a file that has no effect, with the file it sits in.</summary>
public sealed record IgnoredValue(string Key, string File, string Why);

/// <summary>Which projects this computer serves, and what each one's shared file says.</summary>
public interface IListedProjects
{
    /// <summary>Every project, in the order the computer lists them. Empty when there is no project.</summary>
    IReadOnlyList<ListedProject> All { get; }

    /// <summary>Every value in a file that has no effect, with the file it sits in.</summary>
    IReadOnlyList<IgnoredValue> Ignored { get; }

    /// <summary>
    /// The projects a candidate computer list gives, read from disk now. Used after a save, before
    /// the reload of the computer file reaches the options this list otherwise reads.
    /// </summary>
    IReadOnlyList<ListedProject> WithList(IReadOnlyList<string> homeRepositories);

    /// <summary>Every ignored value a candidate computer list gives, read from disk now.</summary>
    IReadOnlyList<IgnoredValue> IgnoredIn(IReadOnlyList<string> homeRepositories);

    /// <summary>The git checkout the running tool was started from, or null when it has none.</summary>
    string? ToolClone { get; }

    /// <summary>Whether the tool's own clone is the one project because the computer lists none.</summary>
    bool UsesToolClone { get; }

    /// <summary>The project whose key is the same board, or null when none is.</summary>
    ListedProject? Find(string owner, int projectNumber);

    /// <summary>The <see cref="ProjectRepository"/> read from the checkout's <c>origin</c> remote.</summary>
    Task<ProjectRepository> RepositoryAsync(
        ListedProject project,
        CancellationToken cancellationToken = default);

    /// <summary>The same-board sentences a candidate list would give.</summary>
    IReadOnlyList<string> ClashesIn(IEnumerable<string> paths);
}

/// <summary>
/// Reads each project's files from disk when asked. The one answer to "which projects are there,
/// and what does each one's shared file say".
/// </summary>
/// <remarks>
/// A project's files are small, so nothing is cached: a change pulled into a checkout counts from
/// the next ask. The list itself comes from configuration, which reloads when it is written.
/// </remarks>
public sealed class ListedProjects(
    IOptionsMonitor<ComputerOptions> computer,
    IOptionsMonitor<HomeRepositoryOptions> homeRepository,
    UserFolder userFolder,
    IGitRunner git,
    string startFolder) : IListedProjects
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public IReadOnlyList<ListedProject> All => ReadAll(Paths()).Projects;

    public IReadOnlyList<IgnoredValue> Ignored => ReadAll(Paths()).Ignored;

    public IReadOnlyList<ListedProject> WithList(IReadOnlyList<string> homeRepositories) =>
        ReadAll(homeRepositories.Count > 0 ? Normalise(homeRepositories) : DefaultPaths()).Projects;

    public IReadOnlyList<IgnoredValue> IgnoredIn(IReadOnlyList<string> homeRepositories) =>
        ReadAll(homeRepositories.Count > 0 ? Normalise(homeRepositories) : DefaultPaths()).Ignored;

    public string? ToolClone => FindClone(startFolder);

    public bool UsesToolClone =>
        computer.CurrentValue.HomeRepositories.Count == 0
        && string.IsNullOrWhiteSpace(homeRepository.CurrentValue.HomeRepository);

    public ListedProject? Find(string owner, int projectNumber) =>
        All.FirstOrDefault(project =>
            project.Key is not null && IsSameBoard(project.Entry!.Board, owner, projectNumber));

    public async Task<ProjectRepository> RepositoryAsync(
        ListedProject project,
        CancellationToken cancellationToken = default)
    {
        // A missing path or one that is not a checkout already has its own sentence; asking git
        // there would only add a second problem for the page to show.
        if (!IsCheckout(project.Path))
        {
            return new ProjectRepository(null, null);
        }

        string? origin = null;

        try
        {
            var result = await git.TryRunAsync(
                project.Path,
                ["remote", "get-url", "origin"],
                cancellationToken: cancellationToken);

            if (result.Succeeded)
            {
                origin = result.StandardOutput.Trim();
            }
        }
        catch (GitCommandException)
        {
            origin = null;
        }

        return RepositoryFrom(origin) is { } repository
            ? new ProjectRepository(repository, null)
            : new ProjectRepository(null, NoRemoteSentence(project.Path));
    }

    public IReadOnlyList<string> ClashesIn(IEnumerable<string> paths) =>
        Clashes([.. paths.Select(System.IO.Path.GetFullPath)]);

    private Reading ReadAll(IReadOnlyList<string> listedPaths)
    {
        var ignored = new List<IgnoredValue>();
        var projects = new List<ListedProject>();

        foreach (var path in listedPaths)
        {
            if (!IsCheckout(path))
            {
                projects.Add(new ListedProject
                {
                    Path = path,
                    SharedFile = SharedFileIn(path),
                    PersonalFile = PersonalFileIn(path),
                    Problem = Directory.Exists(path)
                        ? $"{path} is not a git checkout on this computer."
                        : $"{path} is missing.",
                });

                continue;
            }

            projects.Add(ReadProject(path, ignored));
        }

        ReadRootIgnored(userFolder.SettingsFile, ignored);
        ReadRootIgnored(userFolder.ComputerFile, ignored);

        ApplyClashes(projects);

        return new Reading(projects, ignored);
    }

    private IReadOnlyList<string> Paths()
    {
        var repositories = computer.CurrentValue.HomeRepositories;

        return repositories.Count > 0 ? Normalise(repositories) : DefaultPaths();
    }

    private IReadOnlyList<string> DefaultPaths()
    {
        var single = homeRepository.CurrentValue.HomeRepository;

        if (!string.IsNullOrWhiteSpace(single))
        {
            return [System.IO.Path.GetFullPath(single)];
        }

        return FindClone(startFolder) is { } clone ? [clone] : [];
    }

    private static IReadOnlyList<string> Normalise(IEnumerable<string> paths) =>
        [.. paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => System.IO.Path.GetFullPath(path))];

    private ListedProject ReadProject(string path, List<IgnoredValue> ignored)
    {
        var shared = SharedFileIn(path);
        var personal = PersonalFileIn(path);
        var entry = ReadEntry(shared, ignored, out var unreadable);

        ReadIgnored(
            personal,
            [
                BoardOptions.SectionName,
                StatusMappingOptions.SectionName,
                "Boards",
                "Runs",
                "Judge",
                "Computer",
            ],
            ignored);

        return new ListedProject
        {
            Path = path,
            SharedFile = shared,
            PersonalFile = personal,
            Entry = entry,
            Key = entry is null ? null : new ProjectKey(entry.Board.Owner.Trim(), entry.Board.ProjectNumber),
            Problem = entry is null ? NoBoardSentence(shared, unreadable) : null,
        };
    }

    private static BoardEntry? ReadEntry(
        string shared,
        List<IgnoredValue> ignored,
        out bool unreadable)
    {
        unreadable = false;

        if (!File.Exists(shared))
        {
            return null;
        }

        using var document = Read(shared);

        if (document is null)
        {
            unreadable = true;

            return null;
        }

        ReadIgnored(shared, ["Runs", "Judge", "Computer"], ignored);

        if (Section(document.RootElement, BoardOptions.SectionName) is not { } board)
        {
            return null;
        }

        var owner = Text(board, nameof(BoardOptions.Owner))?.Trim() ?? "";
        var number = Number(board, nameof(BoardOptions.ProjectNumber));

        if (owner.Length == 0 || number <= 0)
        {
            return null;
        }

        var mapping = new StatusMappingOptions();

        if (Section(document.RootElement, StatusMappingOptions.SectionName) is { } statusMapping)
        {
            mapping = new StatusMappingOptions
            {
                RunStarted = Text(statusMapping, nameof(StatusMappingOptions.RunStarted)),
                PullRequestOpened = Text(statusMapping, nameof(StatusMappingOptions.PullRequestOpened)),
                PullRequestMerged = Text(statusMapping, nameof(StatusMappingOptions.PullRequestMerged)),
                RunFailed = Text(statusMapping, nameof(StatusMappingOptions.RunFailed)),
            }.Clean();
        }

        return new BoardEntry
        {
            Board = new BoardOptions { Owner = owner, ProjectNumber = number },
            StatusMapping = mapping,
        };
    }

    /// <summary>
    /// A <c>Board</c>, <c>StatusMapping</c> or <c>Boards</c> in these files has no effect: the board
    /// and its mapping are read only from a project's shared file.
    /// </summary>
    private void ReadRootIgnored(string file, List<IgnoredValue> ignored)
    {
        ReadIgnored(
            file,
            [BoardOptions.SectionName, StatusMappingOptions.SectionName, "Boards"],
            ignored);
    }

    private static void ReadIgnored(string file, IReadOnlyList<string> keys, List<IgnoredValue> ignored)
    {
        if (!File.Exists(file))
        {
            return;
        }

        using var document = Read(file);

        if (document is null)
        {
            return;
        }

        foreach (var key in keys)
        {
            if (Property(document.RootElement, key) is null)
            {
                continue;
            }

            ignored.Add(new IgnoredValue(key, file, WhyIgnored(key)));
        }
    }

    private static string WhyIgnored(string key) => key switch
    {
        "Runs" or "Judge" or "Computer" =>
            "Computer-wide settings are read from the user and computer files, not from a project's file.",
        _ => "The board and its column mapping are read only from each project's .kncode/settings.json.",
    };

    private static void ApplyClashes(List<ListedProject> projects)
    {
        for (var i = 0; i < projects.Count; i++)
        {
            var first = projects[i];

            if (first.Entry is null || first.Key is null)
            {
                continue;
            }

            for (var j = i + 1; j < projects.Count; j++)
            {
                var second = projects[j];

                if (second.Entry is null || second.Clash is not null)
                {
                    continue;
                }

                if (IsSameBoard(first.Entry.Board, second.Entry.Board.Owner, second.Entry.Board.ProjectNumber))
                {
                    projects[j] = second with
                    {
                        Key = null,
                        Clash = ClashSentence(first.Entry.Board, first.Path, second.Path),
                    };
                }
            }
        }
    }

    private static IReadOnlyList<string> Clashes(IReadOnlyList<string> paths)
    {
        var sentences = new List<string>();
        var seen = new List<(BoardOptions Board, string Path)>();

        foreach (var path in paths)
        {
            if (!IsCheckout(path))
            {
                continue;
            }

            var entry = ReadEntry(SharedFileIn(path), [], out _);

            if (entry is null)
            {
                continue;
            }

            var earlier = seen.FirstOrDefault(one =>
                IsSameBoard(one.Board, entry.Board.Owner, entry.Board.ProjectNumber));

            if (earlier.Board is not null)
            {
                sentences.Add(ClashSentence(earlier.Board, earlier.Path, path));
            }
            else
            {
                seen.Add((entry.Board, path));
            }
        }

        return sentences;
    }

    private static bool IsSameBoard(BoardOptions board, string owner, int projectNumber) =>
        board.ProjectNumber == projectNumber
        && string.Equals(board.Owner.Trim(), owner.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string ClashSentence(BoardOptions board, string first, string second) =>
        $"{board.Owner.Trim()} #{board.ProjectNumber} is named by two projects, {first} and {second}. "
        + "A board can belong to one project, because it has one column mapping. "
        + "The second is left out until one of them changes.";

    private static string NoBoardSentence(string shared, bool unreadable) => unreadable
        ? $"{shared} could not be read. Fix it, or commit the board and its column mapping in that file."
        : File.Exists(shared)
            ? $"{shared} names no board. Commit the board and its column mapping in that file."
            : $"There is no {shared}. Commit the board and its column mapping in that file.";

    private static string NoRemoteSentence(string path) =>
        $"{path} has no GitHub remote named origin, so its profiles cannot be read.";

    private static string? RepositoryFrom(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return null;
        }

        const string ssh = "git@github.com:";

        if (origin.StartsWith(ssh, StringComparison.OrdinalIgnoreCase))
        {
            return TrimGit(origin[ssh.Length..]);
        }

        if (Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri)
            && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return TrimGit(uri.AbsolutePath.Trim('/'));
        }

        return null;
    }

    private static string? TrimGit(string path)
    {
        var trimmed = path.Trim().Trim('/');

        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return trimmed.Count(one => one == '/') == 1 && !trimmed.StartsWith('/') && !trimmed.EndsWith('/')
            ? trimmed
            : null;
    }

    private static string? FindClone(string start)
    {
        var folder = new DirectoryInfo(start);

        while (folder is not null)
        {
            var git = System.IO.Path.Combine(folder.FullName, ".git");

            if (Directory.Exists(git) || File.Exists(git))
            {
                return folder.FullName;
            }

            folder = folder.Parent;
        }

        return null;
    }

    private static bool IsCheckout(string path)
    {
        if (!Directory.Exists(path))
        {
            return false;
        }

        var git = System.IO.Path.Combine(path, ".git");

        return Directory.Exists(git) || File.Exists(git);
    }

    private static string SharedFileIn(string path) =>
        System.IO.Path.Combine(path, ".kncode", "settings.json");

    private static string PersonalFileIn(string path) =>
        System.IO.Path.Combine(path, ".kncode", "settings.local.json");

    private static JsonDocument? Read(string file)
    {
        try
        {
            return JsonDocument.Parse(File.ReadAllText(file), ParseOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Section(JsonElement root, string name)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value.ValueKind == JsonValueKind.Object ? property.Value : null;
            }
        }

        return null;
    }

    private static string? Text(JsonElement section, string name) =>
        Property(section, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int Number(JsonElement section, string name)
    {
        if (Property(section, name) is not { } value)
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String
               && int.TryParse(value.GetString(), out number)
            ? number
            : 0;
    }

    private static JsonElement? Property(JsonElement section, string name)
    {
        if (section.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in section.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value;
            }
        }

        return null;
    }

    private sealed record Reading(IReadOnlyList<ListedProject> Projects, IReadOnlyList<IgnoredValue> Ignored);
}
