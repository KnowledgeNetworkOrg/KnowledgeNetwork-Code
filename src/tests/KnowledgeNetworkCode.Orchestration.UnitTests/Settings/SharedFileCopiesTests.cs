using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Settings;
using KnowledgeNetworkCode.Orchestration.Startup;
using KnowledgeNetworkCode.Orchestration.TestSupport.Builders;
using Microsoft.Extensions.Time.Testing;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

/// <summary>The copy of each project's shared file, what it keeps, and when it reads again.</summary>
public sealed class SharedFileCopiesTests
{
    private const string Repository = "owner/name";
    private const string Path = @"C:\projects\one";

    [Fact]
    public async Task ReadInBackground_TriedUnderFiveMinutes_StartsNoRead()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var copies = SharedFileCopiesBuilder.Refusing(folder, files, clock);

        files.Head = new RepositoryHead("main", "abc");
        await copies.ReadAsync(Path, Repository, null);
        files.Heads = 0;

        clock.Advance(TimeSpan.FromMinutes(4));
        copies.ReadInBackground(Path, Repository, null);
        await copies.ReadsUnderWay;

        files.Heads.ShouldBe(0);
    }

    [Fact]
    public async Task ReadInBackground_Stale_GivesTheOldCopyAtOnceAndReadsOnce()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var copies = SharedFileCopiesBuilder.Refusing(folder, files, clock);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, null);

        clock.Advance(TimeSpan.FromMinutes(6));
        files.Held = new TaskCompletionSource<RepositoryHead>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        files.File = new RepositoryFile("""{"Board":{}}""", "blob2", Unreadable: false);
        files.Heads = 0;

        copies.ReadInBackground(Path, Repository, null);
        copies.ReadInBackground(Path, Repository, null);

        copies.Find(Path, null)!.Text.ShouldBe("{}");

        files.Held.SetResult(new RepositoryHead("main", "def"));
        await copies.ReadsUnderWay;

        files.Heads.ShouldBe(1);
        copies.Find(Path, null)!.Text.ShouldBe("""{"Board":{}}""");
    }

    [Fact]
    public async Task ReadInBackground_FailedRead_DoesNotMakeTheNextAskReadAgain()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var copies = SharedFileCopiesBuilder.Refusing(folder, files, clock);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, null);

        clock.Advance(TimeSpan.FromMinutes(6));
        files.Failure = new GitHubCliException("GitHub is away.");
        files.Heads = 0;

        copies.ReadInBackground(Path, Repository, null);
        await copies.ReadsUnderWay;

        copies.ReadInBackground(Path, Repository, null);
        await copies.ReadsUnderWay;

        files.Heads.ShouldBe(1);
    }

    [Fact]
    public async Task ReadAsync_UnchangedCommit_DoesNotAskForTheFileAgain()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, null);

        files.Files = 0;
        await copies.ReadAsync(Path, Repository, null);

        files.Files.ShouldBe(0);
    }

    [Fact]
    public async Task ReadAsync_FailedRead_KeepsTheCopyAndRecordsTheSentence()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, null);

        files.Failure = new GitHubCliException("GitHub is away.");
        var copy = await copies.ReadAsync(Path, Repository, null);

        copy.Answer.ShouldBe(SharedFileAnswer.Text);
        copy.Text.ShouldBe("{}");
        copy.Failure.ShouldBe("GitHub is away.");
    }

    [Fact]
    public async Task ReadAsync_BranchGone_ClearsTheTextAndKeepsTheEarlierText()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, "gone");

        files.Head = new RepositoryHead("main", null);
        var copy = await copies.ReadAsync(Path, Repository, "gone");

        copy.Answer.ShouldBe(SharedFileAnswer.BranchGone);
        copy.Text.ShouldBeNull();
        copy.EarlierText.ShouldBe("{}");
    }

    [Fact]
    public async Task ReadAsync_BranchComesBack_GivesTextAgain()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, "release");

        files.Head = new RepositoryHead("main", null);
        await copies.ReadAsync(Path, Repository, "release");

        files.Head = new RepositoryHead("main", "abc");
        var copy = await copies.ReadAsync(Path, Repository, "release");

        copy.Answer.ShouldBe(SharedFileAnswer.Text);
        copy.Text.ShouldBe("{}");
    }

    [Fact]
    public async Task ReadAsync_ItsFileCannotBeParsed_CountsAsNoCopiesAndANewInstanceReadsTheSameFile()
    {
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(System.IO.Path.Combine(folder.Path, "data"));
        Directory.CreateDirectory(data.Path);
        File.WriteAllText(data.SharedFileCopies, """{ "Version": 99, "Copies": [] }""");

        var files = new PretendRepositoryFiles();
        var first = SharedFileCopiesBuilder.Refusing(folder, files);

        first.Find(Path, null).ShouldBeNull();

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await first.ReadAsync(Path, Repository, null);

        var second = SharedFileCopiesBuilder.Refusing(folder, files);

        second.Find(Path, null)!.Text.ShouldBe("{}");
    }

    [Fact]
    public async Task KeepOnly_ACopyNoProjectHas_IsDroppedAtTheNextWrite()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, null);

        copies.KeepOnly([(@"C:\projects\other", (string?)null)]);

        copies.Find(Path, null).ShouldBeNull();
    }

    [Fact]
    public async Task ReadAsync_PickOfTheDefaultBranch_IsKeptUnderThePickAndAsFollowingTheDefault()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var copies = SharedFileCopiesBuilder.Refusing(folder, files, clock);

        files.Head = new RepositoryHead("main", "abc");
        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, "main");

        copies.Find(Path, "main")!.Text.ShouldBe("{}");
        copies.Find(Path, null)!.Text.ShouldBe("{}");

        files.Heads = 0;
        clock.Advance(TimeSpan.FromMinutes(1));
        copies.ReadInBackground(Path, Repository, "main");
        await copies.ReadsUnderWay;

        files.Heads.ShouldBe(0);
    }

    [Fact]
    public async Task ReadAsync_WhateverGitHubAnswers_WritesNoFileButTheCopiesFile()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);

        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        await copies.ReadAsync(Path, Repository, "gone");

        files.File = null;
        files.Head = new RepositoryHead("main", "def");
        await copies.ReadAsync(Path, Repository, null);

        files.Head = new RepositoryHead("main", null);
        await copies.ReadAsync(Path, Repository, "gone");

        files.Failure = new GitHubCliException("GitHub is away.");
        await copies.ReadAsync(Path, Repository, "gone");

        Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories)
            .ShouldBe([DataFolder.Resolve(System.IO.Path.Combine(folder.Path, "data")).SharedFileCopies]);
    }

    [Fact]
    public async Task ReadAsync_ACallerStopsWaiting_TheReadStillEndsAndIsNotAFailure()
    {
        var files = new PretendRepositoryFiles();
        using var folder = new TempFolder();
        var copies = SharedFileCopiesBuilder.Refusing(folder, files);
        using var leaving = new CancellationTokenSource();

        files.File = new RepositoryFile("{}", "blob", Unreadable: false);
        files.Held = new TaskCompletionSource<RepositoryHead>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var waiting = copies.ReadAsync(Path, Repository, null, leaving.Token);
        await leaving.CancelAsync();

        await Should.ThrowAsync<TaskCanceledException>(waiting);

        files.Held.SetResult(new RepositoryHead("main", "abc"));
        await copies.ReadsUnderWay;

        var copy = copies.Find(Path, null)!;
        copy.Answer.ShouldBe(SharedFileAnswer.Text);
        copy.Failure.ShouldBeNull();
    }

    [Theory]
    [InlineData("""{ "Version": 1, "Copies": null }""")]
    [InlineData("""{ "Version": 1, "Copies": [ null ] }""")]
    [InlineData("""{ "Version": 1, "Copies": [ { "Path": "C:\\one", "Repository": "owner/name", "Answer": "Text", "Text": "{}" }, { "Path": "\u0000", "Repository": "owner/name" } ] }""")]
    [InlineData("{ not json")]
    public void Find_CopiesFileIsDamaged_CountsAsNoCopies(string text)
    {
        using var folder = new TempFolder();
        var data = DataFolder.Resolve(System.IO.Path.Combine(folder.Path, "data"));
        Directory.CreateDirectory(data.Path);
        File.WriteAllText(data.SharedFileCopies, text);

        var copies = SharedFileCopiesBuilder.Refusing(folder, new PretendRepositoryFiles());

        copies.Find(@"C:\one", null).ShouldBeNull();
        copies.Find(Path, null).ShouldBeNull();
    }
}
