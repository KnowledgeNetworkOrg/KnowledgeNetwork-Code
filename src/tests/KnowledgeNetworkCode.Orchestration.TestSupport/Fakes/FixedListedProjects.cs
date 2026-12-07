using KnowledgeNetworkCode.Orchestration.Settings;

namespace KnowledgeNetworkCode.Orchestration.TestSupport.Fakes;

/// <summary>The projects a test starts from, without touching disk or git.</summary>
internal sealed class FixedListedProjects(params ListedProject[] projects) : IListedProjects
{
    public IReadOnlyList<ListedProject> All => projects;

    public IReadOnlyList<IgnoredValue> Ignored => [];

    public IReadOnlyList<ListedProject> WithList(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks) => projects;

    public IReadOnlyList<IgnoredValue> IgnoredIn(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks) => [];

    public string? ToolClone => null;

    public bool UsesToolClone => false;

    public ListedProject? Find(string owner, int projectNumber) =>
        projects.FirstOrDefault(project =>
            project.Key is not null
            && project.Entry is not null
            && project.Entry.Board.IsSameBoard(owner, projectNumber));

    public Task<ListedProject> SetActiveProfileAsync(
        ListedProject project,
        string? name,
        CancellationToken cancellationToken = default)
    {
        var at = Array.FindIndex(
            projects,
            one => one.Key is not null
                && project.Key is not null
                && one.Key == project.Key);

        if (at < 0)
        {
            throw new ArgumentException(
                $"There is no project {project.Key?.Owner} #{project.Key?.Number} on this computer.");
        }

        projects[at] = projects[at] with
        {
            ActiveProfile = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
        };

        return Task.FromResult(projects[at]);
    }

    public Task<ListedProject> SetActiveProfileAsync(
        string owner,
        int projectNumber,
        string? name,
        CancellationToken cancellationToken = default)
    {
        var at = Array.FindIndex(
            projects,
            project => project.Key is not null
                && project.Entry is not null
                && project.Entry.Board.IsSameBoard(owner, projectNumber));

        if (at < 0)
        {
            throw new ArgumentException($"There is no project {owner.Trim()} #{projectNumber} on this computer.");
        }

        projects[at] = projects[at] with
        {
            ActiveProfile = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
        };

        return Task.FromResult(projects[at]);
    }

    public Task<ProjectRepository> RepositoryAsync(
        ListedProject project,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ProjectRepository(null, null));

    public IReadOnlyList<string> ClashesIn(
        IEnumerable<string> paths,
        IReadOnlyList<PickedBranch> picks) => [];

    public Task<IReadOnlyList<PickedBranchRead>> ReadAsync(
        IReadOnlyList<string> homeRepositories,
        IReadOnlyList<PickedBranch> picks,
        bool onlyMissing,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PickedBranchRead>>([]);
}
