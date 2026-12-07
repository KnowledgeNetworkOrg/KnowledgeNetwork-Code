using System.Text.Json;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>Adds the person starting a run to the assignees of its card, if it can.</summary>
public interface ICardClaim
{
    /// <returns>Null when the claim went through, otherwise the sentence for the run's feed.</returns>
    Task<string?> ClaimAsync(string repository, int number, CancellationToken cancellationToken = default);
}

public sealed class CardClaim(IForgeSignIn signIn, IGhCliRunner gh) : ICardClaim
{
    private const string LoginUnreadable =
        "The card was not assigned to you, because the tool could not read your GitHub login. The run goes on.";

    public async Task<string?> ClaimAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        string login;

        try
        {
            login = await signIn.LoginAsync(cancellationToken);
        }
        catch (GitHubCliException)
        {
            return LoginUnreadable;
        }

        string answer;

        try
        {
            answer = await gh.RunAsync(
                [
                    "api", "--method", "POST",
                    $"repos/{repository}/issues/{number}/assignees",
                    "-f", $"assignees[]={login}",
                ],
                cancellationToken);
        }
        catch (GitHubCliException)
        {
            return NotAssigned(repository, number, login);
        }

        try
        {
            using var document = JsonDocument.Parse(answer);

            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("assignees", out var assignees)
                && assignees.ValueKind == JsonValueKind.Array
                && assignees.EnumerateArray().Any(assignee =>
                    assignee.ValueKind == JsonValueKind.Object
                    && assignee.TryGetProperty("login", out var held)
                    && held.ValueKind == JsonValueKind.String
                    && string.Equals(held.GetString(), login, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }
        }
        catch (JsonException)
        {
            return NotAssigned(repository, number, login);
        }

        return Dropped(repository, number, login);
    }

    private static string NotAssigned(string repository, int number, string login) =>
        $"GitHub did not assign {repository} #{number} to {login}. The run goes on.";

    private static string Dropped(string repository, int number, string login) =>
        $"GitHub did not add {login} as an assignee of {repository} #{number}; "
        + "you may not be allowed to be assigned in that repository. The run goes on.";
}
