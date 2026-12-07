using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Settings;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Settings;

/// <summary>What the Settings view shows of a project's profile: its unread keys and the switch.</summary>
public sealed class ProjectProfileReaderTests
{
    private static readonly ProjectRepository Repository = new("acme/one", null);

    [Fact]
    public async Task ReadAsync_AnOwnProfileKeyTheToolDoesNotRead_IsListedWithTheUserFile()
    {
        const string userFile = "C:/user/.kncode/settings.json";
        var project = Project();
        var howARunGoes = Substitute.For<IHowARunGoesSource>();
        howARunGoes.ForProjectAsync(project, Repository, "acme/one", null, Arg.Any<CancellationToken>())
            .Returns(new HowARunGoesFound(
                new FoundProfile(
                    new ProfileUsed { Name = "mine", IsOwn = true },
                    new HowARunGoes(),
                    ["Unknown"]),
                null,
                null,
                project.PersonalFile));

        var view = await Reader(howARunGoes, new OwnRunProfiles(userFile, [], null, null))
            .ReadAsync(project, Repository);

        view.ProfileIsOwn.ShouldBeTrue();
        view.Unread.ShouldBe([new UnreadProfileKey("Unknown", userFile)]);
    }

    [Fact]
    public async Task ReadAsync_APersonalFileThatCannotBeRead_OffersNoSwitch()
    {
        const string problem =
            "/projects/.kncode/settings.local.json could not be read, so your own settings for this "
            + "project cannot be applied. Fix or remove it.";
        var project = Project() with { OverridesProblem = problem };
        var howARunGoes = Substitute.For<IHowARunGoesSource>();
        howARunGoes.ForProjectAsync(project, Repository, "acme/one", null, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ArgumentException(problem));

        var view = await Reader(howARunGoes).ReadAsync(project, Repository);

        view.CanSwitch.ShouldBeFalse();
        view.Problem.ShouldBe(problem);
        view.Values.ShouldBeEmpty();
    }

    private static ListedProject Project() =>
        ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");

    private static ProjectProfileReader Reader(IHowARunGoesSource howARunGoes, OwnRunProfiles? own = null)
    {
        var store = Substitute.For<IRunProfileStore>();
        store.Read().Returns(own ?? new OwnRunProfiles("C:/user/.kncode/settings.json", [], null, null));

        var files = Substitute.For<IRepositoryFiles>();
        files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead("main", "abc1234"));
        files.FolderAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>([]));

        return new ProjectProfileReader(howARunGoes, new ProfileLookup(files), store);
    }
}
