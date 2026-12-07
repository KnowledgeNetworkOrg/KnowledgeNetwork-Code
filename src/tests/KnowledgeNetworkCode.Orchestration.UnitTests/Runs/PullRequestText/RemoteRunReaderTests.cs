using System.Globalization;
using System.Text.Json;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Runs.PullRequestText;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.PullRequestText;

/// <summary>
/// Finding the run pull requests of a board's repositories and reading the state each block names.
/// </summary>
public sealed class RemoteRunReaderTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 1)]
    [InlineData(11, 2)]
    [InlineData(21, 3)]
    public async Task ReadAsync_SomeRepositories_AsksOncePerTen(int count, int requests)
    {
        // One request for the remote runs on top of the board's own read; ten repositories fit in it.
        var names = Enumerable.Range(0, count).Select(at => $"acme/r{at}").ToArray();
        var answer = Answer(names.Select(name => Repo(name)).ToArray());
        var gh = GhAnswering(() => Task.FromResult(answer));
        var (reader, _, _) = ReaderFor(gh);

        await reader.ReadAsync(names);

        Requests(gh).ShouldBe(requests);

        var query = QueryOf(gh);

        query.ShouldContain("repository(owner: $o0", Case.Sensitive);
        query.ShouldContain("states: [CLOSED]", Case.Sensitive);
        query.ShouldContain("first: 50", Case.Sensitive);
        query.ShouldContain("first: 20", Case.Sensitive);

        foreach (var name in names)
        {
            query.ShouldNotContain(name, Case.Sensitive);
        }
    }

    [Fact]
    public async Task ReadAsync_RepositoryNamedTwice_AsksForItOnce()
    {
        var gh = GhAnswering(() => Task.FromResult(Answer(Repo("acme/shop"))));
        var (reader, _, _) = ReaderFor(gh);

        await reader.ReadAsync(["acme/shop", "ACME/SHOP"]);

        Requests(gh).ShouldBe(1);

        var query = QueryOf(gh);

        query.ShouldContain("$o0: String!, $n0: String!", Case.Sensitive);
        query.ShouldNotContain("$o1", Case.Sensitive);
    }

    [Theory]
    [InlineData("feature/x")]
    [InlineData("Run/12-x")]
    [InlineData("runs/12-x")]
    [InlineData("run/draft-x")]
    [InlineData("run/12")]
    public async Task ReadAsync_BranchNotARunBranch_LeavesItOut(string branch)
    {
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", open: [Open(12, branch, Block("under-way"))]))));
        var (reader, _, _) = ReaderFor(gh);

        (await reader.ReadAsync(["acme/shop"])).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("under-way", true, "under-way")]
    [InlineData("waiting-on-a-person", true, "waiting-on-a-person")]
    [InlineData("failed", true, "failed")]
    [InlineData("cancelled", true, "cancelled")]
    [InlineData("interrupted", true, "interrupted")]
    [InlineData("finished", true, "finished")]
    [InlineData("failed", false, "failed")]
    [InlineData("cancelled", false, "cancelled")]
    [InlineData("interrupted", false, "interrupted")]
    [InlineData("finished", false, "finished")]
    public async Task ReadAsync_OpenWithAKnownState_KeepsTheBlocksWord(
        string word,
        bool draft,
        string expected)
    {
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", open: [Open(12, "run/12-x", Block(word), draft)]))));
        var (reader, _, _) = ReaderFor(gh);

        (await reader.ReadAsync(["acme/shop"])).ShouldHaveSingleItem().State.ShouldBe(expected);
    }

    [Theory]
    [InlineData("under-way")]
    [InlineData("waiting-on-a-person")]
    public async Task ReadAsync_ReadyPullRequestSayingItIsGoing_ReadsFinished(string word)
    {
        // Land marks the pull request ready before it rebuilds the description as finished, so a
        // ready one that still says going is a finished run whose last rebuild failed.
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", open: [Open(12, "run/12-x", Block(word), draft: false)]))));
        var (reader, _, _) = ReaderFor(gh);

        (await reader.ReadAsync(["acme/shop"])).ShouldHaveSingleItem().State.ShouldBe("finished");
    }

    [Theory]
    [InlineData("none", true, "under-way")]
    [InlineData("none", false, "finished")]
    [InlineData("nostate", true, "under-way")]
    [InlineData("nostate", false, "finished")]
    [InlineData("unknown", true, "under-way")]
    [InlineData("unknown", false, "finished")]
    public async Task ReadAsync_OpenWithNoUsableState_ReadsItFromTheDraftFlag(
        string kind,
        bool draft,
        string expected)
    {
        // A run from before the block carried a state, or one whose block a person edited.
        var body = kind switch
        {
            "none" => "A run with no block.",
            "nostate" => Block(null),
            _ => Block("unknown"),
        };
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", open: [Open(12, "run/12-x", body, draft)]))));
        var (reader, _, _) = ReaderFor(gh);

        (await reader.ReadAsync(["acme/shop"])).ShouldHaveSingleItem().State.ShouldBe(expected);
    }

    [Theory]
    [InlineData("failed", "failed")]
    [InlineData("cancelled", "cancelled")]
    [InlineData("interrupted", "interrupted")]
    [InlineData("under-way", "interrupted")]
    [InlineData("waiting-on-a-person", "interrupted")]
    [InlineData("finished", null)]
    [InlineData(null, null)]
    [InlineData("none", null)]
    [InlineData("unknown", null)]
    public async Task ReadAsync_ClosedWithItsBranch_KeepsOnlyAStuckRun(string? word, string? expected)
    {
        // A run that published nothing closes its draft, says finished and keeps its branch, and is
        // not stuck; one whose closing rebuild failed still says it is going, and is drawn as stuck.
        var body = word switch
        {
            "none" => "A run with no block.",
            null => Block(null),
            _ => Block(word),
        };
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", closed: [Closed(12, "run/12-x", body)]))));
        var (reader, _, _) = ReaderFor(gh);

        var runs = await reader.ReadAsync(["acme/shop"]);

        if (expected is null)
        {
            runs.ShouldBeEmpty();
        }
        else
        {
            runs.ShouldHaveSingleItem().State.ShouldBe(expected);
        }
    }

    [Fact]
    public async Task ReadAsync_ClosedWithItsBranchGone_LeavesItOut()
    {
        // The tool deletes a run's branch when the run is discarded, so the branch is what says it
        // is still kept on the computer that ran it.
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", closed: [Closed(12, "run/12-x", Block("failed"), branchExists: false)]))));
        var (reader, _, _) = ReaderFor(gh);

        (await reader.ReadAsync(["acme/shop"])).ShouldBeEmpty();
    }

    [Fact]
    public async Task ReadAsync_RunBranch_BelongsToTheCardNumberedInIt()
    {
        // The branch cannot be renamed; the block inside the description can be edited.
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", open: [Open(12, "run/12-x", Block("under-way", card: 99))]))));
        var (reader, _, _) = ReaderFor(gh);

        (await reader.ReadAsync(["acme/shop"])).ShouldHaveSingleItem().Card.ShouldBe(12);
    }

    [Theory]
    [InlineData(false, true, "2026-11-01T09:00:00Z", "2026-11-01T11:00:00Z", 1)]
    [InlineData(false, false, "2026-11-01T09:00:00Z", "2026-11-01T11:00:00Z", 2)]
    [InlineData(true, true, "2026-11-01T09:00:00Z", "2026-11-01T11:00:00Z", 2)]
    public async Task ReadAsync_TwoRunsOfOneCard_KeepsOneOpenOverClosedThenTheNewest(
        bool firstClosed,
        bool secondClosed,
        string firstAt,
        string secondAt,
        int expected)
    {
        var firstBody = Block(firstClosed ? "failed" : "under-way");
        var secondBody = Block(secondClosed ? "failed" : "under-way");
        var first = firstClosed
            ? Closed(1, "run/12-a", firstBody, updatedAt: firstAt)
            : Open(1, "run/12-a", firstBody, updatedAt: firstAt);
        var second = secondClosed
            ? Closed(2, "run/12-b", secondBody, updatedAt: secondAt)
            : Open(2, "run/12-b", secondBody, updatedAt: secondAt);
        var open = new List<object>();
        var closed = new List<object>();

        if (firstClosed)
        {
            closed.Add(first);
        }
        else
        {
            open.Add(first);
        }

        if (secondClosed)
        {
            closed.Add(second);
        }
        else
        {
            open.Add(second);
        }

        var drawn = Answer(Repo("acme/shop", open: [.. open], closed: [.. closed]));
        var gh = GhAnswering(() => Task.FromResult(drawn));
        var (reader, _, _) = ReaderFor(gh);

        (await reader.ReadAsync(["acme/shop"])).ShouldHaveSingleItem().PullRequest.ShouldBe(expected);
    }

    [Fact]
    public async Task ReadAsync_SameNumberInTwoRepositories_KeepsBoth()
    {
        // A card number repeats across repositories, and the repository is part of the pair.
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/one", open: [Open(12, "run/12-x", Block("under-way"))]),
            Repo("acme/two", open: [Open(12, "run/12-x", Block("under-way"))]))));
        var (reader, _, _) = ReaderFor(gh);

        var runs = await reader.ReadAsync(["acme/one", "acme/two"]);

        runs.Count.ShouldBe(2);
        runs.Select(run => run.Repository).ShouldBe(["acme/one", "acme/two"]);
    }

    [Theory]
    [InlineData(14, 1, 1)]
    [InlineData(16, 2, 2)]
    public async Task ReadAsync_AskedAgainWithinFifteenSeconds_AsksGitHubNothing(
        int seconds,
        int requests,
        int lines)
    {
        var gh = GhAnswering(() => Task.FromResult(Answer(
            Repo("acme/shop", open: [Open(12, "run/12-x", Block("under-way"))]))));
        var (reader, log, time) = ReaderFor(gh);

        await reader.ReadAsync(["acme/shop"]);
        time.Advance(TimeSpan.FromSeconds(seconds));
        await reader.ReadAsync(["acme/shop"]);

        Requests(gh).ShouldBe(requests);
        log.Entries.Count(entry => entry.Level == LogLevel.Information).ShouldBe(lines);
    }

    [Fact]
    public async Task ReadAsync_SomeRepositoriesStillKept_AsksOnlyForTheRest()
    {
        var gh = GhAnswering(
            () => Task.FromResult(Answer(
                Repo("acme/a", open: [Open(1, "run/1-a", Block("under-way"))]),
                Repo("acme/b", open: [Open(2, "run/2-b", Block("under-way"))]))),
            () => Task.FromResult(Answer(
                Repo("acme/c", open: [Open(3, "run/3-c", Block("under-way"))]))));
        var (reader, _, time) = ReaderFor(gh);

        await reader.ReadAsync(["acme/a", "acme/b"]);
        time.Advance(TimeSpan.FromSeconds(10));
        var runs = await reader.ReadAsync(["acme/a", "acme/b", "acme/c"]);

        Requests(gh).ShouldBe(2);
        runs.Count.ShouldBe(3);

        var second = ArgumentsOf(gh, 1);

        second.ShouldContain("o0=acme");
        second.ShouldContain("n0=c");
        second.ShouldNotContain(argument => argument.StartsWith("o1=", StringComparison.Ordinal));
        second.ShouldNotContain(argument => argument.Contains("acme/a", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReadAsync_TwoAskedAtTheSameMoment_AsksGitHubOnce()
    {
        // The reader is a singleton shared by every request, so the second waits for the first's
        // read rather than paying for another.
        var answer = Answer(Repo("acme/shop", open: [Open(12, "run/12-x", Block("under-way"))]));
        var release = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                if (calls++ == 0)
                {
                    started.TrySetResult();
                    return release.Task;
                }

                return Task.FromResult(answer);
            });
        var (reader, _, _) = ReaderFor(gh);

        var first = reader.ReadAsync(["acme/shop"]);
        await started.Task;
        var second = reader.ReadAsync(["acme/shop"]);
        release.SetResult(answer);

        var both = await Task.WhenAll(first, second);

        Requests(gh).ShouldBe(1);
        both[0].ShouldHaveSingleItem().State.ShouldBe("under-way");
        both[1].ShouldHaveSingleItem().State.ShouldBe("under-way");
    }

    [Fact]
    public async Task ReadAsync_OneRepositoryNotFound_KeepsTheOthers()
    {
        var missing = NotFound();
        var gh = GhAnswering(
            () => Task.FromException<string>(missing),
            () => Task.FromResult(Answer(
                Repo("acme/present", open: [Open(12, "run/12-x", Block("under-way"))]))),
            () => Task.FromException<string>(missing));
        var (reader, log, _) = ReaderFor(gh);

        var runs = await reader.ReadAsync(["acme/present", "acme/missing"]);

        runs.ShouldHaveSingleItem().Repository.ShouldBe("acme/present");
        Requests(gh).ShouldBe(3);

        var warnings = log.Entries.Where(entry => entry.Level == LogLevel.Warning).ToList();

        warnings.ShouldHaveSingleItem().Message.ShouldContain("acme/missing");
    }

    [Fact]
    public async Task ReadAsync_EveryRepositoryNotFound_Throws()
    {
        var missing = NotFound();
        var gh = GhAnswering(
            () => Task.FromException<string>(missing),
            () => Task.FromException<string>(missing),
            () => Task.FromException<string>(missing));
        var (reader, _, _) = ReaderFor(gh);

        await Should.ThrowAsync<GitHubCliException>(() => reader.ReadAsync(["acme/a", "acme/b"]));

        Requests(gh).ShouldBe(3);
    }

    [Fact]
    public async Task ReadAsync_BatchFailsForAnotherReason_ThrowsWithoutAskingAgain()
    {
        // A rate limit, a timeout or no network is GitHub refusing the load: asking each repository
        // on its own would multiply exactly what it is refusing.
        var gh = GhAnswering(() => Task.FromException<string>(new GitHubCliException("rate limited")));
        var (reader, _, _) = ReaderFor(gh);

        await Should.ThrowAsync<GitHubCliException>(() => reader.ReadAsync(["acme/a", "acme/b"]));

        Requests(gh).ShouldBe(1);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"data\":{}}")]
    public async Task ReadAsync_AnswerNotReadable_ThrowsGitHubCliException(string answer)
    {
        var gh = GhAnswering(() => Task.FromResult(answer));
        var (reader, _, _) = ReaderFor(gh);

        await Should.ThrowAsync<GitHubCliException>(() => reader.ReadAsync(["acme/shop"]));
    }

    [Fact]
    public async Task ReadAsync_AnyRealRead_LogsTheCountsTheSizeAndTheCost()
    {
        var answer = Answer(Repo(
            "acme/shop",
            open: [Open(12, "run/12-x", Block("under-way"))],
            closed: [Closed(13, "run/13-y", Block("failed"))]));
        var gh = GhAnswering(() => Task.FromResult(answer));
        var (reader, log, _) = ReaderFor(gh);

        var runs = await reader.ReadAsync(["acme/shop"]);

        runs.Count.ShouldBe(2);
        log.Entries.ShouldContain((
            LogLevel.Information,
            "Read the run pull requests of 1 repositories in 1 request(s): "
            + $"1 open and 1 closed kept, {answer.Length} characters, cost 1, 4999 points left."));
    }

    private static (RemoteRunReader Reader, RecordingLogger<RemoteRunReader> Log, FakeTimeProvider Time)
        ReaderFor(IGhCliRunner gh)
    {
        var log = new RecordingLogger<RemoteRunReader>();
        var time = new FakeTimeProvider(
            DateTimeOffset.Parse("2026-11-01T12:00:00Z", CultureInfo.InvariantCulture));

        return (new RemoteRunReader(gh, time, log), log, time);
    }

    private static IGhCliRunner GhAnswering(params Func<Task<string>>[] answers)
    {
        var gh = Substitute.For<IGhCliRunner>();
        var at = 0;
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => answers[Math.Min(at++, answers.Length - 1)]());

        return gh;
    }

    private static int Requests(IGhCliRunner gh) =>
        gh.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(IGhCliRunner.RunAsync));

    private static string QueryOf(IGhCliRunner gh)
    {
        var arguments = (IReadOnlyList<string>)gh.ReceivedCalls().First().GetArguments()[0]!;

        return arguments.Single(argument => argument.StartsWith("query=", StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> ArgumentsOf(IGhCliRunner gh, int call) =>
        (IReadOnlyList<string>)gh.ReceivedCalls().ElementAt(call).GetArguments()[0]!;

    private static GitHubCliException NotFound() =>
        new("Could not resolve to a Repository with the name 'acme/missing'.", notFound: true);

    private static string Answer(params object[] repositories)
    {
        var data = new Dictionary<string, object?>
        {
            ["rateLimit"] = new { cost = 1, remaining = 4_999, resetAt = "2026-11-01T13:00:00Z" },
        };

        for (var at = 0; at < repositories.Length; at++)
        {
            data[$"r{at}"] = repositories[at];
        }

        return JsonSerializer.Serialize(new { data });
    }

    private static object Repo(string name, object[]? open = null, object[]? closed = null) =>
        new
        {
            nameWithOwner = name,
            open = new { nodes = open ?? [] },
            closed = new { nodes = closed ?? [] },
        };

    private static object Open(
        int number,
        string branch,
        string? body,
        bool draft = true,
        string updatedAt = "2026-11-01T10:00:00Z") =>
        new
        {
            number,
            url = $"https://github.com/acme/shop/pull/{number}",
            isDraft = draft,
            headRefName = branch,
            updatedAt,
            body,
        };

    private static object Closed(
        int number,
        string branch,
        string? body,
        bool branchExists = true,
        string updatedAt = "2026-11-01T10:00:00Z") =>
        new
        {
            number,
            url = $"https://github.com/acme/shop/pull/{number}",
            headRefName = branch,
            headRef = branchExists ? new { name = branch } : (object?)null,
            updatedAt,
            body,
        };

    private static string Block(string? state, int? card = null)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["v"] = 1,
            ["card"] = card,
            ["state"] = state,
            ["steps"] = Array.Empty<object>(),
        });

        return $"A run.\n\n<!-- kn-code-run v1\n{json}\n-->";
    }
}
