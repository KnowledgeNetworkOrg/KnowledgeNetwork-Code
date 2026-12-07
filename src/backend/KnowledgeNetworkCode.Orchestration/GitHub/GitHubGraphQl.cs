namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>
/// Builds the <c>gh</c> argument list for a GraphQL call in one place; each value's <c>-f</c> or
/// <c>-F</c> comes from its <see cref="GraphQlVariable"/>.
/// </summary>
public static class GitHubGraphQl
{
    public static Task<string> GraphQlAsync(
        this IGhCliRunner gh,
        string query,
        IReadOnlyList<GraphQlVariable> variables,
        CancellationToken cancellationToken = default)
    {
        var args = new List<string> { "api", "graphql" };

        foreach (var variable in variables)
        {
            args.Add(variable.Flag);
            args.Add(variable.Argument);
        }

        args.Add("-f");
        args.Add($"query={query}");

        return gh.RunAsync(args, cancellationToken);
    }
}
