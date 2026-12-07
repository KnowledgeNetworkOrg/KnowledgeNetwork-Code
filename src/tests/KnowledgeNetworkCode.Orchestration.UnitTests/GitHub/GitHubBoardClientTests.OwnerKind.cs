using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

/// <summary>
/// Asking GitHub for the board under the right kind of owner, a user or an organisation, and
/// guessing only on an owner's first successful read.
/// </summary>
public sealed partial class GitHubBoardClientTests
{
    [Fact]
    public async Task GetBoardAsync_OrganisationReadTwice_AsksAsAUserOnce()
    {
        // The board is read every 30 seconds. Before this, each read asked as a user first, and
        // an organisation's board paid a failed request and a logged warning every time.
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>())
            .ThrowsAsync(UnknownOwner("User"));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>())
            .Returns(OneCardBoard("organization"));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        await client.GetBoardAsync("an-org", 1);
        var board = await client.GetBoardAsync("an-org", 1);

        board.Columns.SelectMany(column => column.Cards).ShouldHaveSingleItem().Title.ShouldBe("Only");
        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>());
        await gh.Received(2).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetBoardAsync_UserReadTwice_NeverAsksAsAnOrganisation()
    {
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>())
            .Returns(OneCardBoard("user"));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        await client.GetBoardAsync("someone", 1);
        await client.GetBoardAsync("someone", 1);

        await gh.Received(2).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>());
        await gh.DidNotReceive().RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetBoardAsync_RememberedOwnerTurnedIntoTheOtherKind_GuessesAgainAndRemembersThat()
    {
        // An organisation's login that now belongs to a user. Keeping the old root would fail every
        // read from then on.
        var gh = new GhWhoseAnswersChange()
            .Answering("user", () => throw UnknownOwner("User"))
            .Answering("organization", () => OneCardBoard("organization"));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);
        await client.GetBoardAsync("changed", 1);
        gh.Answering("user", () => OneCardBoard("user"))
            .Answering("organization", () => throw UnknownOwner("Organization"));

        var board = await client.GetBoardAsync("changed", 1);
        await client.GetBoardAsync("changed", 1);

        board.Columns.SelectMany(column => column.Cards).ShouldHaveSingleItem().Title.ShouldBe("Only");
        gh.Asked("organization").ShouldBe(2);
        gh.Asked("user").ShouldBe(3);
    }

    [Fact]
    public async Task GetBoardAsync_RememberedOwnerGone_StopsAskingUnderItsOldRootFirst()
    {
        // A deleted account fails every read whatever the tool does. Forgetting its root keeps each
        // read after the one that found it gone to the guess's two requests, not three.
        var gh = new GhWhoseAnswersChange()
            .Answering("user", () => throw UnknownOwner("User"))
            .Answering("organization", () => OneCardBoard("organization"));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);
        await client.GetBoardAsync("gone", 1);
        gh.Answering("organization", () => throw UnknownOwner("Organization"));

        await Should.ThrowAsync<ProjectBoardNotFoundException>(() => client.GetBoardAsync("gone", 1));
        var caught = await Should.ThrowAsync<ProjectBoardNotFoundException>(() => client.GetBoardAsync("gone", 1));

        caught.Message.ShouldBe("There is no GitHub user or organisation called 'gone'.");
        gh.Asked("organization").ShouldBe(4);
        gh.Asked("user").ShouldBe(3);
    }

    [Fact]
    public async Task GetBoardAsync_RememberedOwnerAnswersEmpty_GuessesAgain()
    {
        // GitHub can answer a login it does not know under a root with a success and an empty
        // owner rather than an error. The guess already reads that; the remembered root must too.
        var gh = new GhWhoseAnswersChange()
            .Answering("user", () => throw UnknownOwner("User"))
            .Answering("organization", () => OneCardBoard("organization"));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);
        await client.GetBoardAsync("changed", 1);
        gh.Answering("user", () => OneCardBoard("user"))
            .Answering("organization", () => """{ "data": { "organization": null } }""");

        var board = await client.GetBoardAsync("changed", 1);

        board.Columns.SelectMany(column => column.Cards).ShouldHaveSingleItem().Title.ShouldBe("Only");
        gh.Asked("user").ShouldBe(2);
    }

    [Fact]
    public async Task GetBoardAsync_OrganisationAnswersEmpty_IsNotRemembered()
    {
        // An empty answer holds no project, so remembering its root would only add a request to
        // the next read, which would find it empty and guess again.
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>())
            .ThrowsAsync(UnknownOwner("User"));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>())
            .Returns("""{ "data": { "organization": null } }""");
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        await Should.ThrowAsync<ProjectBoardNotFoundException>(() => client.GetBoardAsync("nobody", 1));
        await Should.ThrowAsync<ProjectBoardNotFoundException>(() => client.GetBoardAsync("nobody", 1));

        await gh.Received(2).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetBoardAsync_SameOwnerInOtherCase_AsksAsAUserOnce()
    {
        // GitHub matches logins ignoring case, and so does the remembered root, so a setting typed
        // in other case is still the same owner.
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>())
            .ThrowsAsync(UnknownOwner("User"));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>())
            .Returns(OneCardBoard("organization"));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        await client.GetBoardAsync("An-Org", 1);
        await client.GetBoardAsync("an-org", 1);

        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetBoardAsync_RememberedOrganisationLacksTheNumber_SaysTheNumberIsWrong()
    {
        // The same message as on a first read, rather than GitHub's own sentence, so a wrong
        // number is not blamed on the account name.
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>())
            .ThrowsAsync(UnknownOwner("User"));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization") && ForNumber(args, 1)), Arg.Any<CancellationToken>())
            .Returns(OneCardBoard("organization"));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization") && ForNumber(args, 9)), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException(
                "The GitHub CLI exited with code 1: gh: Could not resolve to a ProjectV2 with the number 9."));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);
        await client.GetBoardAsync("an-org", 1);

        var caught = await Should.ThrowAsync<ProjectBoardNotFoundException>(() => client.GetBoardAsync("an-org", 9));

        caught.Message.ShouldStartWith("'an-org' has no project number 9.", Case.Sensitive);
        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>());
    }

    private static bool AsksUnder(IReadOnlyList<string> args, string ownerRoot) =>
        args.Any(argument => argument.StartsWith("query=") && argument.Contains($"{ownerRoot}(login: $login)"));

    private static bool ForNumber(IReadOnlyList<string> args, int projectNumber) =>
        args.Contains($"number={projectNumber}");

    /// <summary>What the GitHub CLI raises when a login is not the kind of account asked for.</summary>
    private static GitHubCliException UnknownOwner(string kind) =>
        new($"The GitHub CLI exited with code 1: gh: Could not resolve to a{(kind == "Organization" ? "n" : "")} {kind} with the login of 'x'.");

    /// <summary>A board with one card, answered under <c>data.{ownerRoot}.projectV2</c>.</summary>
    private static string OneCardBoard(string ownerRoot) => $$"""
        {
          "data": {
            "{{ownerRoot}}": {
              "projectV2": {
                "id": "PVT_board",
                "title": "A project",
                "url": "https://github.com/orgs/an-org/projects/1",
                "field": { "id": "PVTSSF_status", "name": "Status", "options": [{ "id": "option0", "name": "Backlog" }] },
                "archived": { "totalCount": 0 },
                "items": {
                  "pageInfo": { "hasNextPage": false },
                  "nodes": [
                    {
                      "id": "PVTI_card1",
                      "fieldValues": { "nodes": [{ "name": "Backlog", "field": { "name": "Status" } }] },
                      "content": {
                        "__typename": "Issue",
                        "number": 1,
                        "title": "Only",
                        "state": "OPEN",
                        "url": "https://github.com/an-org/repo/issues/1",
                        "repository": { "nameWithOwner": "an-org/repo" },
                        "labels": { "nodes": [] },
                        "assignees": { "nodes": [] }
                      }
                    }
                  ]
                }
              }
            }
          }
        }
        """;

    /// <summary>
    /// A GitHub CLI whose answer under each query root the test changes between reads, counting how
    /// often each root was asked. Hand-written, because it holds state (<c>CONTRIBUTING.md</c>).
    /// </summary>
    private sealed class GhWhoseAnswersChange : IGhCliRunner
    {
        private readonly Dictionary<string, Func<string>> answers = [];

        private readonly Dictionary<string, int> asked = new() { ["user"] = 0, ["organization"] = 0 };

        public GhWhoseAnswersChange Answering(string ownerRoot, Func<string> answer)
        {
            answers[ownerRoot] = answer;

            return this;
        }

        public int Asked(string ownerRoot) => asked[ownerRoot];

        public Task<string> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken = default)
        {
            var ownerRoot = AsksUnder(args, "user") ? "user" : "organization";
            asked[ownerRoot]++;

            return Task.FromResult(answers[ownerRoot]());
        }
    }
}
