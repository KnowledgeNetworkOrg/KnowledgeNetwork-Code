using KnowledgeNetworkCode.Orchestration.GitHub;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.GitHub;

/// <summary>The one GraphQL query each repository read makes, and what it takes from the answer.</summary>
public sealed class RepositoryFilesTests
{
    [Fact]
    public async Task HeadAsync_NoBranch_GivesTheDefaultBranchAndItsCommit()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"defaultBranchRef":{"name":"main","target":{"oid":"abc"}}}}}""");
        var files = new RepositoryFiles(gh);

        var head = await files.HeadAsync("owner/name");

        head.DefaultBranch.ShouldBe("main");
        head.Commit.ShouldBe("abc");
        gh.Calls.ShouldHaveSingleItem().ShouldContain(argument => argument.Contains("defaultBranchRef"));
    }

    [Fact]
    public async Task HeadAsync_BranchGiven_GivesThatBranchsCommit()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"defaultBranchRef":{"name":"main","target":{"oid":"abc"}},"ref":{"target":{"oid":"def"}}}}}""");
        var files = new RepositoryFiles(gh);

        var head = await files.HeadAsync("owner/name", "release");

        head.DefaultBranch.ShouldBe("main");
        head.Commit.ShouldBe("def");
        gh.Arguments("ref").ShouldBe("refs/heads/release");
    }

    [Fact]
    public async Task HeadAsync_BranchMissing_GivesNullCommit()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"defaultBranchRef":{"name":"main","target":{"oid":"abc"}},"ref":null}}}""");
        var files = new RepositoryFiles(gh);

        (await files.HeadAsync("owner/name", "gone")).Commit.ShouldBeNull();
    }

    [Fact]
    public async Task FileAsync_ATextBlob_GivesTheTextAndBlobId()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"object":{"text":"{}","oid":"blob1","isBinary":false,"isTruncated":false}}}}""");
        var files = new RepositoryFiles(gh);

        var file = await files.FileAsync("owner/name", "abc", ".kncode/settings.json");

        file.ShouldNotBeNull();
        file.Text.ShouldBe("{}");
        file.BlobId.ShouldBe("blob1");
        file.Unreadable.ShouldBeFalse();
        gh.Arguments("expression").ShouldBe("abc:.kncode/settings.json");
    }

    [Fact]
    public async Task FileAsync_NoSuchPath_GivesNull()
    {
        var gh = new ScriptedGh("""{"data":{"repository":{"object":null}}}""");
        var files = new RepositoryFiles(gh);

        (await files.FileAsync("owner/name", "abc", ".kncode/settings.json")).ShouldBeNull();
    }

    [Theory]
    [InlineData("""{"text":null,"oid":"blob1","isBinary":true,"isTruncated":false}""")]
    [InlineData("""{"text":null,"oid":"blob1","isBinary":false,"isTruncated":true}""")]
    [InlineData("""{}""")]
    public async Task FileAsync_AnUnreadableObject_GivesUnreadable(string item)
    {
        var gh = new ScriptedGh("""{"data":{"repository":{"object":""" + item + "}}}");
        var files = new RepositoryFiles(gh);

        var file = await files.FileAsync("owner/name", "abc", ".kncode/settings.json");

        file.ShouldNotBeNull();
        file.Unreadable.ShouldBeTrue();
        file.Text.ShouldBeNull();
    }

    [Fact]
    public async Task HeadAsync_BranchWithAQuote_PassesItAsAVariableAndNotInTheQuery()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"defaultBranchRef":{"name":"main","target":{"oid":"abc"}},"ref":{"target":{"oid":"def"}}}}}""");
        var files = new RepositoryFiles(gh);

        await files.HeadAsync("owner/name", "it's");

        var call = gh.Calls.ShouldHaveSingleItem();
        var query = call.First(argument => argument.StartsWith("query=", StringComparison.Ordinal));

        query.ShouldNotContain("it's");
        gh.Arguments("ref").ShouldBe("refs/heads/it's");
        call.Count(argument => argument.StartsWith("query=", StringComparison.Ordinal)).ShouldBe(1);
        call.ShouldNotContain("query=query");
    }

    [Fact]
    public async Task FileAsync_PathWithAQuote_PassesItAsAVariableAndNotInTheQuery()
    {
        var gh = new ScriptedGh("""{"data":{"repository":{"object":null}}}""");
        var files = new RepositoryFiles(gh);

        await files.FileAsync("owner/name", "abc", "it's.json");

        var call = gh.Calls.ShouldHaveSingleItem();

        call.First(argument => argument.StartsWith("query=", StringComparison.Ordinal)).ShouldNotContain("it's");
        gh.Arguments("expression").ShouldBe("abc:it's.json");
        call.Count(argument => argument.StartsWith("query=", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public async Task BranchesAsync_TextWithAQuote_PassesItAsAVariableAndNotInTheQuery()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"refs":{"nodes":[],"pageInfo":{"hasNextPage":false}}}}}""");
        var files = new RepositoryFiles(gh);

        await files.BranchesAsync("owner/name", "it's");

        var call = gh.Calls.ShouldHaveSingleItem();

        call.First(argument => argument.StartsWith("query=", StringComparison.Ordinal)).ShouldNotContain("it's");
        gh.Arguments("search").ShouldBe("it's");
        call.Count(argument => argument.StartsWith("query=", StringComparison.Ordinal)).ShouldBe(1);
    }

    [Fact]
    public async Task BranchesAsync_Text_GivesNamesAndMore()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"refs":{"nodes":[{"name":"main"},{"name":"feature"}],"pageInfo":{"hasNextPage":true}}}}}""");
        var files = new RepositoryFiles(gh);

        var branches = await files.BranchesAsync("owner/name", "fe");

        branches.Names.ShouldBe(["main", "feature"]);
        branches.More.ShouldBeTrue();
        gh.Arguments("search").ShouldBe("fe");
    }

    [Fact]
    public async Task HeadAsync_UnknownRepository_ThrowsNotFound()
    {
        var gh = new ScriptedGh(
            new GitHubCliException("GitHub has no repository owner/name that this account can see.", notFound: true));
        var files = new RepositoryFiles(gh);

        var thrown = await Should.ThrowAsync<GitHubCliException>(() => files.HeadAsync("owner/name"));

        thrown.NotFound.ShouldBeTrue();
    }

    [Fact]
    public async Task FolderAsync_AFolder_GivesItsEntries()
    {
        var gh = new ScriptedGh(
            """{"data":{"repository":{"object":{"entries":[{"name":"profile.json","type":"blob","oid":"b1"},{"name":"workflow","type":"tree","oid":"t1"}]}}}}""");
        var files = new RepositoryFiles(gh);

        var entries = await files.FolderAsync("owner/name", "abc", ".kncode/profiles/team");

        entries.ShouldNotBeNull();
        entries.Count.ShouldBe(2);
        entries[0].ShouldBe(new RepositoryFolderEntry("profile.json", false, "b1"));
        entries[1].ShouldBe(new RepositoryFolderEntry("workflow", true, "t1"));
        gh.Arguments("expression").ShouldBe("abc:.kncode/profiles/team");
    }

    [Fact]
    public async Task FolderAsync_NoSuchPath_GivesNull()
    {
        var gh = new ScriptedGh("""{"data":{"repository":{"object":null}}}""");
        var files = new RepositoryFiles(gh);

        (await files.FolderAsync("owner/name", "abc", "gone")).ShouldBeNull();
    }

    [Fact]
    public async Task FolderAsync_APathThatIsAFile_GivesNull()
    {
        var gh = new ScriptedGh("""{"data":{"repository":{"object":{}}}}""");
        var files = new RepositoryFiles(gh);

        (await files.FolderAsync("owner/name", "abc", "README.md")).ShouldBeNull();
    }

    [Fact]
    public async Task FolderAsync_GitHubFails_Throws()
    {
        var files = new RepositoryFiles(new ScriptedGh(new GitHubCliException("GitHub is away.")));

        await Should.ThrowAsync<GitHubCliException>(
            () => files.FolderAsync("owner/name", "abc", ".kncode/profiles"));
    }

    private sealed class ScriptedGh : IGhCliRunner
    {
        private readonly string? _answer;
        private readonly Exception? _failure;

        public ScriptedGh(string answer) => _answer = answer;

        public ScriptedGh(Exception failure) => _failure = failure;

        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<string> RunAsync(
            IReadOnlyList<string> args,
            CancellationToken cancellationToken = default)
        {
            Calls.Add(args);

            return _failure is not null
                ? Task.FromException<string>(_failure)
                : Task.FromResult(_answer!);
        }

        public string? Arguments(string name) =>
            Calls.SelectMany(call => call)
                .FirstOrDefault(argument => argument.StartsWith(name + "=", StringComparison.Ordinal))
                ?[(name.Length + 1)..];
    }
}
