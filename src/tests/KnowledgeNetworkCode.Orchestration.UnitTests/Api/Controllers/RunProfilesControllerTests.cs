using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Orchestration.GitHub;
using KnowledgeNetworkCode.Orchestration.Profiles;
using KnowledgeNetworkCode.Orchestration.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

/// <summary>What the person's own run profiles are answered and refused with.</summary>
public sealed class RunProfilesControllerTests
{
    private const string UserFile = "C:/user/.kncode/settings.json";

    private const string Commit = "abc1234";

    [Fact]
    public async Task Get_NoBoard_GivesTheOwnProfilesAndMarksTheDefault()
    {
        var built = New(Own("Mine", Profile("Mine", new HowARunGoes { Level = "Strict" }), Profile("Other")));

        var result = await built.Controller.Get(null, null, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.Profiles.Select(profile => (profile.Name, profile.IsDefault))
            .ShouldBe([("Mine", true), ("Other", false)]);
        view.Profiles[0].Values.Level.ShouldBe("Strict");
        view.DefaultProfile.ShouldBe("Mine");
        view.Problem.ShouldBeNull();
        view.Team.ShouldBeNull();
        view.TeamProblem.ShouldBeNull();
    }

    [Fact]
    public async Task Get_TheFileCannotBeRead_GivesTheProblemAndNoProfiles()
    {
        var built = New(new OwnRunProfiles(UserFile, [], null, "C:/user/.kncode/settings.json could not be read."));

        var result = await built.Controller.Get(null, null, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.Profiles.ShouldBeEmpty();
        view.Problem.ShouldBe("C:/user/.kncode/settings.json could not be read.");
    }

    [Fact]
    public async Task Get_ABoard_AddsThatProjectsTeamProfileNames()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null, Profile("Mine")), project, "acme/one", team: [("team", "{}")]);

        var result = await built.Controller.Get("acme", 1, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.Profiles.ShouldHaveSingleItem().Name.ShouldBe("Mine");
        view.Team.ShouldBe(["team", "default"]);
        view.TeamProblem.ShouldBeNull();
    }

    [Fact]
    public async Task Get_AKeyNoProjectHas_AnswersNotFound()
    {
        var built = New(Own(null));

        var result = await built.Controller.Get("acme", 9, CancellationToken.None);

        result.Result.ShouldBeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task Get_GitHubCannotBeRead_GivesTheOwnListWithTheTeamProblem()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null, Profile("Mine")), project, "acme/one");

        built.Files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub is away."));

        var result = await built.Controller.Get("acme", 1, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.Profiles.ShouldHaveSingleItem().Name.ShouldBe("Mine");
        view.Team.ShouldBeEmpty();
        view.TeamProblem.ShouldBe("Could not read acme/one on GitHub to find its profile. GitHub is away.");
    }

    [Fact]
    public async Task Get_AProjectWithNoRepository_GivesTheOwnListWithTheTeamProblem()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null, Profile("Mine")), project, repository: null, problem: "C:/one has no GitHub remote.");

        var result = await built.Controller.Get("acme", 1, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.Profiles.ShouldHaveSingleItem();
        view.Team.ShouldBeEmpty();
        view.TeamProblem.ShouldBe("C:/one has no GitHub remote.");
    }

    [Fact]
    public async Task GetTeam_ATeamProfile_GivesItsValues()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(
            Own(null),
            project,
            "acme/one",
            team: [("team", """{ "Level": "Strict", "ReviewRounds": 3, "Writer": { "Agent": "claude", "Model": "opus" } }""")]);

        var result = await built.Controller.GetTeam("team", "acme", 1, CancellationToken.None);

        var values = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfileValues>();

        values.Level.ShouldBe("Strict");
        values.ReviewRounds.ShouldBe(3);
        values.Writer.ShouldNotBeNull().Model.ShouldBe("opus");
        values.Judge.ShouldBeNull();
    }

    [Fact]
    public async Task GetTeam_Default_GivesTheShippedValues()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, "acme/one");

        var result = await built.Controller.GetTeam("default", "acme", 1, CancellationToken.None);

        var values = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfileValues>();

        values.Level.ShouldBe(HowARunGoes.ShippedDefault.Level);
        values.ReviewRounds.ShouldBe(HowARunGoes.ShippedDefault.ReviewRounds);
    }

    [Fact]
    public async Task GetTeam_NoSuchProfile_AnswersNotFound()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, "acme/one");

        var result = await built.Controller.GetTeam("gone", "acme", 1, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<NotFoundObjectResult>();

        ErrorOf(refused.Value).ShouldBe("There is no profile 'gone' in acme/one on GitHub.");
    }

    [Fact]
    public async Task GetTeam_GitHubFails_AnswersBadGateway()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, "acme/one");

        built.Files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub is away."));

        var result = await built.Controller.GetTeam("team", "acme", 1, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<ObjectResult>();

        refused.StatusCode.ShouldBe(502);
        ErrorOf(refused.Value).ShouldBe("Could not read acme/one on GitHub to find its profile. GitHub is away.");
    }

    [Fact]
    public async Task GetTeam_AProfileThatCannotBeRead_AnswersBadRequestWithTheSentence()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, "acme/one", team: [("team", "[1]")]);

        var result = await built.Controller.GetTeam("team", "acme", 1, CancellationToken.None);

        result.Result.ShouldBeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetTeam_NoBoardNamed_AnswersBadRequest()
    {
        var built = New(Own(null));

        var result = await built.Controller.GetTeam("team", null, null, CancellationToken.None);

        result.Result.ShouldBeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetTeam_AProjectWithNoRepository_AnswersBadRequestWithTheProblem()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, repository: null, problem: "C:/one has no GitHub remote.");

        var result = await built.Controller.GetTeam("team", "acme", 1, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        ErrorOf(refused.Value).ShouldBe("C:/one has no GitHub remote.");
    }

    [Fact]
    public async Task GetTeam_AKeyNoProjectHas_AnswersNotFound()
    {
        var built = New(Own(null));

        var result = await built.Controller.GetTeam("team", "acme", 9, CancellationToken.None);

        result.Result.ShouldBeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task Put_AProfile_StoresItsValuesAndGivesTheList()
    {
        var built = New(Own(null, Profile("Mine", new HowARunGoes { Level = "Strict" })));
        var values = new RunProfileValues
        {
            Level = "Strict",
            ReviewRounds = 2,
            Writer = new RunProfileRole { Agent = " claude ", Model = "opus", Effort = "high" },
            Judge = new RunProfileRole { Model = "no agent, so not set" },
        };

        var result = await built.Controller.Put("Mine", values, CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.Profiles.ShouldHaveSingleItem().Name.ShouldBe("Mine");
        await built.Store.Received(1).SaveProfileAsync(
            "Mine",
            Arg.Is<HowARunGoes>(saved =>
                saved.Level == "Strict"
                && saved.ReviewRounds == 2
                && saved.Writer != null
                && saved.Writer.Agent == "claude"
                && saved.Writer.Model == "opus"
                && saved.Writer.Effort == "high"
                && saved.Judge == null
                && saved.Reviewer == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Put_ARefusedValue_AnswersBadRequestWithTheSentence()
    {
        var built = New(Own(null));

        built.Store.SaveProfileAsync(Arg.Any<string>(), Arg.Any<HowARunGoes>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ArgumentException("The review level 'Loud' in Level is not a level this tool knows."));

        var result = await built.Controller.Put("Mine", new RunProfileValues { Level = "Loud" }, CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        ErrorOf(refused.Value).ShouldBe("The review level 'Loud' in Level is not a level this tool knows.");
    }

    [Fact]
    public async Task Put_ABadName_AnswersBadRequest()
    {
        var built = New(Own(null));

        built.Store.SaveProfileAsync("default", Arg.Any<HowARunGoes>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ArgumentException("'default' is the shipped profile's name; pick another."));

        var result = await built.Controller.Put("default", new RunProfileValues(), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        ErrorOf(refused.Value).ShouldBe("'default' is the shipped profile's name; pick another.");
    }

    [Fact]
    public async Task Put_TheFileCannotBeWritten_AnswersFiveHundredNamingIt()
    {
        var built = New(Own(null));
        var failure = new SettingsWriteException(UserFile, new IOException("disk is full"));

        built.Store.SaveProfileAsync(Arg.Any<string>(), Arg.Any<HowARunGoes>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(failure);

        var result = await built.Controller.Put("Mine", new RunProfileValues(), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<ObjectResult>();

        refused.StatusCode.ShouldBe(500);
        ErrorOf(refused.Value).ShouldBe($"Could not write {UserFile}. {failure.Message}");
    }

    [Fact]
    public async Task Rename_AnOwnProfile_GivesTheList()
    {
        var built = New(Own("Fresh", Profile("Fresh")));

        var result = await built.Controller.Rename("Mine", new RenameRunProfileRequest("Fresh"), CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.DefaultProfile.ShouldBe("Fresh");
        await built.Store.Received(1).RenameAsync("Mine", "Fresh", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rename_ANameTaken_AnswersConflict()
    {
        var built = New(Own(null));

        built.Store.RenameAsync("Mine", "Other", Arg.Any<CancellationToken>())
            .ThrowsAsync(new RunProfileNameTakenException("Other"));

        var result = await built.Controller.Rename("Mine", new RenameRunProfileRequest("Other"), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<ConflictObjectResult>();

        ErrorOf(refused.Value).ShouldBe("You already have a run profile named 'Other'.");
    }

    [Fact]
    public async Task Rename_ABadName_AnswersBadRequest()
    {
        var built = New(Own(null));

        built.Store.RenameAsync("Mine", " ", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ArgumentException("A profile needs a name."));

        var result = await built.Controller.Rename("Mine", new RenameRunProfileRequest(" "), CancellationToken.None);

        result.Result.ShouldBeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task Rename_ANameNobodyHas_AnswersNotFound()
    {
        var built = New(Own(null));

        built.Store.RenameAsync("Gone", "Fresh", Arg.Any<CancellationToken>())
            .ThrowsAsync(new RunProfileMissingException("Gone"));

        var result = await built.Controller.Rename("Gone", new RenameRunProfileRequest("Fresh"), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<NotFoundObjectResult>();

        ErrorOf(refused.Value).ShouldBe("You have no run profile named 'Gone'.");
    }

    [Fact]
    public async Task Rename_AProjectsPersonalFileCannotBeWritten_AnswersFiveHundredNamingIt()
    {
        var built = New(Own(null));
        var failure = new SettingsWriteException("C:/one/.kncode/settings.local.json", new IOException("locked"));

        built.Store.RenameAsync("Mine", "Fresh", Arg.Any<CancellationToken>()).ThrowsAsync(failure);

        var result = await built.Controller.Rename("Mine", new RenameRunProfileRequest("Fresh"), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<ObjectResult>();

        refused.StatusCode.ShouldBe(500);
        ErrorOf(refused.Value).ShouldBe($"Could not write C:/one/.kncode/settings.local.json. {failure.Message}");
    }

    [Fact]
    public async Task Delete_AnOwnProfile_GivesTheList()
    {
        var built = New(Own(null, Profile("Other")));

        var result = await built.Controller.Delete("Mine", CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.Profiles.ShouldHaveSingleItem().Name.ShouldBe("Other");
        await built.Store.Received(1).DeleteAsync(
            "Mine",
            Arg.Any<Func<ListedProject, CancellationToken, Task<bool>>?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_ANameNobodyHas_AnswersNotFound()
    {
        var built = New(Own(null));

        built.Store.DeleteAsync("Gone", Arg.Any<Func<ListedProject, CancellationToken, Task<bool>>?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new RunProfileMissingException("Gone"));

        var result = await built.Controller.Delete("Gone", CancellationToken.None);

        result.Result.ShouldBeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task Delete_AProjectsTeamHasOneOfThatName_ItsPickStays()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, "acme/one", team: [("Mine", "{}")]);
        Func<ListedProject, CancellationToken, Task<bool>>? teamHas = null;

        CaptureTeamHas(built, given => teamHas = given);

        await built.Controller.Delete("mine", CancellationToken.None);

        teamHas.ShouldNotBeNull();
        (await teamHas(project, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task Delete_AProjectsTeamHasNoneOfThatName_ItsPickGoes()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, "acme/one", team: [("Other", "{}")]);
        Func<ListedProject, CancellationToken, Task<bool>>? teamHas = null;

        CaptureTeamHas(built, given => teamHas = given);

        await built.Controller.Delete("Mine", CancellationToken.None);

        teamHas.ShouldNotBeNull();
        (await teamHas(project, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task Delete_GitHubCannotBeReadForAProject_ItsPickStays()
    {
        var project = ListedBoardsBuilder.Project(ListedBoardsBuilder.Entry("acme", 1), "C:/one");
        var built = New(Own(null), project, "acme/one");
        Func<ListedProject, CancellationToken, Task<bool>>? teamHas = null;

        built.Files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new GitHubCliException("GitHub is away."));
        CaptureTeamHas(built, given => teamHas = given);

        await built.Controller.Delete("Mine", CancellationToken.None);

        teamHas.ShouldNotBeNull();
        (await teamHas(project, CancellationToken.None)).ShouldBeTrue();
    }

    [Fact]
    public async Task SetDefault_AnOwnProfile_MarksItAndGivesTheList()
    {
        var built = New(Own("Mine", Profile("Mine")));

        var result = await built.Controller.SetDefault(new SetDefaultRunProfileRequest("Mine"), CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.DefaultProfile.ShouldBe("Mine");
        view.Profiles.ShouldHaveSingleItem().IsDefault.ShouldBeTrue();
        await built.Store.Received(1).SetDefaultAsync("Mine", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetDefault_ANullName_ClearsIt()
    {
        var built = New(Own(null, Profile("Mine")));

        var result = await built.Controller.SetDefault(new SetDefaultRunProfileRequest(null), CancellationToken.None);

        var view = result.Result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<RunProfilesView>();

        view.DefaultProfile.ShouldBeNull();
        await built.Store.Received(1).SetDefaultAsync(null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetDefault_NotOneOfTheirOwn_AnswersBadRequest()
    {
        var built = New(Own(null));

        built.Store.SetDefaultAsync("Team", Arg.Any<CancellationToken>())
            .ThrowsAsync(new ArgumentException("You have no run profile named 'Team'."));

        var result = await built.Controller.SetDefault(new SetDefaultRunProfileRequest("Team"), CancellationToken.None);

        var refused = result.Result.ShouldBeOfType<BadRequestObjectResult>();

        ErrorOf(refused.Value).ShouldBe("You have no run profile named 'Team'.");
    }

    private static void CaptureTeamHas(
        Built built,
        Action<Func<ListedProject, CancellationToken, Task<bool>>?> keep) =>
        built.Store
            .When(store => store.DeleteAsync(
                Arg.Any<string>(),
                Arg.Any<Func<ListedProject, CancellationToken, Task<bool>>?>(),
                Arg.Any<CancellationToken>()))
            .Do(call => keep(call.ArgAt<Func<ListedProject, CancellationToken, Task<bool>>?>(1)));

    private static string? ErrorOf(object? value) =>
        value!.GetType().GetProperty("error")!.GetValue(value) as string;

    private static OwnRunProfile Profile(string name, HowARunGoes? values = null) =>
        new(name, values ?? new HowARunGoes(), []);

    private static OwnRunProfiles Own(string? defaultName, params OwnRunProfile[] profiles) =>
        new(UserFile, profiles, defaultName, null);

    private static Built New(
        OwnRunProfiles own,
        ListedProject? project = null,
        string? repository = null,
        string? problem = null,
        (string Name, string Json)[]? team = null)
    {
        var store = Substitute.For<IRunProfileStore>();
        store.Read().Returns(own);

        var listed = Substitute.For<IListedProjects>();

        if (project is { Key: { } key })
        {
            listed.Find(key.Owner, key.Number).Returns(project);
            listed.All.Returns([project]);
            listed.RepositoryAsync(project, Arg.Any<CancellationToken>())
                .Returns(new ProjectRepository(repository, problem));
        }
        else
        {
            listed.All.Returns([]);
            listed.Find(Arg.Any<string>(), Arg.Any<int>()).Returns((ListedProject?)null);
        }

        var files = TeamFiles(team ?? []);
        var lookup = new ProfileLookup(files);
        var reader = new ProjectProfileReader(Substitute.For<IHowARunGoesSource>(), lookup, store);

        return new Built(
            new RunProfilesController(store, listed, reader, lookup, NullLogger<RunProfilesController>.Instance),
            store,
            files);
    }

    private static IRepositoryFiles TeamFiles(params (string Name, string Json)[] profiles)
    {
        var files = Substitute.For<IRepositoryFiles>();

        files.HeadAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new RepositoryHead("main", Commit));
        files.FolderAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>(null));
        files.FolderAsync(Arg.Any<string>(), Commit, ".kncode/profiles", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>(
                [.. profiles.Select(profile => new RepositoryFolderEntry(profile.Name, true, null))]));

        foreach (var (name, json) in profiles)
        {
            var folder = $".kncode/profiles/{name}";

            files.FolderAsync(Arg.Any<string>(), Commit, folder, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<RepositoryFolderEntry>?>(
                    [new RepositoryFolderEntry("profile.json", false, "profile-blob")]));
            files.FileAsync(Arg.Any<string>(), Commit, $"{folder}/profile.json", Arg.Any<CancellationToken>())
                .Returns(new RepositoryFile(json, "profile-blob", false));
        }

        return files;
    }

    private sealed record Built(RunProfilesController Controller, IRunProfileStore Store, IRepositoryFiles Files);
}
