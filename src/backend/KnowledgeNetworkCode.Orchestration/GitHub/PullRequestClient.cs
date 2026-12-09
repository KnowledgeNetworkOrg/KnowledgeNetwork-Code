using System.Globalization;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.GitHub;

/// <summary>What a pull request should be opened for.</summary>
public sealed record NewPullRequest
{
    /// <summary>The repository as <c>owner/name</c>. Both the branch and the issue live here.</summary>
    public required string Repository { get; init; }

    /// <summary>The branch holding the work. It must already be pushed.</summary>
    public required string Head { get; init; }

    /// <summary>The branch the work is asking to be merged into.</summary>
    public required string Base { get; init; }

    public required string Title { get; init; }

    /// <summary>
    /// The body, as markdown. A line saying <c>Closes #12</c> is what links the pull request to
    /// the card, and is what makes GitHub close the issue when it is merged.
    /// </summary>
    public string Body { get; init; } = "";

    /// <summary>
    /// Whether to open it as a draft, asking for review later. A run opens its draft once a step
    /// after Prepare has pushed, so the branch and the run's account are on GitHub while it works,
    /// and landing marks it ready when the work is done (#144).
    /// </summary>
    public bool Draft { get; init; }
}

/// <summary>A pull request that now exists.</summary>
public sealed record PullRequest(int Number, string Url);

/// <summary>The three states GitHub reports for a pull request.</summary>
public enum PullRequestState
{
    Open,
    Closed,
    Merged,
}

/// <summary>
/// Opens pull requests.
/// </summary>
/// <remarks>
/// Separate from the board client next door because they are opposite halves of the same rule:
/// the board client only ever reads, and this only ever writes. Keeping them apart makes
/// "nothing in this tool writes to GitHub except here" a thing you can check by looking.
/// <para>
/// The agent never reaches this. Whether to open a pull request, what to put in it and when, are
/// decisions made by code we wrote — the agent is denied the GitHub CLI at launch.
/// </para>
/// </remarks>
public interface IPullRequestClient
{
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task<PullRequest> OpenAsync(NewPullRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The open pull request from a branch, or null when there is none: "find, or open".
    /// </summary>
    /// <remarks>
    /// Opening is not safe to repeat on its own. The number is written down in a later write than
    /// the one that created the pull request, so a stop in between loses it, and every retry would
    /// open a second pull request (#194). A caller looks for one first and adopts it.
    /// </remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task<PullRequest?> FindOpenAsync(string repository, string head, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces the body a run's pull request carries.
    /// </summary>
    /// <remarks>
    /// The body is the account of the run, and the run is still working: a draft's is rebuilt
    /// after every step that writes a commit, so a person at an approval reads the plan and
    /// the reviews as they stand (#144). It travels in a file for the reason
    /// <see cref="OpenAsync"/> gives.
    /// </remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task UpdateBodyAsync(
        string repository,
        int number,
        string body,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Posts one plain comment in a pull request's or an issue's conversation, and returns its address.
    /// </summary>
    /// <remarks>
    /// A comment rather than a review: the tool has no identity of its own and never approves a
    /// pull request or asks for changes (ADR-012 §1, ADR-013 §9). It travels in a file for the
    /// reason <see cref="UpdateBodyAsync"/> gives.
    /// </remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task<string> PostCommentAsync(
        string repository,
        int number,
        string body,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks a run's draft pull request ready for review.
    /// </summary>
    /// <remarks>
    /// Landing's last act when the run opened its draft mid-run (#144): the work is finished, so
    /// the pull request stops being a draft and the board's merge button applies to it.
    /// </remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task MarkReadyAsync(string repository, int number, CancellationToken cancellationToken = default);

    /// <summary>
    /// Closes a run's pull request.
    /// </summary>
    /// <remarks>
    /// Two ways a run ends with nothing to review: it ended exactly where it started, or it
    /// failed after its draft opened (#144). Closing is not deleting the branch — the branch
    /// stays as the record (<c>ADR-005</c>) — and a closed pull request can be reopened by hand.
    /// </remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task CloseAsync(string repository, int number, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads whether a run's pull request is open, closed or merged, so Discard never undoes a
    /// merged one and Merge never merges twice.
    /// </summary>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task<PullRequestState> StateAsync(string repository, int number, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the states of many pull requests, in one request per chunk of fifty.
    /// </summary>
    /// <remarks>
    /// A pull request GitHub cannot find is left out of the answer and the rest are still read.
    /// Any other failure is thrown: a state misread as open would close a merged pull request.
    /// </remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task<IReadOnlyDictionary<int, PullRequestState>> StatesAsync(
        string repository,
        IReadOnlyCollection<int> numbers,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reopens a run's closed pull request, so a retried run's work is visible for review again.
    /// </summary>
    /// <remarks>It stays a draft: the work is not finished until landing marks it ready.</remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task ReopenAsync(string repository, int number, CancellationToken cancellationToken = default);

    /// <summary>
    /// Merges the pull request a run opened.
    /// </summary>
    /// <remarks>
    /// The second half of publishing a run, and the one act here a person triggers by hand rather
    /// than a step the engine reaches. The merge strategy is not a choice this tool makes on the
    /// repository's behalf — it is <c>squash</c>, the only one this repository allows.
    /// <para>
    /// Merging something already merged is not a refusal. GitHub will not merge a pull request
    /// twice, and the CLI reports "already merged" and exits zero — checked against a merged pull
    /// request on 2026-09-19. So a second click, or a merge somebody did on GitHub first, comes
    /// back as success, and the caller moves the card and clears the run away as it would have.
    /// </para>
    /// </remarks>
    /// <exception cref="GitHubCliException">GitHub refused, or the CLI could not be run.</exception>
    Task MergeAsync(string repository, int number, CancellationToken cancellationToken = default);
}

public sealed class PullRequestClient(IGhCliRunner gh, ILogger<PullRequestClient> logger)
    : IPullRequestClient
{
    private const int StatesPerRequest = 50;

    public async Task<PullRequest> OpenAsync(
        NewPullRequest request,
        CancellationToken cancellationToken = default)
    {
        // --repo is given even though the branch exists in a working copy on disk, because with it
        // the CLI never consults the local repository to work out where to send this. Nothing is
        // inferred: the repository, the branch and the target are all stated.
        var arguments = new List<string>
        {
            "pr", "create",
            "--repo", request.Repository,
            "--head", request.Head,
            "--base", request.Base,
            "--title", request.Title,
        };

        if (request.Draft)
        {
            arguments.Add("--draft");
        }

        var output = await WithBodyFileAsync(
            request.Body,
            async (bodyFile, token) =>
            {
                arguments.AddRange(["--body-file", bodyFile]);

                return await gh.RunAsync(arguments, token);
            },
            cancellationToken);

        var url = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .LastOrDefault(line => line.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            ?? throw new GitHubCliException(
                $"The GitHub CLI did not say where the pull request is. It printed: {output.Trim()}");

        var number = NumberIn(url)
            ?? throw new GitHubCliException(
                $"'{url}' does not look like a pull request address, so its number could not be read.");

        logger.LogInformation(
            "Opened pull request #{Number} on {Repository} from {Head} into {Base}",
            number, request.Repository, request.Head, request.Base);

        return new PullRequest(number, url);
    }

    public async Task<PullRequest?> FindOpenAsync(
        string repository,
        string head,
        CancellationToken cancellationToken = default)
    {
        var output = await gh.RunAsync(
            [
                "pr", "list",
                "--repo", repository,
                "--head", head,
                "--state", "open",
                "--json", "number,url",
            ],
            cancellationToken);

        try
        {
            using var document = JsonDocument.Parse(output);

            var found = document.RootElement.ValueKind == JsonValueKind.Array
                ? document.RootElement.EnumerateArray().FirstOrDefault()
                : default;

            if (found.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var number = found.GetProperty("number").GetInt32();
            var url = found.GetProperty("url").GetString() ?? "";

            logger.LogInformation(
                "Found open pull request #{Number} on {Repository} from {Head}", number, repository, head);

            return new PullRequest(number, url);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new GitHubCliException(
                $"The GitHub CLI did not list the open pull requests for {head} on {repository}. "
                + $"It printed: {output.Trim()}",
                ex);
        }
    }

    public async Task UpdateBodyAsync(
        string repository,
        int number,
        string body,
        CancellationToken cancellationToken = default)
    {
        await WithBodyFileAsync(
            body,
            (bodyFile, token) => gh.RunAsync(
                [
                    "pr", "edit", number.ToString(CultureInfo.InvariantCulture),
                    "--repo", repository,
                    "--body-file", bodyFile,
                ],
                token),
            cancellationToken);

        logger.LogInformation("Updated the body of pull request #{Number} on {Repository}", number, repository);
    }

    public async Task<string> PostCommentAsync(
        string repository,
        int number,
        string body,
        CancellationToken cancellationToken = default)
    {
        var payload = JsonSerializer.Serialize(new { body });

        var output = await WithBodyFileAsync(
            payload,
            (bodyFile, token) => gh.RunAsync(
                [
                    "api", "--method", "POST",
                    $"repos/{repository}/issues/{number.ToString(CultureInfo.InvariantCulture)}/comments",
                    "--input", bodyFile,
                ],
                token),
            cancellationToken);

        string? url;

        try
        {
            using var document = JsonDocument.Parse(output);

            url = document.RootElement.TryGetProperty("html_url", out var found)
                ? found.GetString()
                : null;
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException(
                $"The GitHub CLI did not say where the comment on pull request #{number} is. "
                + $"It printed: {output.Trim()}",
                ex);
        }

        if (string.IsNullOrWhiteSpace(url))
        {
            throw new GitHubCliException(
                $"The GitHub CLI did not say where the comment on pull request #{number} is. "
                + $"It printed: {output.Trim()}");
        }

        logger.LogInformation(
            "Posted a comment on pull request #{Number} on {Repository}", number, repository);

        return url;
    }

    public async Task MarkReadyAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        // A pull request that is already ready is not a refusal: gh prints a warning and exits zero,
        // so a resumed Land marking its own ready pull request again is done. Checked 2026-10-10.
        await gh.RunAsync(
            [
                "pr", "ready", number.ToString(CultureInfo.InvariantCulture),
                "--repo", repository,
            ],
            cancellationToken);

        logger.LogInformation("Marked pull request #{Number} on {Repository} ready", number, repository);
    }

    public async Task CloseAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        await gh.RunAsync(
            [
                "pr", "close", number.ToString(CultureInfo.InvariantCulture),
                "--repo", repository,
            ],
            cancellationToken);

        logger.LogInformation("Closed pull request #{Number} on {Repository}", number, repository);
    }

    public async Task<PullRequestState> StateAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        var output = await gh.RunAsync(
            [
                "pr", "view", number.ToString(CultureInfo.InvariantCulture),
                "--repo", repository,
                "--json", "state",
            ],
            cancellationToken);

        string? state;

        try
        {
            using var document = JsonDocument.Parse(output);

            state = document.RootElement.TryGetProperty("state", out var element)
                ? element.GetString()
                : null;
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException(
                $"The GitHub CLI did not say the state of pull request #{number}. It printed: {output.Trim()}",
                ex);
        }

        return state switch
        {
            "OPEN" => PullRequestState.Open,
            "CLOSED" => PullRequestState.Closed,
            "MERGED" => PullRequestState.Merged,
            _ => throw new GitHubCliException(
                $"The GitHub CLI reported '{state ?? "(nothing)"}' for pull request #{number}, which is no state this tool knows."),
        };
    }

    public async Task<IReadOnlyDictionary<int, PullRequestState>> StatesAsync(
        string repository,
        IReadOnlyCollection<int> numbers,
        CancellationToken cancellationToken = default)
    {
        if (!RepositoryName.IsOwnerSlashName(repository))
        {
            throw new GitHubCliException(
                $"'{repository}' is not an owner/name repository, so its pull requests cannot be read.");
        }

        var parts = repository.Split('/');
        var variables = new[]
        {
            GraphQlVariable.Text("owner", parts[0]),
            GraphQlVariable.Text("name", parts[1]),
        };
        var states = new Dictionary<int, PullRequestState>();

        foreach (var chunk in numbers.Distinct().Chunk(StatesPerRequest))
        {
            foreach (var (number, state) in await ReadStatesChunkAsync(
                repository, variables, chunk, cancellationToken))
            {
                states[number] = state;
            }
        }

        return states;
    }

    /// <summary>
    /// Reads one chunk, falling back to one read per number when the chunk names a pull request
    /// that no longer exists.
    /// </summary>
    /// <remarks>
    /// gh exits 1 on any GraphQL error and drops the whole answer, so one gone pull request would
    /// otherwise keep every other run of its repository unread for ever.
    /// </remarks>
    private async Task<IReadOnlyDictionary<int, PullRequestState>> ReadStatesChunkAsync(
        string repository,
        IReadOnlyList<GraphQlVariable> variables,
        int[] chunk,
        CancellationToken cancellationToken)
    {
        try
        {
            var query = "query($owner: String!, $name: String!) { repository(owner: $owner, name: $name) { "
                + string.Join(" ", chunk.Select(number => $"pr{number}: pullRequest(number: {number}) {{ state }}"))
                + " } }";
            var output = await gh.GraphQlAsync(query, variables, cancellationToken);

            return StatesIn(output, chunk);
        }
        catch (GitHubCliException ex) when (ex.NotFound || PublishedWorkUndo.PullRequestGone(ex))
        {
            if (ex.Message.Contains("Could not resolve to a Repository", StringComparison.OrdinalIgnoreCase))
            {
                return new Dictionary<int, PullRequestState>();
            }

            var answered = new Dictionary<int, PullRequestState>();

            foreach (var number in chunk)
            {
                try
                {
                    answered[number] = await StateAsync(repository, number, cancellationToken);
                }
                catch (GitHubCliException gone) when (PublishedWorkUndo.PullRequestGone(gone))
                {
                    // Left out of the answer, as a missing alias is.
                }
            }

            return answered;
        }
    }

    /// <summary>The states in a GraphQL answer, leaving out an alias that is null or absent.</summary>
    private static IReadOnlyDictionary<int, PullRequestState> StatesIn(
        string output, IReadOnlyList<int> numbers)
    {
        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(output);
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException(
                $"The GitHub CLI did not return JSON for the pull requests' states. It printed: {output.Trim()}",
                ex);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("repository", out var repository)
                || repository.ValueKind != JsonValueKind.Object)
            {
                throw new GitHubCliException(
                    $"The GitHub CLI did not say the states of the pull requests. It printed: {output.Trim()}");
            }

            var states = new Dictionary<int, PullRequestState>();

            foreach (var number in numbers)
            {
                if (!repository.TryGetProperty($"pr{number}", out var pullRequest)
                    || pullRequest.ValueKind != JsonValueKind.Object
                    || !pullRequest.TryGetProperty("state", out var state)
                    || state.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                states[number] = state.GetString() switch
                {
                    "OPEN" => PullRequestState.Open,
                    "CLOSED" => PullRequestState.Closed,
                    "MERGED" => PullRequestState.Merged,
                    var other => throw new GitHubCliException(
                        $"The GitHub CLI reported '{other ?? "(nothing)"}' for pull request #{number}, which is no state this tool knows."),
                };
            }

            return states;
        }
    }

    public async Task ReopenAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        await gh.RunAsync(
            [
                "pr", "reopen", number.ToString(CultureInfo.InvariantCulture),
                "--repo", repository,
            ],
            cancellationToken);

        logger.LogInformation("Reopened pull request #{Number} on {Repository}", number, repository);
    }

    /// <summary>
    /// Runs a command with the body in a scratch file, and deletes the file afterwards.
    /// </summary>
    /// <remarks>
    /// The body goes through a file rather than an argument. A pull request body is long,
    /// contains newlines and markdown, and is partly written by an agent — all three are reasons
    /// not to let it travel as a command-line argument.
    /// </remarks>
    private async Task<string> WithBodyFileAsync(
        string body,
        Func<string, CancellationToken, Task<string>> run,
        CancellationToken cancellationToken)
    {
        var bodyFile = Path.Combine(Path.GetTempPath(), $"kn-pr-{Guid.NewGuid():N}.md");

        try
        {
            await File.WriteAllTextAsync(bodyFile, body, cancellationToken);

            return await run(bodyFile, cancellationToken);
        }
        finally
        {
            try
            {
                File.Delete(bodyFile);
            }
            catch (IOException)
            {
                // A scratch file left behind is not worth failing a landed run over.
            }
        }
    }

    public async Task MergeAsync(
        string repository,
        int number,
        CancellationToken cancellationToken = default)
    {
        // --squash is stated rather than left to the repository's default. This repository allows
        // only squash, and says so, but which strategies a repository permits is a setting somebody
        // can change without this code noticing — so the strategy is asked for by name.
        var output = await gh.RunAsync(
            [
                "pr", "merge", number.ToString(CultureInfo.InvariantCulture),
                "--repo", repository,
                "--squash",
            ],
            cancellationToken);

        logger.LogInformation(
            "Merged pull request #{Number} on {Repository}. {Output}",
            number, repository, output.Trim());
    }

    /// <summary>
    /// The number at the end of <c>https://github.com/owner/name/pull/50</c>.
    /// </summary>
    /// <remarks>
    /// Read from the address rather than asked for separately, because the address is what the
    /// CLI hands back on success and a second call could answer about a different pull request.
    /// </remarks>
    private static int? NumberIn(string url)
    {
        var last = url.TrimEnd('/').Split('/')[^1];

        return int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;
    }
}

/// <summary>
/// Deletes a branch on GitHub.
/// </summary>
/// <remarks>
/// Not a flag on closing a pull request, because a run that never opened one still has a branch.
/// Needs no working copy, because Discard is about to delete it.
/// </remarks>
public interface IBranchClient
{
    /// <exception cref="GitHubCliException">GitHub refused for a reason other than the branch being gone.</exception>
    Task DeleteAsync(string repository, string branch, CancellationToken cancellationToken = default);
}

public sealed class BranchClient(IGhCliRunner gh, ILogger<BranchClient> logger) : IBranchClient
{
    public async Task DeleteAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await gh.RunAsync(
                ["api", "--method", "DELETE", $"repos/{repository}/git/refs/heads/{branch}"],
                cancellationToken);
        }
        catch (GitHubCliException ex) when (AlreadyGone(ex))
        {
            logger.LogInformation("Branch {Branch} on {Repository} was already gone", branch, repository);

            return;
        }

        logger.LogInformation("Deleted branch {Branch} on {Repository}", branch, repository);
    }

    /// <summary>Whether a refusal is GitHub saying the branch is not there.</summary>
    /// <remarks>
    /// A 422 counts only with GitHub's "Reference does not exist": a ruleset that forbids deleting
    /// the branch answers 422 too, and that branch is still there.
    /// </remarks>
    private static bool AlreadyGone(GitHubCliException ex) =>
        ex.Message.Contains("HTTP 404", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("Reference does not exist", StringComparison.OrdinalIgnoreCase);
}
