using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.Coordination;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.IntegrationTests.Runs.Coordination;

/// <summary>
/// Allow and Drop travel beside a decision's own choice, an edit asks again, and nothing written
/// outside the repository runs unanswered.
/// </summary>
public sealed class RunCoordinatorAnswerAsyncOutsideCardTests : RunCoordinatorTestsBase
{
    [Fact]
    public async Task AnswerAsync_AllowOnAnOutsideCard_RecordsTheVersionAndRunsTheFirstStep()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var briefs = new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .WithBriefs(briefs)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var asked = waiting.Steps
                .SelectMany(step => step.Concerns ?? [])
                .Single(one => one.Kind == PauseConcernKind.OutsideCard);

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);
            var answered = finished.Steps
                .SelectMany(step => step.Concerns ?? [])
                .Single(one => one.Kind == PauseConcernKind.OutsideCard);

            answered.Answer.ShouldBe(DecideAnswer.Allow);
            answered.CardVersion.ShouldBe(asked.CardVersion);
            steps.Ran.First().ShouldBe("Plan");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AnOutsideCardEditedAfterAllow_AsksAgainAndStartsNoAgent()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var briefs = new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger");

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .WithBriefs(briefs)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            briefs.Body = "Make it real, but different.";

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            var again = await WaitForOutsideCardDecides(store, started.Id, 2);
            var asks = again.Steps
                .SelectMany(step => step.Concerns ?? [])
                .Where(one => one.Kind == PauseConcernKind.OutsideCard)
                .ToList();

            asks.Count.ShouldBe(2);
            asks[1].Answer.ShouldBeNull();
            asks[1].Sentence.ShouldContain("its text changed after you allowed it");
            steps.Ran.ShouldBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DropOnAnOutsideCard_FailsTheNextStepWithTheDropSentenceAndStartsNoAgent()
    {
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(PretendSteps.Fine);
            var judge = new RecordingJudge();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithWorkflows(NoBlockList())
                .WithBriefs(new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger"))
                .WithJudge(judge)
                .WithHowARunGoes(Judging())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Drop))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Failed);
            Step(finished, "Plan").State.ShouldBe(RunStepState.Failed);
            Step(finished, "Plan").Detail.ShouldStartWith(
                "The person chose not to run a card written by someone outside the repository.");
            steps.Ran.ShouldBeEmpty();
            judge.Calls.ShouldBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_DropOnAnOutsideCard_OpensNoDraftPullRequest()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .WithBriefs(new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger"))
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            // The decision asks before anything has been pushed, so there is no branch for a draft.
            pullRequests.Asked.ShouldBeNull();
            pullRequests.Calls.ShouldNotContain("open");

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Drop))!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Failed);
            finished.PullRequestNumber.ShouldBeNull();
            pullRequests.Asked.ShouldBeNull();
            pullRequests.Calls.ShouldNotContain("open");

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_AllowOnAnOutsideCard_OpensTheDraftAfterTheAnswer()
    {
        await WithFreshStore(async store =>
        {
            var pullRequests = new PretendPullRequests();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .WithBriefs(new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger"))
                .WithPullRequests(pullRequests)
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            pullRequests.Asked.ShouldBeNull();

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.ContinueWithFeedback,
                cardAnswer: DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            await WaitUntil(store, started.Id, run => run.PullRequestNumber is not null);

            pullRequests.Asked.ShouldNotBeNull();
            pullRequests.Asked.Draft.ShouldBeTrue();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_PauseOnAnOutsideCard_RestsTheRunAndRecordsNoAnswer()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoBlockList())
                .WithBriefs(new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger"))
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForDecide(store, started.Id);

            (await coordinator.AnswerAsync(
                started.Id,
                "",
                DecideAnswer.Pause,
                cardAnswer: DecideAnswer.Allow))!.Succeeded.ShouldBeTrue();

            var paused = store.Find(started.Id)!;
            var decide = paused.Steps[paused.CurrentPosition!.Value];

            paused.State.ShouldBe(RunState.Paused);
            decide.Concerns!
                .Single(one => one.Kind == PauseConcernKind.OutsideCard)
                .Answer.ShouldBeNull();

            await Cleared(coordinator, started.Id);
        });
    }

    [Theory]
    [InlineData(DecideAnswer.ContinueWithoutResolution, null,
        "Continue anyway is refused while the card written by someone outside the "
            + "repository has neither Allow nor Drop: it is never run unanswered.")]
    [InlineData(DecideAnswer.ContinueWithFeedback, DecideAnswer.ContinueWithFeedback,
        "A card written by someone outside the repository may only be allowed or dropped.")]
    public async Task AnswerAsync_AnOutsideCardWithNoAllowOrDrop_IsRefusedAndTheRunKeepsWaiting(
        DecideAnswer answer, DecideAnswer? cardAnswer, string sentence)
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(NoBlockList())
                .WithBriefs(new PretendBriefs("Make it real.", writtenByTrustedWriter: false, cardWriter: "stranger"))
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);
            var at = waiting.CurrentPosition!.Value;

            var refused = await coordinator.AnswerAsync(
                started.Id,
                "",
                answer,
                cardAnswer: cardAnswer);

            refused!.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldBe(sentence);

            var still = store.Find(started.Id)!;
            still.CurrentPosition.ShouldBe(at);
            still.Steps[at].State.ShouldBe(RunStepState.Waiting);
            still.Steps[at].Decision.ShouldBeNull();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_ContinueWithFeedbackWithNoCardAnswer_AsksAgainWithTheSameConcernId()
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
            var first = await WaitForDecide(store, started.Id);
            var firstId = first.Steps
                .SelectMany(step => step.Concerns ?? [])
                .Single(one => one.Kind == PauseConcernKind.OutsideCard)
                .Id;

            (await coordinator.AnswerAsync(started.Id, "", DecideAnswer.ContinueWithFeedback))!
                .Succeeded.ShouldBeTrue();

            var again = await WaitForOutsideCardDecides(store, started.Id, 2);
            var asks = again.Steps
                .SelectMany(step => step.Concerns ?? [])
                .Where(one => one.Kind == PauseConcernKind.OutsideCard)
                .ToList();

            asks.Count.ShouldBe(2);
            asks[1].Id.ShouldBe(firstId);
            steps.Ran.ShouldBeEmpty();

            await Cleared(coordinator, started.Id);
        });
    }

    [Fact]
    public async Task AnswerAsync_CardAnswerOnADecisionWithNoOutsideCard_IsRefused()
    {
        await WithFreshStore(async store =>
        {
            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(new PretendSteps(PretendSteps.Fine))
                .WithWorkflows(ApproveList())
                .Build();

            var started = await coordinator.StartAsync(Request());
            await WaitForApprove(store, started.Id);

            var refused = await coordinator.AnswerAsync(
                started.Id,
                "Carry on.",
                cardAnswer: DecideAnswer.Allow);

            refused!.Succeeded.ShouldBeFalse();
            refused.Detail.ShouldBe(
                "This decision does not ask about a card written by someone outside the repository.");

            await Cleared(coordinator, started.Id);
        });
    }

    private static Task<Run> WaitForOutsideCardDecides(WatchedRunStore store, string id, int count) =>
        AtRest(store, id, run =>
            run.Steps.Count(step => step.Origin == RunStepOrigin.OutsideCard) >= count
            && run.CurrentPosition is { } at
            && run.Steps[at].Origin == RunStepOrigin.OutsideCard
            && run.Steps[at].StartedAt is not null);
}
