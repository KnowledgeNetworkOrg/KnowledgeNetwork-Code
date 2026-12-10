using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhatDidThisStepSayTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    [Fact]
    public async Task RunAsync_UnknownRun_RefusesAsNoSuchThing()
    {
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(Substitute.For<IRunCoordinator>(), commits, "missing", "1");

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("missing");
        NoWordsRead(commits);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData(" 2")]
    [InlineData("99999999999")]
    public async Task RunAsync_StepNotAWholeNumber_RefusesAsWrongInput(string step)
    {
        var run = RunBuilder.Usual().Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id, step);

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.WrongInput);
        answer.Refusal.Sentence.ShouldContain("whole number");
        NoWordsRead(commits);
    }

    [Fact]
    public async Task RunAsync_StepNotInTheRun_RefusesAsNoSuchThingAndListsTheStepIds()
    {
        var run = RunBuilder.WithSteps(StepBuilder.Prepare(), StepBuilder.Plan()).Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id, "99");

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("no step with the id 99");
        answer.Refusal.Sentence.ShouldContain("1, 2");
        NoWordsRead(commits);
    }

    [Fact]
    public async Task RunAsync_StepWithSealedWords_GivesItsNameKindStateAndWords()
    {
        using var folder = new TempFolder();
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .InDirectory(folder.Path)
            .Build();

        var sealedCommit = await commits.SealWordsAsync(run, 1, "1. Read the card.");
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, sealedCommit, null);

        var step = run.Steps[1];
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);

        var facts = await FactsOf(coordinator, commits, run.Id, step.Id.ToString());

        facts.Run.ShouldBe(run.Id);
        facts.CardNumber.ShouldBe(run.CardNumber);
        facts.Step.ShouldBe(step.Id);
        facts.Name.ShouldBe(step.Name);
        facts.Kind.ShouldBe(step.Kind);
        facts.State.ShouldBe(RunStepState.Succeeded);
        facts.Words.ShouldBe("1. Read the card.");
    }

    [Fact]
    public async Task RunAsync_TwoStepsWithWords_GivesOnlyTheOneAsked()
    {
        using var folder = new TempFolder();
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan(), StepBuilder.Edit())
            .CutFrom("main", "base")
            .InDirectory(folder.Path)
            .Build();

        // Ids that are not their places, so a lookup by list position cannot pass for one by id.
        run = run
            .WithStep(1, step => step with { Id = 7 })
            .WithStep(2, step => step with { Id = 9 });

        var first = await commits.SealWordsAsync(run, 1, "The plan.");
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, first, null);
        var second = await commits.SealWordsAsync(run, 2, "The edit.");
        run = run.Succeeded(2, "Made the edit.").Recording(2, second, null);
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);

        var facts = await FactsOf(coordinator, commits, run.Id, run.Steps[2].Id.ToString());

        facts.Words.ShouldBe("The edit.");
        facts.Words.ShouldNotContain("The plan.");
    }

    [Theory]
    [InlineData(RunStepState.Waiting)]
    [InlineData(RunStepState.Running)]
    public async Task RunAsync_StepThatHasNotEnded_GivesItsStateAndNoWords(RunStepState state)
    {
        using var folder = new TempFolder();
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .InDirectory(folder.Path)
            .Build();

        run = state == RunStepState.Running
            ? run.Starting(1)
            : run.WithStep(1, step => step with { State = RunStepState.Waiting });

        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var facts = await FactsOf(coordinator, commits, run.Id, run.Steps[1].Id.ToString());

        facts.State.ShouldBe(state);
        facts.Words.ShouldBeEmpty();
        NoWordsRead(commits);
    }

    [Fact]
    public async Task RunAsync_CommitHoldsNoFileForTheStep_GivesNoWords()
    {
        using var folder = new TempFolder();
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .InDirectory(folder.Path)
            .Build();

        var commit = await commits.HeadAsync(folder.Path);
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, commit, null);
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);

        var facts = await FactsOf(coordinator, commits, run.Id, run.Steps[1].Id.ToString());

        facts.Words.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunAsync_WorkingCopyNotSetOrNotOnDisk_RefusesAsNoSuchThingAndSaysWhy(
        bool folderWasDeleted)
    {
        using var folder = new TempFolder();
        var missing = Path.Combine(folder.Path, "gone");
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .InDirectory(folderWasDeleted ? missing : null)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id, run.Steps[1].Id.ToString());

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("no longer holds");
        answer.Refusal.Sentence.ShouldNotContain(missing);
        NoWordsRead(commits);
    }

    [Fact]
    public async Task RunAsync_RunThatNeverHadAWorkingCopy_GivesItsStateAndNoWords()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var facts = await FactsOf(coordinator, commits, run.Id, run.Steps[1].Id.ToString());

        facts.State.ShouldBe(RunStepState.Waiting);
        facts.Words.ShouldBeEmpty();
        NoWordsRead(commits);
    }

    [Fact]
    public async Task RunAsync_WorkingCopyGoneAndRunHasAPullRequest_NamesThePullRequest()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .OpeningPullRequest(12)
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id, run.Steps[1].Id.ToString());

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("#12");
        NoWordsRead(commits);
    }

    [Fact]
    public async Task RunAsync_WrongStepOnARunWithNoWorkingCopy_TellsTheStepFirst()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .Build();
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var commits = Substitute.For<IStepCommits>();

        var answer = await Ask(coordinator, commits, run.Id, "99");

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("no step with the id 99");
        answer.Refusal.Sentence.ShouldNotContain("working copy");
        NoWordsRead(commits);
    }

    [Fact]
    public async Task RunAsync_GitCannotBeRun_RefusesAsFailedAndKeepsGitsOwnWordsOut()
    {
        using var folder = new TempFolder();
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .InDirectory(folder.Path)
            .Build();
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, "abc123", null);
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);
        var failure = new GitCommandException(
            "git failed",
            GitFailure.Unknown,
            128,
            $"fatal: detected dubious ownership in repository at '{folder.Path}'");
        var commits = Substitute.For<IStepCommits>();
        commits.FileAsync(
                folder.Path,
                "abc123",
                Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns<Task<string>>(_ => Task.FromException<string>(failure));

        var answer = await Ask(coordinator, commits, run.Id, run.Steps[1].Id.ToString());

        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.Failed);
        answer.Refusal.Sentence.ShouldContain("could not be read");
        answer.Refusal.Sentence.ShouldNotContain(folder.Path);
        answer.Refusal.Sentence.ShouldNotContain("dubious");
    }

    [Fact]
    public async Task RunAsync_Always_DoesNotAskTheCoordinatorForEveryStepsWords()
    {
        using var folder = new TempFolder();
        var commits = new InMemoryStepCommits();
        commits.Start(folder.Path);
        var run = RunBuilder
            .WithSteps(StepBuilder.Prepare(), StepBuilder.Plan())
            .CutFrom("main", "base")
            .InDirectory(folder.Path)
            .Build();
        var sealedCommit = await commits.SealWordsAsync(run, 1, "The plan.");
        run = run.Succeeded(1, "Wrote a plan.").Recording(1, sealedCommit, null);
        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);

        await Ask(coordinator, commits, run.Id, run.Steps[1].Id.ToString());

        await coordinator.DidNotReceive().WordsAsync(
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private static async Task<StepSaid> FactsOf(
        IRunCoordinator coordinator,
        IStepCommits commits,
        string id,
        string step)
    {
        var answer = await Ask(coordinator, commits, id, step);

        answer.Refusal.ShouldBeNull();
        return answer.Facts.ShouldBeOfType<StepSaid>();
    }

    private static void NoWordsRead(IStepCommits commits) =>
        commits.ReceivedCalls().ShouldBeEmpty();

    private static Task<CommandAnswer> Ask(
        IRunCoordinator coordinator, IStepCommits commits, string id, string step) =>
        new CommandCatalogue(
                [new WhatDidThisStepSay(coordinator, commits)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "what_did_this_step_say",
                new Dictionary<string, string> { ["run"] = id, ["step"] = step },
                Caller,
                CancellationToken.None);
}
