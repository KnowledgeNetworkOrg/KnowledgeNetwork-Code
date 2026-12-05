using KnowledgeNetwork.Orchestration.GitHub;
using KnowledgeNetwork.Orchestration.Profiles;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Settings;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.UnitTests.Settings;

/// <summary>What the Settings view shows of the personal file: its unread keys and the switch.</summary>
public sealed class ProjectProfileReaderTests
{
    private static readonly ProjectRepository Repository = new("acme/one", null);

    [Fact]
    public async Task ReadAsync_AnOverrideKeyTheToolDoesNotRead_IsListedWithThePersonalFile()
    {
        var project = Project() with { OverrideUnreadKeys = ["Unknown"] };
        var howARunGoes = Substitute.For<IHowARunGoesSource>();
        howARunGoes.ForProjectAsync(project, Repository, "acme/one", Arg.Any<CancellationToken>())
            .Returns(new HowARunGoesFound(
                new FoundProfile(
                    new ProfileUsed { Name = "team", Repository = "acme/one", Commit = "abc1234" },
                    new HowARunGoes(),
                    []),
                new HowARunGoes(),
                null,
                null,
                project.PersonalFile));

        var view = await Reader(howARunGoes).ReadAsync(project, Repository);

        view.Unread.ShouldBe([new UnreadProfileKey("Unknown", project.PersonalFile)]);
    }

    [Fact]
    public async Task ReadAsync_APersonalFileThatCannotBeRead_OffersNoSwitch()
    {
        const string problem =
            "/projects/.kncode/settings.local.json could not be read, so your own settings for this "
            + "project cannot be applied. Fix or remove it.";
        var project = Project() with { OverridesProblem = problem };
        var howARunGoes = Substitute.For<IHowARunGoesSource>();
        howARunGoes.ForProjectAsync(project, Repository, "acme/one", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ArgumentException(problem));

        var view = await Reader(howARunGoes).ReadAsync(project, Repository);

        view.CanSwitch.ShouldBeFalse();
        view.Problem.ShouldBe(problem);
        view.Values.ShouldBeEmpty();
    }

    private static ListedProject Project() =>
        ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");

    private static ProjectProfileReader Reader(IHowARunGoesSource howARunGoes)
    {
        var files = Substitute.For<IRepositoryFiles>();
        files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead("main", "abc1234"));
        files.FolderAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>([]));

        return new ProjectProfileReader(howARunGoes, new ProfileLookup(files));
    }
}
