using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

/// <summary>
/// The projects the app can show, and reading one by its node id.
/// </summary>
public sealed partial class GitHubBoardClientTests
{
    [Fact]
    public async Task GetProjectsAsync_OwnerAndViewer_MergesThemAndKeepsWhoOwnsEach()
    {
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>())
            .Returns(ProjectsResponse("user", ProjectNode("PVT_owner", "Owner board", "acme", "BOARD_LAYOUT", "acme/shop", 3)));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksTheViewer(args)), Arg.Any<CancellationToken>())
            .Returns(ProjectsResponse("viewer", string.Join(
                ", ",
                ProjectNode("PVT_owner", "Owner board", "acme", "TABLE_LAYOUT", "acme/shop", 9),
                ProjectNode("PVT_viewer", "My board", "cookc", "ROADMAP_LAYOUT", "cookc/tools", 4, number: 12))));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        var projects = await client.GetProjectsAsync("acme");

        // The same id reached through both reads is one board, and the first answer is kept.
        projects.Select(project => project.Id).ShouldBe(["PVT_owner", "PVT_viewer"]);
        projects[0].Owner.ShouldBe("acme");
        projects[0].Layout.ShouldBe("board");
        projects[0].Open.ShouldBe(3);
        projects[1].Owner.ShouldBe("cookc");
        projects[1].Layout.ShouldBe("roadmap");
        projects[1].Repository.ShouldBe("cookc/tools");
        projects[1].Open.ShouldBe(4);
        projects[1].Number.ShouldBe(12);
    }

    [Fact]
    public async Task GetProjectsAsync_OwnerIsAnOrganisation_AsksUnderTheOtherRoot()
    {
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>())
            .ThrowsAsync(UnknownOwner("User"));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>())
            .Returns(ProjectsResponse(
                "organization",
                ProjectNode("PVT_org", "Org board", "an-org", "BOARD_LAYOUT", "an-org/repo", 1)));
        gh.RunAsync(Arg.Is<IReadOnlyList<string>>(args => AsksTheViewer(args)), Arg.Any<CancellationToken>())
            .Returns("""{ "data": { "viewer": { "projectsV2": { "pageInfo": { "hasNextPage": false }, "nodes": [] } } } }""");
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        var projects = await client.GetProjectsAsync("an-org");

        projects.ShouldHaveSingleItem().Title.ShouldBe("Org board");
        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "user")), Arg.Any<CancellationToken>());
        await gh.Received(1).RunAsync(
            Arg.Is<IReadOnlyList<string>>(args => AsksUnder(args, "organization")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetBoardAsync_ProjectId_FindsWhereItLivesAndReadsIt()
    {
        var gh = new QueryGh(query => query.Contains("node(id: $id)")
            ? """{ "data": { "node": { "number": 7, "owner": { "login": "someone" } } } }"""
            : OneCardBoard("user"));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        var board = await client.GetBoardAsync("PVT_other");

        board.Title.ShouldBe("A project");
        gh.Queries.ShouldContain(query => query.Contains("node(id: $id)"));
        gh.Queries.ShouldContain(query => query.Contains("projectV2(number: $number)"));
    }

    [Fact]
    public async Task GetBoardAsync_UnknownProjectId_SaysGithubHasNoSuchProject()
    {
        // As gh really answers it: a NOT_FOUND error and a failed exit, not a null node.
        var gh = Substitute.For<IGhCliRunner>();
        gh.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException(
                "The GitHub CLI exited with code 1: Could not resolve to a node with the global id of 'PVT_gone'",
                notFound: true,
                notFoundIds: ["PVT_gone"]));
        var client = new GitHubBoardClient(gh, NullLogger<GitHubBoardClient>.Instance);

        var caught = await Should.ThrowAsync<ProjectBoardNotFoundException>(
            () => client.GetBoardAsync("PVT_gone"));

        caught.Message.ShouldBe("GitHub has no project PVT_gone.");
    }

    private static bool AsksTheViewer(IReadOnlyList<string> args) =>
        args.Any(argument => argument.StartsWith("query=") && argument.Contains("viewer {"));

    private static string ProjectNode(
        string id,
        string title,
        string owner,
        string layout,
        string repository,
        int open,
        int number = 1) => $$"""
        {
          "id": "{{id}}",
          "number": {{number}},
          "title": "{{title}}",
          "owner": { "login": "{{owner}}" },
          "views": { "nodes": [{ "layout": "{{layout}}" }] },
          "repositories": { "nodes": [{ "nameWithOwner": "{{repository}}" }] },
          "openItems": { "totalCount": {{open}} }
        }
        """;

    private static string ProjectsResponse(string root, string nodes) => $$"""
        {
          "data": {
            "{{root}}": {
              "projectsV2": {
                "pageInfo": { "hasNextPage": false },
                "nodes": [{{nodes}}]
              }
            }
          }
        }
        """;

    /// <summary>A GitHub CLI that answers by what the query asks, and records each one.</summary>
    private sealed class QueryGh(Func<string, string> answer) : IGhCliRunner
    {
        public List<string> Queries { get; } = [];

        public Task<string> RunAsync(
            IReadOnlyList<string> args,
            CancellationToken cancellationToken = default)
        {
            var query = args.First(argument => argument.StartsWith("query="));
            Queries.Add(query);

            return Task.FromResult(answer(query));
        }
    }
}
