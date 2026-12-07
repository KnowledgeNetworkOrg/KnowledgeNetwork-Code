using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Support.Fakes;

internal sealed class PretendBriefs(string body = "", bool writtenByTrustedWriter = true, string? cardWriter = null)
    : ITaskBriefBuilder
{
    public string Body { get; set; } = body;

    /// <summary>The brief the last build handed out, so a test can read the text the walk held.</summary>
    public TaskBrief? Last { get; private set; }

    public Task<TaskBrief> BuildAsync(Run run, CancellationToken cancellationToken = default)
    {
        Last = new TaskBrief
        {
            Repository = run.Repository,
            Title = run.CardTitle,
            Body = Body,
            CardWriter = cardWriter,
            WrittenByTrustedWriter = writtenByTrustedWriter,
        };

        return Task.FromResult(Last);
    }
}
