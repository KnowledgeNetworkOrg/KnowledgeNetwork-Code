using System.Globalization;
using System.Text;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging;

namespace KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;

/// <summary>One run pull request on GitHub, as another computer's board draws it.</summary>
public sealed record RemoteRun
{
    /// <summary>GitHub's <c>nameWithOwner</c> of the repository the pull request is in.</summary>
    public required string Repository { get; init; }

    /// <summary>The card in the branch's name, <c>run/&lt;n&gt;-...</c>.</summary>
    public required int Card { get; init; }

    public required int PullRequest { get; init; }

    public required string Url { get; init; }

    public required bool Draft { get; init; }

    public required bool Closed { get; init; }

    public required string Branch { get; init; }

    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>One of the six words the run block uses.</summary>
    public required string State { get; init; }

    public RunBlock? Block { get; init; }
}

/// <summary>Reads the run pull requests of several repositories at once, for a computer with no record of the run.</summary>
public interface IRemoteRunReader
{
    /// <exception cref="GitHubCliException">GitHub could not be asked, or answered unreadably.</exception>
    Task<IReadOnlyList<RemoteRun>> ReadAsync(
        IReadOnlyList<string> repositories,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Finds the run pull requests of the board's repositories and the state each one's block names.
/// </summary>
/// <remarks>
/// One request carries up to ten repositories, because a board's poll asks every 30 seconds. A
/// repository's answer is kept for 15 seconds so several open tabs share it.
/// </remarks>
public sealed class RemoteRunReader(
    IGhCliRunner gh,
    TimeProvider time,
    ILogger<RemoteRunReader> logger) : IRemoteRunReader
{
    private const int BatchSize = 10;
    private static readonly TimeSpan KeptFor = TimeSpan.FromSeconds(15);
    private static readonly string[] States =
    [
        "under-way",
        "waiting-on-a-person",
        "failed",
        "cancelled",
        "interrupted",
        "finished",
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, KeptAnswer> _kept = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<RemoteRun>> ReadAsync(
        IReadOnlyList<string> repositories,
        CancellationToken cancellationToken = default)
    {
        var wanted = Wanted(repositories);

        if (wanted.Count == 0)
        {
            return [];
        }

        await _gate.WaitAsync(cancellationToken);

        try
        {
            return await ReadHeldAsync(wanted, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The names asked for, once each, leaving out anything that is not <c>owner/name</c>.</summary>
    private static List<string> Wanted(IReadOnlyList<string> repositories)
    {
        var wanted = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var repository in repositories)
        {
            if (!RepositoryName.IsOwnerSlashName(repository))
            {
                continue;
            }

            if (seen.Add(repository))
            {
                wanted.Add(repository);
            }
        }

        return wanted;
    }

    private async Task<IReadOnlyList<RemoteRun>> ReadHeldAsync(
        List<string> wanted,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var results = new Dictionary<string, IReadOnlyList<RemoteRun>>(StringComparer.OrdinalIgnoreCase);
        var toRead = new List<string>();

        foreach (var repository in wanted)
        {
            if (_kept.TryGetValue(repository, out var kept) && now - kept.ReadAt < KeptFor)
            {
                results[repository] = kept.Runs;
            }
            else
            {
                toRead.Add(repository);
            }
        }

        var requests = 0;
        var characters = 0;
        var cost = 0;
        var remaining = 0;
        GitHubCliException? firstUnreadable = null;
        var answered = results.Count > 0;

        foreach (var batch in toRead.Chunk(BatchSize))
        {
            requests++;

            try
            {
                var answer = await AskAsync(batch, cancellationToken);
                characters += answer.Characters;
                cost += answer.Cost;
                remaining = answer.Remaining;
                Merge(results, answer.Runs);
                Keep(answer.Runs);
                answered = true;
            }
            catch (GitHubCliException ex) when (ex.NotFound)
            {
                firstUnreadable ??= ex;

                // A batch of one is already the single-repository read; asking it again is the
                // same request twice, which is the cost this read exists to measure.
                if (batch.Length == 1)
                {
                    Warn(batch[0], ex);
                    continue;
                }

                foreach (var repository in batch)
                {
                    requests++;

                    try
                    {
                        var answer = await AskAsync([repository], cancellationToken);
                        characters += answer.Characters;
                        cost += answer.Cost;
                        remaining = answer.Remaining;

                        if (answer.Runs.TryGetValue(repository, out var runs))
                        {
                            results[repository] = runs;
                            Keep(answer.Runs);
                            answered = true;
                        }
                    }
                    catch (GitHubCliException single) when (single.NotFound)
                    {
                        firstUnreadable ??= single;
                        Warn(repository, single);
                    }
                }
            }
        }

        var read = toRead
            .SelectMany(repository => results.GetValueOrDefault(repository) ?? Array.Empty<RemoteRun>())
            .ToList();
        var all = wanted
            .SelectMany(repository => results.GetValueOrDefault(repository) ?? Array.Empty<RemoteRun>())
            .ToList();

        if (requests > 0)
        {
            logger.LogInformation(
                "Read the run pull requests of {Repositories} repositories in {Requests} request(s): "
                + "{Open} open and {Closed} closed kept, {Characters} characters, cost {Cost}, "
                + "{Remaining} points left.",
                toRead.Count,
                requests,
                read.Count(run => !run.Closed),
                read.Count(run => run.Closed),
                characters,
                cost,
                remaining);
        }

        if (!answered && firstUnreadable is not null)
        {
            throw firstUnreadable;
        }

        return all;
    }

    /// <summary>Keeps a batch's answer as it arrives, so a later failure does not make the next read pay for it again.</summary>
    private void Keep(IReadOnlyDictionary<string, IReadOnlyList<RemoteRun>> found)
    {
        var storedAt = time.GetUtcNow();

        foreach (var (repository, runs) in found)
        {
            _kept[repository] = new KeptAnswer(runs, storedAt);
        }
    }

    private static void Merge(
        Dictionary<string, IReadOnlyList<RemoteRun>> results,
        IReadOnlyDictionary<string, IReadOnlyList<RemoteRun>> found)
    {
        foreach (var (repository, runs) in found)
        {
            results[repository] = runs;
        }
    }

    private void Warn(string repository, Exception ex) =>
        logger.LogWarning(ex, "Could not read the run pull requests of {Repository}.", repository);

    private async Task<Answer> AskAsync(
        IReadOnlyList<string> repositories,
        CancellationToken cancellationToken)
    {
        var variables = new List<GraphQlVariable>(repositories.Count * 2);

        for (var at = 0; at < repositories.Count; at++)
        {
            var parts = repositories[at].Split('/', 2);
            variables.Add(GraphQlVariable.Text($"o{at}", parts[0]));
            variables.Add(GraphQlVariable.Text($"n{at}", parts[1]));
        }

        var json = await gh.GraphQlAsync(QueryFor(repositories.Count), variables, cancellationToken);

        return Read(json, repositories);
    }

    /// <summary>
    /// One request for the batch. The names travel as variables, so a repository name never becomes
    /// part of the query text.
    /// </summary>
    private static string QueryFor(int repositories)
    {
        var query = new StringBuilder("query(");

        for (var at = 0; at < repositories; at++)
        {
            if (at > 0)
            {
                query.Append(", ");
            }

            query.Append($"$o{at}: String!, $n{at}: String!");
        }

        query.Append(") {\n");
        query.Append("  rateLimit { cost remaining resetAt }\n");

        for (var at = 0; at < repositories; at++)
        {
            query.Append($"  r{at}: repository(owner: $o{at}, name: $n{at}) {{ ...runPullRequests }}\n");
        }

        query.Append("}\n\n");
        query.Append("fragment runPullRequests on Repository {\n");
        query.Append("  nameWithOwner\n");
        query.Append("  open: pullRequests(states: [OPEN], first: 50, orderBy: { field: UPDATED_AT, direction: DESC }) {\n");
        query.Append("    nodes { number url isDraft headRefName updatedAt body }\n");
        query.Append("  }\n");
        query.Append("  closed: pullRequests(states: [CLOSED], first: 20, orderBy: { field: UPDATED_AT, direction: DESC }) {\n");
        query.Append("    nodes { number url headRefName headRef { name } updatedAt body }\n");
        query.Append("  }\n");
        query.Append("}");

        return query.ToString();
    }

    private static Answer Read(string json, IReadOnlyList<string> repositories)
    {
        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new GitHubCliException(
                "The GitHub CLI returned an answer that was not valid JSON.", ex);
        }

        using var _ = document;

        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("data", out var data)
            || data.ValueKind != JsonValueKind.Object)
        {
            throw new GitHubCliException("GitHub did not answer the run pull requests.");
        }

        var (cost, remaining) = RateLimit(data);
        var runs = new Dictionary<string, IReadOnlyList<RemoteRun>>(StringComparer.OrdinalIgnoreCase);

        for (var at = 0; at < repositories.Count; at++)
        {
            var repository = repositories[at];

            if (!data.TryGetProperty($"r{at}", out var found))
            {
                throw new GitHubCliException($"GitHub did not answer repository {repository}.");
            }

            if (found.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (found.ValueKind != JsonValueKind.Object)
            {
                throw new GitHubCliException($"GitHub did not answer repository {repository}.");
            }

            runs[repository] = RunsIn(found, repository);
        }

        return new Answer(runs, json.Length, cost, remaining);
    }

    private static (int Cost, int Remaining) RateLimit(JsonElement data)
    {
        if (!data.TryGetProperty("rateLimit", out var rate) || rate.ValueKind != JsonValueKind.Object)
        {
            return (0, 0);
        }

        var cost = rate.TryGetProperty("cost", out var costValue) && costValue.ValueKind == JsonValueKind.Number
            ? costValue.GetInt32()
            : 0;
        var remaining = rate.TryGetProperty("remaining", out var remainingValue)
                        && remainingValue.ValueKind == JsonValueKind.Number
            ? remainingValue.GetInt32()
            : 0;

        return (cost, remaining);
    }

    private static IReadOnlyList<RemoteRun> RunsIn(JsonElement repository, string requested)
    {
        var name = repository.TryGetProperty("nameWithOwner", out var owner)
                   && owner.ValueKind == JsonValueKind.String
            ? owner.GetString() ?? requested
            : requested;

        var runs = new List<RemoteRun>();

        foreach (var node in Nodes(repository, "open"))
        {
            if (ReadOpen(node, name) is { } run)
            {
                runs.Add(run);
            }
        }

        foreach (var node in Nodes(repository, "closed"))
        {
            if (ReadClosed(node, name) is { } run)
            {
                runs.Add(run);
            }
        }

        return OnePerCard(runs);
    }

    private static IEnumerable<JsonElement> Nodes(JsonElement repository, string connection)
    {
        if (!repository.TryGetProperty(connection, out var found)
            || found.ValueKind != JsonValueKind.Object
            || !found.TryGetProperty("nodes", out var nodes)
            || nodes.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return nodes.EnumerateArray();
    }

    private static RemoteRun? ReadOpen(JsonElement node, string repository)
    {
        var (number, url, branch, updatedAt, body) = CommonOf(node);

        if (CardOf(branch) is not { } card)
        {
            return null;
        }

        var draft = node.TryGetProperty("isDraft", out var isDraft) && isDraft.ValueKind == JsonValueKind.True;
        var block = RunBlockReader.Read(body);
        var word = Known(block);
        var state = draft
            ? word ?? "under-way"
            : word is null or "under-way" or "waiting-on-a-person" ? "finished" : word;

        return new RemoteRun
        {
            Repository = repository,
            Card = card,
            PullRequest = number,
            Url = url,
            Draft = draft,
            Closed = false,
            Branch = branch,
            UpdatedAt = updatedAt,
            State = state,
            Block = WithPullRequest(block, number),
        };
    }

    private static RemoteRun? ReadClosed(JsonElement node, string repository)
    {
        var (number, url, branch, updatedAt, body) = CommonOf(node);

        if (CardOf(branch) is not { } card)
        {
            return null;
        }

        // GitHub answers a null headRef for a closed pull request whose branch is gone.
        if (!node.TryGetProperty("headRef", out var headRef) || headRef.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var block = RunBlockReader.Read(body);
        var word = Known(block);
        var state = word switch
        {
            "failed" or "cancelled" or "interrupted" => word,
            "under-way" or "waiting-on-a-person" => "interrupted",
            _ => null,
        };

        if (state is null)
        {
            return null;
        }

        return new RemoteRun
        {
            Repository = repository,
            Card = card,
            PullRequest = number,
            Url = url,
            Draft = false,
            Closed = true,
            Branch = branch,
            UpdatedAt = updatedAt,
            State = state,
            Block = WithPullRequest(block, number),
        };
    }

    /// <summary>The number the branch names, or null when it is not a run's branch.</summary>
    private static int? CardOf(string branch)
    {
        const string prefix = "run/";

        if (!branch.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = branch[prefix.Length..];
        var dash = rest.IndexOf('-');

        if (dash <= 0 || dash == rest.Length - 1)
        {
            return null;
        }

        return int.TryParse(
            rest[..dash],
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var number) && number > 0
            ? number
            : null;
    }

    /// <summary>The block's state when it is one of the six words, and nothing for any other word.</summary>
    private static string? Known(RunBlock? block)
    {
        var word = block?.State?.Trim();

        return word is not null && States.Contains(word, StringComparer.Ordinal) ? word : null;
    }

    private static RunBlock? WithPullRequest(RunBlock? block, int number) =>
        block is null ? null : block with { PullRequest = number };

    /// <summary>
    /// One run for a card: an open pull request over a closed one, then the one updated last, as a
    /// card may have had a run on more than one computer.
    /// </summary>
    private static IReadOnlyList<RemoteRun> OnePerCard(IEnumerable<RemoteRun> runs) =>
        runs
            .GroupBy(run => run.Card)
            .Select(group => group
                .OrderBy(run => run.Closed)
                .ThenByDescending(run => run.UpdatedAt)
                .First())
            .ToList();

    private static (int Number, string Url, string Branch, DateTimeOffset UpdatedAt, string? Body) CommonOf(
        JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            throw new GitHubCliException("GitHub answered a run pull request with something that is not a pull request.");
        }

        var number = node.TryGetProperty("number", out var numberValue)
                     && numberValue.ValueKind == JsonValueKind.Number
            ? numberValue.GetInt32()
            : throw new GitHubCliException("GitHub did not give a run pull request's number.");

        var url = TextOf(node, "url");
        var branch = TextOf(node, "headRefName");
        var updatedAt = MomentOf(node);
        var body = node.TryGetProperty("body", out var bodyValue) && bodyValue.ValueKind == JsonValueKind.String
            ? bodyValue.GetString()
            : null;

        return (number, url, branch, updatedAt, body);
    }

    private static string TextOf(JsonElement node, string name) =>
        node.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && value.GetString() is { } text
            ? text
            : throw new GitHubCliException($"GitHub did not give a run pull request's {name}.");

    private static DateTimeOffset MomentOf(JsonElement node) =>
        DateTimeOffset.TryParse(
            TextOf(node, "updatedAt"),
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var moment)
            ? moment
            : throw new GitHubCliException("GitHub gave a run pull request an unreadable update time.");

    private sealed record KeptAnswer(IReadOnlyList<RemoteRun> Runs, DateTimeOffset ReadAt);

    private sealed record Answer(
        IReadOnlyDictionary<string, IReadOnlyList<RemoteRun>> Runs,
        int Characters,
        int Cost,
        int Remaining);
}
