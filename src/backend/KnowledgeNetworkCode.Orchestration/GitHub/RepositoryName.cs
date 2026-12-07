namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>Exactly two non-empty parts with no whitespace: the only shape a repository name takes.</summary>
public static class RepositoryName
{
    public static bool IsOwnerSlashName(string? repository)
    {
        if (string.IsNullOrWhiteSpace(repository))
        {
            return false;
        }

        var parts = repository.Split('/');

        return parts.Length == 2
               && parts[0].Length > 0
               && parts[1].Length > 0
               && !repository.Any(char.IsWhiteSpace);
    }
}
