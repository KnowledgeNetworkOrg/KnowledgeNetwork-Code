using KnowledgeNetworkCode.Capabilities;
using KnowledgeNetworkCode.Orchestration.Commands;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Commands;

public sealed class WhatDidTheReviewersFindTests
{
    private static readonly Caller Caller = new("caller-1", "The caller");

    [Fact]
    public async Task RunAsync_UnknownRun_RefusesAsNoSuchThing()
    {
        var coordinator = Substitute.For<IRunCoordinator>();

        var answer = await Ask(coordinator, "missing");

        answer.Facts.ShouldBeNull();
        answer.Refusal.ShouldNotBeNull();
        answer.Refusal!.Kind.ShouldBe(RefusalKind.NoSuchThing);
        answer.Refusal.Sentence.ShouldContain("missing");
    }

    [Fact]
    public async Task RunAsync_RunWithFindings_GivesOneRowForEachWithBucketStatusAndStep()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Review())
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with
            {
                Round = 1,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Bucket = FindingBucket.MustFix,
                            What = "The first finding.",
                            File = "a.cs",
                            Line = 4,
                        },
                        new FindingReport
                        {
                            Bucket = FindingBucket.Nit,
                            What = "The second finding.",
                        },
                    ],
                },
            });

        var facts = await FactsOf(run);

        facts.Run.ShouldBe(run.Id);
        facts.Count.ShouldBe(2);
        facts.Findings.Count.ShouldBe(2);
        facts.Findings[0].Bucket.ShouldBe(FindingBucket.MustFix);
        facts.Findings[0].Status.ShouldBe(FindingStatus.Open);
        facts.Findings[0].File.ShouldBe("a.cs");
        facts.Findings[0].Line.ShouldBe(4);
        facts.Findings[0].RaisedBy.ShouldBe(run.Steps[1].Id);
        facts.Findings[0].RaisedByKind.ShouldBe(RunStepKind.Review);
        facts.Findings[0].RaisedByRole.ShouldBe(ReviewerRole.Journey);
        facts.Findings[1].Bucket.ShouldBe(FindingBucket.Nit);
    }

    [Fact]
    public async Task RunAsync_RunWithNoFindings_GivesAnEmptyList()
    {
        var run = RunBuilder.Usual().Build();

        var facts = await FactsOf(run);

        facts.Count.ShouldBe(0);
        facts.Findings.ShouldBeEmpty();
    }

    [Fact]
    public async Task RunAsync_CheckFinding_CarriesTheFailureAndSaysACheckRaisedIt()
    {
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Check())
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Bucket = FindingBucket.MustFix,
                            What = "A test fails.",
                            Failure = "Tests.TheBuild",
                            File = "b.cs",
                            Line = 9,
                        },
                    ],
                },
            });

        var finding = (await FactsOf(run)).Findings.Single();

        finding.Failure.ShouldBe("Tests.TheBuild");
        finding.Bucket.ShouldBe(FindingBucket.MustFix);
        finding.Status.ShouldBe(FindingStatus.Open);
        finding.RaisedByKind.ShouldBe(RunStepKind.Check);
        finding.RaisedByRole.ShouldBeNull();
    }

    [Fact]
    public async Task RunAsync_Always_LeavesOutEachFindingsHistory()
    {
        const string later = "A later press that is only history.";
        var run = RunBuilder
            .WithSteps(StepBuilder.Plan(), StepBuilder.Check(), StepBuilder.Check())
            .Build()
            .Succeeded(0, "Planned.")
            .WithStep(1, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Bucket = FindingBucket.MustFix,
                            What = "The first press.",
                            Failure = "Tests.TheBuild",
                        },
                    ],
                },
            })
            .WithStep(2, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = new StepFindings
                {
                    Reports =
                    [
                        new FindingReport
                        {
                            Bucket = FindingBucket.MustFix,
                            What = later,
                            Failure = "Tests.TheBuild",
                        },
                    ],
                },
            });

        var coordinator = Substitute.For<IRunCoordinator>();
        coordinator.Find(run.Id).Returns(run);

        var answer = await Ask(coordinator, run.Id);

        answer.Refusal.ShouldBeNull();
        answer.Json().ShouldNotContain(later);
    }

    private static Task<RunFindings> FactsOf(Run run) =>
        FactsOf(Substitute.For<IRunCoordinator>(), run);

    private static async Task<RunFindings> FactsOf(IRunCoordinator coordinator, Run run)
    {
        coordinator.Find(run.Id).Returns(run);

        var answer = await Ask(coordinator, run.Id);

        answer.Refusal.ShouldBeNull();
        return answer.Facts.ShouldBeOfType<RunFindings>();
    }

    private static Task<CommandAnswer> Ask(IRunCoordinator coordinator, string id) =>
        new CommandCatalogue(
                [new WhatDidTheReviewersFind(coordinator)],
                NullLogger<CommandCatalogue>.Instance,
                new HeldResults())
            .RunAsync(
                "what_did_the_reviewers_find",
                new Dictionary<string, string> { ["run"] = id },
                Caller,
                CancellationToken.None);
}
