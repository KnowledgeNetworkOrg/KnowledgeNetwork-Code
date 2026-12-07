using System.Text.Json;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>Who this computer is signed in to GitHub as, asked of the forge every time.</summary>
public interface IForgeSignIn
{
    Task<string> LoginAsync(CancellationToken cancellationToken = default);
}

public sealed class ForgeSignIn(IGhCliRunner gh) : IForgeSignIn
{
    public async Task<string> LoginAsync(CancellationToken cancellationToken = default)
    {
        var json = await gh.RunAsync(["api", "user"], cancellationToken);

        try
        {
            using var document = JsonDocument.Parse(json);

            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("login", out var login)
                && login.ValueKind == JsonValueKind.String
                && login.GetString()?.Trim() is { Length: > 0 } name)
            {
                return name;
            }
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException("GitHub did not give a login.", ex);
        }

        throw new GitHubCliException("GitHub did not give a login.");
    }
}
