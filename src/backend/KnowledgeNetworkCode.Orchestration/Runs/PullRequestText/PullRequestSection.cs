namespace KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;

/// <summary>One optional section of a run's pull request: its heading and the text beneath it.</summary>
public sealed record PullRequestSection(string Heading, string Text);
