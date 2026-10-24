using KnowledgeNetwork.Orchestration.Settings;

namespace KnowledgeNetwork.Orchestration.TestSupport.Fakes;

/// <summary>The projects a test starts from, without touching disk or git.</summary>
internal sealed class FixedListedProjects(params ListedProject[] projects) : IListedProjects
{
    public IReadOnlyList<ListedProject> All => projects;

    public IReadOnlyList<IgnoredValue> Ignored => [];

    public IReadOnlyList<ListedProject> WithList(IReadOnlyList<string> homeRepositories) => projects;

    public IReadOnlyList<IgnoredValue> IgnoredIn(IReadOnlyList<string> homeRepositories) => [];

    public string? ToolClone => null;

    public bool UsesToolClone => false;

    public ListedProject? Find(string owner, int projectNumber) =>
        projects.FirstOrDefault(project =>
            project.Key is not null
            && project.Entry is not null
            && project.Entry.Board.IsSameBoard(owner, projectNumber));

    public Task<ProjectRepository> RepositoryAsync(
        ListedProject project,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ProjectRepository(null, null));

    public IReadOnlyList<string> ClashesIn(IEnumerable<string> paths) => [];
}
