using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.RunModel;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Support.Fakes;

internal sealed class PretendBriefs(string body = "") : ITaskBriefBuilder
{
    public Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default) =>
        Task.FromResult(new TaskBrief { Repository = run.Repository, Title = run.CardTitle, Body = body });
}
