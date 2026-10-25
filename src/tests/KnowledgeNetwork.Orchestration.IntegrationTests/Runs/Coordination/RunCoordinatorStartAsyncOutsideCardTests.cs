using System.Security.Cryptography;
using System.Text;
using KnowledgeNetwork.Orchestration.Agents;
using KnowledgeNetwork.Orchestration.Runs.Coordination;
using KnowledgeNetwork.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>
/// A card written by someone outside the repository asks the person before any agent or judge sees
/// it, and the pause holds the exact text it asked about.
/// </summary>
public sealed class RunCoordinatorStartAsyncOutsideCardTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task StartAsync_OutsideWrittenCard_WaitsAtAnOutsideCardPauseAndStartsNoAgentOrJudge()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var judge = new RecordingJudge();
            var briefs = new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .WithBriefs(briefs)
                .WithJudge(judge)
                .WithJudgeOptions(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decide = waiting.Steps[waiting.CurrentPosition!.Value];

            decide.Origin.ShouldBe(RunStepOrigin.OutsideCard);
            decide.Kind.ShouldBe(RunStepKind.Approve);
            decide.Performer.ShouldBe(RunPerformer.Person);
            decide.Concerns!.ShouldContain(concern =>
                concern.Kind == PauseConcernKind.OutsideCard && concern.Sentence.Contains("stranger"));
            waiting.Steps.Count.ShouldBe(5);

            steps.Ran.ShouldBeEmpty();
            judge.Calls.ShouldBeEmpty();

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_TrustedWriter_AsksNothing()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            var finished = await WaitForEnd(store, started.Id);

            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.OutsideCard);
            steps.Ran.ShouldContain("Plan");

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_DraftCard_AsksNothing()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .Build();

            var started = await coordinator.StartAsync(Request() with { CardNumber = null });
            var finished = await WaitForEnd(store, started.Id);

            finished.Steps.ShouldNotContain(step => step.Origin == RunStepOrigin.OutsideCard);
            steps.Ran.ShouldContain("Plan");

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_OutsideWrittenCard_StoresTheTextAgentsAreHanded()
    {
        await WithFreshStore(async store =>
        {
            var briefs = new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoBlockList())
                .WithBriefs(briefs)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var concern = waiting.Steps
                .SelectMany(step => step.Concerns ?? [])
                .Single(one => one.Kind == PauseConcernKind.OutsideCard);

            briefs.Last.ShouldNotBeNull();
            concern.CardText.ShouldBe(briefs.Last.CardText);
            concern.CardVersion.ShouldBe(Sha256(concern.CardText!));

            await coordinator.DiscardAsync(started.Id);
        });
    }

    [Fact]
    public async Task StartAsync_OutsideWrittenCardAllowed_FirstStepsBriefHasTheStoredText()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .WithBriefs(new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger"))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var stored = waiting.Steps
                .SelectMany(step => step.Concerns ?? [])
                .Single(one => one.Kind == PauseConcernKind.OutsideCard)
                .CardText;

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            await WaitForEnd(store, started.Id);

            steps.Briefs.ShouldNotBeEmpty();
            steps.Briefs.ShouldAllBe(brief => brief.CardText == stored);

            await coordinator.DiscardAsync(started.Id);
        });
    }

    private static string Sha256(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
