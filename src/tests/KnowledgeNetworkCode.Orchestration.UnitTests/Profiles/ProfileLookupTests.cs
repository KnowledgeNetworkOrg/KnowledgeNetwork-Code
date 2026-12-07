using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Profiles;

public sealed class ProfileLookupTests
{
    private static readonly ProfileSource Card = new("owner/card", null);
    private static readonly ProfileSource Home = new("owner/home", "picked");

    [Fact]
    public async Task FindAsync_TheCardsRepositoryHasIt_TakesThatCopy()
    {
        var files = Files();
        Head(files, "owner/card", null, "c1");
        Head(files, "owner/home", "picked", "h1");
        Profile(files, "owner/card", "c1", "team", """{ "Writer": { "Agent": "opencode" } }""");

        var found = await new ProfileLookup(files).FindAsync([Card, Home], ["team"]);

        found!.Used.Repository.ShouldBe("owner/card");
        found.Used.Commit.ShouldBe("c1");
        found.Values.Writer!.Agent.ShouldBe("opencode");
    }

    [Fact]
    public async Task FindAsync_TheSameRepositoryTwice_IsReadOnceAtThePickedBranch()
    {
        var files = Files();
        Head(files, "owner/card", "picked", "c1");
        Profile(files, "owner/card", "c1", "team", """{ "Writer": { "Agent": "claude" } }""");

        var found = await new ProfileLookup(files).FindAsync(
            [new ProfileSource("owner/card", null), new ProfileSource("OWNER/CARD", "picked")],
            ["team"]);

        found.ShouldNotBeNull();
        await files.Received(1).HeadAsync("owner/card", "picked", Arg.Any<CancellationToken>());
        await files.DidNotReceive().HeadAsync("owner/card", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FindAsync_TheNameIsMissing_FallsToTheNext()
    {
        var files = Files();
        Head(files, "owner/card", null, "c1");
        Profile(files, "owner/card", "c1", "default", """{ "Level": "Strict" }""");

        var found = await new ProfileLookup(files).FindAsync([Card], ["team", "default"]);

        found!.Used.Name.ShouldBe("default");
        found.Used.AskedFor.ShouldBe("team");
        found.Values.Level.ShouldBe("Strict");
    }

    [Fact]
    public async Task FindAsync_TheFolderHasNoProfileJson_IsNotAProfile()
    {
        var files = Files();
        Head(files, "owner/card", null, "c1");
        Folder(files, "owner/card", "c1", ".kncode/profiles/team", [new("README.md", false, "b1")]);

        var found = await new ProfileLookup(files).FindAsync([Card], ["team"]);

        found.ShouldBeNull();
    }

    [Fact]
    public async Task FindAsync_ProfileJsonIsNotAnObject_Refuses()
    {
        var files = Files();
        Head(files, "owner/card", null, "c1");
        Profile(files, "owner/card", "c1", "team", """["claude"]""");

        var refused = await Should.ThrowAsync<ArgumentException>(
            () => new ProfileLookup(files).FindAsync([Card], ["team"]));

        refused.Message.ShouldStartWith(
            ".kncode/profiles/team in owner/card at c1 could not be read as a profile.");
    }

    [Fact]
    public async Task FindAsync_WorkflowAndContext_RecordTheirBlobIds()
    {
        var files = Files();
        Head(files, "owner/card", null, "c1");
        Folder(
            files,
            "owner/card",
            "c1",
            ".kncode/profiles/team",
            [
                new("profile.json", false, "p1"),
                new("workflow.json", false, "w1"),
                new("context.md", false, "m1"),
            ]);
        File(files, "owner/card", "c1", ".kncode/profiles/team/profile.json", """{ "Level": "Strict" }""");

        var found = await new ProfileLookup(files).FindAsync([Card], ["team"]);

        found!.Used.WorkflowBlob.ShouldBe("w1");
        found.Used.ContextBlob.ShouldBe("m1");
    }

    [Fact]
    public async Task FindAsync_ANameWithOtherCharacters_IsNeverLookedUp()
    {
        var files = Files();

        var found = await new ProfileLookup(files).FindAsync([Card], ["../team"]);

        found.ShouldBeNull();
        await files.DidNotReceive().HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FindAsync_ARepositoryWithNoCommit_HasNoProfiles()
    {
        var files = Files();
        Head(files, "owner/card", null, null);

        var found = await new ProfileLookup(files).FindAsync([Card], ["team"]);

        found.ShouldBeNull();
    }

    [Fact]
    public async Task FindAsync_AGitHubFailure_WrapsItsSentence()
    {
        var files = Files();
        files.HeadAsync("owner/card", null, Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub is away."));

        var refused = await Should.ThrowAsync<GitHubCliException>(
            () => new ProfileLookup(files).FindAsync([Card], ["team"]));

        refused.Message.ShouldBe("Could not read owner/card on GitHub to find its profile. GitHub is away.");
    }

    [Fact]
    public async Task NamesAsync_TheProfileFolders_AreListed()
    {
        var files = Files();
        Head(files, "owner/card", null, "c1");
        Folder(
            files,
            "owner/card",
            "c1",
            ".kncode/profiles",
            [new("team", true, null), new("README.md", false, "b"), new("other", true, null)]);

        var names = await new ProfileLookup(files).NamesAsync("owner/card", null);

        names.ShouldBe(["other", "team"]);
    }

    [Fact]
    public async Task FindAsync_TheShippedDefault_IsUsedWhenNoRepositoryHasDefault()
    {
        var files = Files();
        Head(files, "owner/card", null, "c1");
        Folder(files, "owner/card", "c1", ".kncode/profiles/default", null);

        var found = await new ProfileLookup(files).FindAsync([Card], ["team", "default"]);

        found!.Used.Name.ShouldBe("default");
        found.Used.Repository.ShouldBeNull();
        found.Values.Level.ShouldBe("Balanced");
    }

    private static IRepositoryFiles Files() => Substitute.For<IRepositoryFiles>();

    private static void Head(IRepositoryFiles files, string repository, string? branch, string? commit) =>
        files.HeadAsync(repository, branch, Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead("main", commit));

    private static void Folder(
        IRepositoryFiles files,
        string repository,
        string commit,
        string path,
        IReadOnlyList<RepositoryFolderEntry>? entries) =>
        files.FolderAsync(repository, commit, path, Arg.Any<CancellationToken>()).Returns(entries);

    private static void File(IRepositoryFiles files, string repository, string commit, string path, string text) =>
        files.FileAsync(repository, commit, path, Arg.Any<CancellationToken>())
            .Returns(new RepositoryFile(text, "p1", false));

    private static void Profile(
        IRepositoryFiles files,
        string repository,
        string commit,
        string name,
        string json)
    {
        Folder(
            files,
            repository,
            commit,
            $".kncode/profiles/{name}",
            [new("profile.json", false, "p1")]);
        File(files, repository, commit, $".kncode/profiles/{name}/profile.json", json);
    }
}
