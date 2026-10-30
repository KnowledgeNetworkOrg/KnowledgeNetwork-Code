using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using KnowledgeNetwork.Orchestration.Board;
using KnowledgeNetwork.Orchestration.Git;
using KnowledgeNetwork.Orchestration.Profiles;
using KnowledgeNetwork.Orchestration.Startup;
using Microsoft.Extensions.Options;

namespace KnowledgeNetwork.Orchestration.Settings;

/// <summary>What a project is known by everywhere: its board owner and number.</summary>
public sealed record ProjectKey(string Owner, int Number);

/// <summary>Where a project's shared file was last read from.</summary>
public enum ProjectReadFrom
{
    Checkout,
    GitHub,
}

/// <summary>One project: a checkout and the board its shared settings name.</summary>
public sealed record ListedProject
{
    /// <summary>The checkout, as a full path.</summary>
    public required string Path { get; init; }

    /// <summary>The shared file this project reads its board from, named as the page shows it.</summary>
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

    /// <summary>The picked branch, else the copy's default branch, else null.</summary>
    public string? Branch { get; init; }

    public string? DefaultBranch { get; init; }

    public string? Commit { get; init; }

    public ProjectReadFrom ReadFrom { get; init; }

    /// <summary>When the copy was last read, or null when it came from the checkout.</summary>
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>Why the last read failed, or why the checkout is being read instead.</summary>
    public string? ReadProblem { get; init; }

    /// <summary>The text the board was read from, or null when there was none.</summary>
    public string? SharedText { get; init; }

    /// <summary>The picked branch when GitHub says it does not exist, else null.</summary>
    public string? MissingBranch { get; init; }

    /// <summary>The board the copy's earlier text names, and nothing else taken from it.</summary>
    public ProjectKey? EarlierBoard { get; init; }

    /// <summary>The profile the shared file names for the team, or null when it names none.</summary>
    public string? DefaultProfile { get; init; }

    /// <summary>The profile the personal file names for this person, or null when it names none.</summary>
    public string? ActiveProfile { get; init; }

    /// <summary>The person's own values for this project, or null when the personal file sets none.</summary>
    public HowARunGoes? Overrides { get; init; }

    /// <summary>The keys under <c>Overrides</c> this version does not read.</summary>
    public IReadOnlyList<string> OverrideUnreadKeys { get; init; } = [];

    /// <summary>Why the personal file could not be read, or null when it was.</summary>
    public string? OverridesProblem { get; init; }
}

/// <summary>A checkout's GitHub repository, or why it has none.</summary>
public sealed record ProjectRepository(string? Repository, string? Problem);

/// <summary>A value in a file that has no effect, with the file it sits in.</summary>
public sealed record IgnoredValue(string Key, string File, string Why);

/// <summary>What reading one project's picked branch from GitHub gave.</summary>
public sealed record PickedBranchRead(
    string Path,
    string? Picked,
    string Repository,
    string? DefaultBranch,
    string? BranchMissing,
    string? Failure);

/// <summary>Which projects this computer serves, and what each one's shared file says.</summary>
/// <remarks>
/// The list itself comes from configuration, which reloads when it is written. A project with a
/// GitHub repository reads its shared file from a copy of the branch this computer picks, and the
/// checkout otherwise.
/// </remarks>
public interface IListedProjects
{
    /// <summary>Every project, in the order the computer lists them. Empty when there is no project.</summary>
    IReadOnlyList<ListedProject> All { get; }

    /// <summary>Every value in a file that has no effect, with the file it sits in.</summary>
    IReadOnlyList<IgnoredValue> Ignored { get; }

    /// <summary>The projects a candidate computer list gives, read from disk and the copies now.</summary>
    IReadOnlyList<ListedProject> WithList(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks);

    /// <summary>Every ignored value a candidate computer list gives, read from disk now.</summary>
    IReadOnlyList<IgnoredValue> IgnoredIn(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks);

    /// <summary>The git checkout the running tool was started from, or null when it has none.</summary>
    string? ToolClone { get; }

    /// <summary>Whether the tool's own clone is the one project because the computer lists none.</summary>
    bool UsesToolClone { get; }

    /// <summary>The project whose key is the same board, or null when none is.</summary>
    ListedProject? Find(string owner, int projectNumber);

    /// <summary>
    /// Writes or removes the personal file's <c>ActiveProfile</c> for one project, keeping every
    /// other key. A file that cannot be read is refused and left as it is.
    /// </summary>
    Task<ListedProject> SetActiveProfileAsync(
        ListedProject project,
        string? name,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes or removes the personal file's <c>ActiveProfile</c> for one project, keeping every
    /// other key. A file that cannot be read is refused and left as it is.
    /// </summary>
    Task<ListedProject> SetActiveProfileAsync(
        string owner,
        int projectNumber,
        string? name,
        CancellationToken cancellationToken = default);

    /// <summary>The <see cref="ProjectRepository"/> read from the checkout's <c>origin</c> remote.</summary>
    Task<ProjectRepository> RepositoryAsync(
        ListedProject project,
        CancellationToken cancellationToken = default);

    /// <summary>The same-board sentences a candidate list would give.</summary>
    IReadOnlyList<string> ClashesIn(
        IEnumerable<string> paths,
        IReadOnlyList<PickedBranch> picks);

    /// <summary>
    /// Asks git for each candidate project's repository and reads its copy from GitHub now, for the
    /// projects that need it. Returns the results the save has to look at; never throws for GitHub.
    /// </summary>
    Task<IReadOnlyList<PickedBranchRead>> ReadAsync(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks,
        bool onlyMissing,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads each project's files when asked. The one answer to "which projects are there, and what
/// does each one's shared file say".
/// </summary>
/// <remarks>
/// A project with a GitHub repository reads its copy of the picked branch, so a change merged there
/// counts without a pull. A project with no GitHub remote, or one git has not been asked about, is
/// read from its checkout. The personal, user and computer files are always read from disk.
/// </remarks>
public sealed class ListedProjects(
    IOptionsMonitor<ComputerOptions> computer,
    IOptionsMonitor<HomeRepositoryOptions> homeRepository,
    UserFolder userFolder,
    IGitRunner git,
    SharedFileCopies copies,
    string startFolder) : IListedProjects
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
    };

    private readonly ConcurrentDictionary<string, ProjectRepository> repositories =
        new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ListedProject> All => Read(Paths(), Picks()).Projects;

    public IReadOnlyList<IgnoredValue> Ignored => Read(Paths(), Picks()).Ignored;

    public IReadOnlyList<ListedProject> WithList(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks) =>
        Read(ResolveList(homeRepositories), picks).Projects;

    public IReadOnlyList<IgnoredValue> IgnoredIn(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks) =>
        Read(ResolveList(homeRepositories), picks).Ignored;

    public string? ToolClone => FindClone(startFolder);

    public bool UsesToolClone =>
        computer.CurrentValue.HomeRepositories.Count == 0
        && string.IsNullOrWhiteSpace(homeRepository.CurrentValue.HomeRepository);

    public ListedProject? Find(string owner, int projectNumber) =>
        All.FirstOrDefault(project =>
            project.Key is not null && IsSameBoard(project.Entry!.Board, owner, projectNumber));

    public async Task<ListedProject> SetActiveProfileAsync(
        string owner,
        int projectNumber,
        string? name,
        CancellationToken cancellationToken = default)
    {
        var project = Find(owner, projectNumber)
            ?? throw new ArgumentException(
                $"There is no project {owner.Trim()} #{projectNumber} on this computer.");

        return await SetActiveProfileAsync(project, name, cancellationToken);
    }

    public async Task<ListedProject> SetActiveProfileAsync(
        ListedProject project,
        string? name,
        CancellationToken cancellationToken = default)
    {
        var root = ReadPersonalObject(project.PersonalFile);
        var active = Blank(name);

        RemoveKey(root, "ActiveProfile");

        if (active is not null)
        {
            root["ActiveProfile"] = JsonValue.Create(active);
        }

        await WritePersonalAsync(project.PersonalFile, root, cancellationToken);

        return project with { ActiveProfile = active };
    }

    public async Task<ProjectRepository> RepositoryAsync(
        ListedProject project,
        CancellationToken cancellationToken = default)
    {
        var key = Normalise(project.Path);

        // A missing path or one that is not a checkout already has its own sentence; asking git
        // there would only add a second problem for the page to show.
        if (!IsCheckout(project.Path))
        {
            return Remember(key, new ProjectRepository(null, null));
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

        return Remember(
            key,
            RepositoryFrom(origin) is { } repository
                ? new ProjectRepository(repository, null)
                : new ProjectRepository(null, NoRemoteSentence(project.Path)));
    }

    public IReadOnlyList<string> ClashesIn(
        IEnumerable<string> paths,
        IReadOnlyList<PickedBranch> picks)
    {
        var sentences = new List<string>();
        var seen = new List<(BoardOptions Board, string Path)>();

        foreach (var path in Resolve([.. paths]))
        {
            if (!IsCheckout(path))
            {
                continue;
            }

            var reading = ReadShared(path, PickFor(picks, path), ignored: null);

            if (reading.Entry is null)
            {
                continue;
            }

            var earlier = seen.FirstOrDefault(one =>
                IsSameBoard(one.Board, reading.Entry.Board.Owner, reading.Entry.Board.ProjectNumber));

            if (earlier.Board is not null)
            {
                sentences.Add(ClashSentence(earlier.Board, earlier.Path, path));
            }
            else
            {
                seen.Add((reading.Entry.Board, path));
            }
        }

        return sentences;
    }

    public async Task<IReadOnlyList<PickedBranchRead>> ReadAsync(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks,
        bool onlyMissing,
        CancellationToken cancellationToken = default)
    {
        var paths = ResolveList(homeRepositories);
        var byPath = paths
            .Select(path => (Path: path, Pick: PickFor(picks, path)))
            .ToList();

        // The stored list's copies are kept as well as the candidate's: a save may still be refused,
        // and the settings in force must not lose the copies they read from, or the earlier board
        // a refusing project is matched by.
        var stored = Picks();

        // A pick of the default branch is also kept as following it, so each project's default copy
        // stays too: a save that drops such a pick reads it at once.
        var listed = byPath.Select(one => one.Path).Concat(Paths()).ToList();

        copies.KeepOnly(byPath
            .Select(one => (one.Path, one.Pick))
            .Concat(Paths().Select(path => (path, PickFor(stored, path))))
            .Concat(listed.Select(path => (path, (string?)null))));

        // All at once: a gh call that cannot reach GitHub may take up to a minute.
        var results = await Task.WhenAll(
            byPath.Select(one => ReadOneAsync(one.Path, one.Pick, onlyMissing, cancellationToken)));

        return [.. results.OfType<PickedBranchRead>()];
    }

    private async Task<PickedBranchRead?> ReadOneAsync(
        string path,
        string? picked,
        bool onlyMissing,
        CancellationToken cancellationToken)
    {
        if (!IsCheckout(path))
        {
            return null;
        }

        var project = new ListedProject
        {
            Path = path,
            SharedFile = SharedFileIn(path),
            PersonalFile = PersonalFileIn(path),
        };

        var repository = await RepositoryAsync(project, cancellationToken);

        if (repository.Repository is null)
        {
            return null;
        }

        var existing = copies.Find(path, picked);

        // A copy is an answer from GitHub, so it already says whether the branch exists. "No such
        // branch" is asked again for a new pick, because a save that would be refused on it may
        // come after the branch was made. A stored pick is never asked again: its answer stops no
        // save, and an unrelated save must not wait on GitHub for it.
        if (onlyMissing
            && existing is not null
            && (existing.Answer != SharedFileAnswer.BranchGone || IsStored(path, picked)))
        {
            return new PickedBranchRead(
                path,
                picked,
                repository.Repository,
                existing.DefaultBranch,
                MissingSentence(existing, picked, repository.Repository),
                Failure: null);
        }

        var copy = await copies.ReadAsync(path, repository.Repository, picked, cancellationToken);

        return new PickedBranchRead(
            path,
            picked,
            repository.Repository,
            copy.DefaultBranch,
            MissingSentence(copy, picked, repository.Repository),
            copy.Answer == SharedFileAnswer.None ? copy.Failure : null);
    }

    private bool IsStored(string path, string? picked) =>
        Paths().Any(listed => SamePath(listed, path))
        && string.Equals(PickFor(Picks(), path), picked, StringComparison.Ordinal);

    private static string? MissingSentence(SharedFileCopy copy, string? picked, string repository) =>
        copy.Answer == SharedFileAnswer.BranchGone
            ? SharedFileCopies.MissingBranchSentence(picked ?? copy.Branch ?? "", repository)
            : null;

    private Reading Read(IReadOnlyList<string> paths, IReadOnlyList<PickedBranch> picks)
    {
        RequestBackgroundReads(paths, picks);

        var ignored = new List<IgnoredValue>();
        var projects = new List<ListedProject>();

        foreach (var path in paths)
        {
            if (!IsCheckout(path))
            {
                var personal = PersonalFileIn(path);
                var mine = ReadPersonalFile(personal);

                projects.Add(new ListedProject
                {
                    Path = path,
                    SharedFile = SharedFileIn(path),
                    PersonalFile = personal,
                    Problem = Directory.Exists(path)
                        ? $"{path} is not a git checkout on this computer."
                        : $"{path} is missing.",
                    ActiveProfile = mine.ActiveProfile,
                    Overrides = mine.Overrides,
                    OverrideUnreadKeys = mine.Unread,
                    OverridesProblem = mine.Problem,
                });

                continue;
            }

            projects.Add(ReadProject(path, PickFor(picks, path), ignored));
        }

        ReadRootIgnored(userFolder.SettingsFile, ignored);
        ReadRootIgnored(userFolder.ComputerFile, ignored);

        ApplyClashes(projects);

        return new Reading(projects, ignored);
    }

    private void RequestBackgroundReads(IReadOnlyList<string> paths, IReadOnlyList<PickedBranch> picks)
    {
        foreach (var path in paths)
        {
            if (!IsCheckout(path))
            {
                continue;
            }

            var repository = RepositoryFor(path);

            if (repository is not null)
            {
                copies.ReadInBackground(path, repository, PickFor(picks, path));
            }
        }
    }

    private ListedProject ReadProject(string path, string? picked, List<IgnoredValue> ignored)
    {
        var personal = PersonalFileIn(path);

        ReadIgnored(personal, [BoardOptions.SectionName, StatusMappingOptions.SectionName, "Boards"], ignored);
        ReadIgnored(
            personal,
            ["Runs", "Judge", "Computer", "DefaultProfile", HarnessOptions.SectionName],
            ignored);

        var shared = ReadShared(path, picked, ignored);
        var mine = ReadPersonalFile(personal);

        return new ListedProject
        {
            Path = path,
            SharedFile = shared.SharedFile,
            PersonalFile = personal,
            Entry = shared.Entry,
            Key = shared.Entry is null
                ? null
                : new ProjectKey(shared.Entry.Board.Owner.Trim(), shared.Entry.Board.ProjectNumber),
            Problem = shared.Problem,
            Branch = shared.Branch,
            DefaultBranch = shared.DefaultBranch,
            Commit = shared.Commit,
            ReadFrom = shared.ReadFrom,
            ReadAt = shared.ReadAt,
            ReadProblem = shared.ReadProblem,
            SharedText = shared.Text,
            MissingBranch = shared.MissingBranch,
            EarlierBoard = shared.EarlierBoard,
            DefaultProfile = ProfileName(shared.Text, "DefaultProfile"),
            ActiveProfile = mine.ActiveProfile,
            Overrides = mine.Overrides,
            OverrideUnreadKeys = mine.Unread,
            OverridesProblem = mine.Problem,
        };
    }

    private static PersonalReading ReadPersonalFile(string file)
    {
        if (!File.Exists(file))
        {
            return new PersonalReading(null, [], null, null);
        }

        using var document = Read(file);

        if (document is null || document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return new PersonalReading(null, [], null, PersonalProblem(file));
        }

        var active = Text(document.RootElement, "ActiveProfile");

        if (Property(document.RootElement, "Overrides") is not { } overrides)
        {
            return new PersonalReading(null, [], Blank(active), null);
        }

        var (values, unread) = HowARunGoes.Parse(overrides);

        return new PersonalReading(values, unread, Blank(active), null);
    }

    private static string PersonalProblem(string file) =>
        $"{file} could not be read, so your own settings for this project cannot be applied. "
        + "Fix or remove it.";

    private static string? ProfileName(string? text, string key)
    {
        if (text is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(text, ParseOptions);

            return Blank(Text(document.RootElement, key));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private SharedReading ReadShared(string path, string? picked, List<IgnoredValue>? ignored)
    {
        var repository = RepositoryFor(path);

        if (repository is null)
        {
            return ReadCheckout(path, ignored);
        }

        var copy = copies.Find(path, picked);

        if (copy is null)
        {
            var checkout = ReadCheckout(path, ignored);
            var record = copies.FindAny(path, picked);

            var reason = copies.UnderWay(path, picked)
                ? "The first read has not finished."
                : record?.FailureNotFound == true
                    ? $"GitHub has no repository {repository} that this account can see."
                    : record?.Failure ?? "The first read has not finished.";

            return checkout with
            {
                ReadProblem = $"{repository} could not be read on GitHub, so its board is read from "
                              + $"the checkout at {path} until it can. {reason}",
            };
        }

        var name = $"{repository} at {copy.Branch}: .kncode/settings.json";

        var reading = new SharedReading(
            Entry: null,
            SharedFile: name,
            Problem: null,
            Text: copy.Answer == SharedFileAnswer.Text ? copy.Text : null,
            ReadFrom: ProjectReadFrom.GitHub,
            Branch: picked ?? copy.DefaultBranch,
            DefaultBranch: copy.DefaultBranch,
            Commit: copy.Commit,
            ReadAt: copy.ReadAt,
            ReadProblem: copy.Failure is { } failure
                ? $"The last try to read it again failed: {failure}"
                : null,
            MissingBranch: null,
            EarlierBoard: EarlierBoardOf(copy.EarlierText));

        return copy.Answer switch
        {
            SharedFileAnswer.BranchGone => reading with
            {
                Problem = SharedFileCopies.MissingBranchSentence(
                    picked ?? copy.Branch ?? "", repository),
                MissingBranch = picked ?? copy.Branch,
            },
            SharedFileAnswer.NoFile => reading with
            {
                Problem = $"There is no .kncode/settings.json on {copy.Branch ?? "the default branch"} "
                          + $"of {repository}. Commit the board and its column mapping there.",
            },
            SharedFileAnswer.Unreadable => reading with
            {
                Problem = $"The .kncode/settings.json on {copy.Branch ?? "the default branch"} of "
                          + $"{repository} could not be read. Fix it there, or commit the board and "
                          + "its column mapping in that file.",
            },
            SharedFileAnswer.Text => ReadSharedText(repository, copy, ignored, reading),
            _ => reading,
        };
    }

    private SharedReading ReadSharedText(
        string repository,
        SharedFileCopy copy,
        List<IgnoredValue>? ignored,
        SharedReading reading)
    {
        var name = $"{repository} at {copy.Branch}: .kncode/settings.json";

        ReadIgnoredText(
            copy.Text!,
            ["Runs", "Judge", "Computer", "ActiveProfile", "Overrides", HarnessOptions.SectionName],
            name,
            ignored);

        var (entry, parsed) = ParseEntry(copy.Text!);

        if (!parsed)
        {
            return reading with
            {
                Problem = $"The .kncode/settings.json on {copy.Branch ?? "the default branch"} of "
                          + $"{repository} could not be read. Fix it there, or commit the board and "
                          + "its column mapping in that file.",
            };
        }

        return entry is null
            ? reading with
            {
                Problem = $"{name} names no board. Commit the board and its column mapping in that file.",
            }
            : reading with { Entry = entry };
    }

    private SharedReading ReadCheckout(string path, List<IgnoredValue>? ignored)
    {
        var shared = SharedFileIn(path);

        var reading = new SharedReading(
            Entry: null,
            SharedFile: shared,
            Problem: null,
            Text: null,
            ReadFrom: ProjectReadFrom.Checkout,
            Branch: null,
            DefaultBranch: null,
            Commit: null,
            ReadAt: null,
            ReadProblem: null,
            MissingBranch: null,
            EarlierBoard: null);

        if (!File.Exists(shared))
        {
            return reading with
            {
                Problem = $"There is no {shared}. Commit the board and its column mapping in that file.",
            };
        }

        using var document = Read(shared);

        if (document is null)
        {
            return reading with
            {
                Problem = $"{shared} could not be read. Fix it, or commit the board and its column "
                          + "mapping in that file.",
            };
        }

        var text = document.RootElement.GetRawText();

        ReadIgnored(
            shared,
            ["Runs", "Judge", "Computer", "ActiveProfile", "Overrides", HarnessOptions.SectionName],
            ignored);

        var entry = ReadEntry(document);

        return reading with
        {
            Text = text,
            Entry = entry,
            Problem = entry is null
                ? $"{shared} names no board. Commit the board and its column mapping in that file."
                : null,
        };
    }

    private static (BoardEntry? Entry, bool Parsed) ParseEntry(string text)
    {
        try
        {
            using var document = JsonDocument.Parse(text, ParseOptions);

            return (ReadEntry(document), true);
        }
        catch (JsonException)
        {
            return (null, false);
        }
    }

    private static BoardEntry? ReadEntry(JsonDocument document)
    {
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

    private static ProjectKey? EarlierBoardOf(string? text)
    {
        if (text is null)
        {
            return null;
        }

        return ParseEntry(text).Entry is { } entry
            ? new ProjectKey(entry.Board.Owner.Trim(), entry.Board.ProjectNumber)
            : null;
    }

    private IReadOnlyList<string> Paths()
    {
        var repositories = computer.CurrentValue.HomeRepositories;

        return repositories.Count > 0 ? Resolve(repositories) : DefaultPaths();
    }

    private IReadOnlyList<PickedBranch> Picks() => computer.CurrentValue.PickedBranches;

    private IReadOnlyList<string> DefaultPaths()
    {
        var single = homeRepository.CurrentValue.HomeRepository;

        if (!string.IsNullOrWhiteSpace(single))
        {
            return [Normalise(single)];
        }

        return FindClone(startFolder) is { } clone ? [clone] : [];
    }

    private static IReadOnlyList<string> Resolve(IEnumerable<string> paths) =>
        [.. paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(Normalise)];

    private IReadOnlyList<string> ResolveList(IReadOnlyList<string> paths) =>
        paths.Count > 0 ? Resolve(paths) : DefaultPaths();

    private static string? PickFor(IReadOnlyList<PickedBranch> picks, string path) =>
        picks
            .Where(pick => SamePath(pick.Path, path))
            .Select(pick => pick.Branch)
            .FirstOrDefault(branch => !string.IsNullOrWhiteSpace(branch));

    private static bool SamePath(string one, string other) =>
        Normalise(one).Equals(Normalise(other), StringComparison.OrdinalIgnoreCase);

    private static string Normalise(string path) =>
        System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path.Trim()));

    private ProjectRepository Remember(string key, ProjectRepository answer)
    {
        repositories[key] = answer;

        return answer;
    }

    private string? RepositoryFor(string path) =>
        repositories.TryGetValue(Normalise(path), out var answer) ? answer.Repository : null;

    private void ReadRootIgnored(string file, List<IgnoredValue> ignored)
    {
        ReadIgnored(
            file,
            [
                BoardOptions.SectionName,
                StatusMappingOptions.SectionName,
                "Boards",
                "DefaultProfile",
                "ActiveProfile",
                "Overrides",
            ],
            ignored);
    }

    private static void ReadIgnored(
        string file,
        IReadOnlyList<string> keys,
        List<IgnoredValue>? ignored)
    {
        if (ignored is null || !File.Exists(file))
        {
            return;
        }

        using var document = Read(file);

        if (document is null)
        {
            return;
        }

        ReadIgnoredText(document.RootElement.GetRawText(), keys, file, ignored);
    }

    private static void ReadIgnoredText(
        string text,
        IReadOnlyList<string> keys,
        string file,
        List<IgnoredValue>? ignored)
    {
        if (ignored is null)
        {
            return;
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(text, ParseOptions);
        }
        catch (JsonException)
        {
            return;
        }

        using (document)
        {
            foreach (var key in keys)
            {
                if (Property(document.RootElement, key) is null)
                {
                    continue;
                }

                ignored.Add(new IgnoredValue(key, file, WhyIgnored(key)));
            }
        }
    }

    private static string WhyIgnored(string key) => key switch
    {
        "Runs" or "Judge" or "Computer" or HarnessOptions.SectionName =>
            "These settings are read from the user and computer files, not from a project's file.",
        "DefaultProfile" =>
            "The team's default profile is named in the project's shared .kncode/settings.json.",
        "ActiveProfile" =>
            "The active profile is named in the project's personal .kncode/settings.local.json.",
        "Overrides" =>
            "A person's own values are set in the project's personal .kncode/settings.local.json.",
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

    private static bool IsSameBoard(BoardOptions board, string owner, int projectNumber) =>
        board.ProjectNumber == projectNumber
        && string.Equals(board.Owner.Trim(), owner.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string ClashSentence(BoardOptions board, string first, string second) =>
        $"{board.Owner.Trim()} #{board.ProjectNumber} is named by two projects, {first} and {second}. "
        + "A board can belong to one project, because it has one column mapping. "
        + "The second is left out until one of them changes.";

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

    private static JsonObject ReadPersonalObject(string file)
    {
        if (!File.Exists(file))
        {
            return new JsonObject();
        }

        try
        {
            return JsonNode.Parse(File.ReadAllText(file), documentOptions: ParseOptions) as JsonObject
                ?? throw new ArgumentException(PersonalProblem(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new ArgumentException(PersonalProblem(file), ex);
        }
    }

    private static async Task WritePersonalAsync(
        string file,
        JsonObject root,
        CancellationToken cancellationToken)
    {
        var folder = System.IO.Path.GetDirectoryName(file);

        try
        {
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            var temporary = file + ".writing";

            await File.WriteAllTextAsync(temporary, root.ToJsonString(Format), cancellationToken);
            File.Move(temporary, file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SettingsWriteException(file, ex);
        }
    }

    private static void RemoveKey(JsonObject root, string name)
    {
        foreach (var key in root.Select(property => property.Key).ToList())
        {
            if (key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                root.Remove(key);
            }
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

    private sealed record PersonalReading(
        HowARunGoes? Overrides,
        IReadOnlyList<string> Unread,
        string? ActiveProfile,
        string? Problem);

    private sealed record SharedReading(
        BoardEntry? Entry,
        string SharedFile,
        string? Problem,
        string? Text,
        ProjectReadFrom ReadFrom,
        string? Branch,
        string? DefaultBranch,
        string? Commit,
        DateTimeOffset? ReadAt,
        string? ReadProblem,
        string? MissingBranch,
        ProjectKey? EarlierBoard);
}
