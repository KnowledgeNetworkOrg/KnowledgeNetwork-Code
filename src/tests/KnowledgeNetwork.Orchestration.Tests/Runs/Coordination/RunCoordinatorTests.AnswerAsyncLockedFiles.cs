using KnowledgeNetwork.Orchestration.Runs.RunModel;
using KnowledgeNetwork.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetwork.Orchestration.Tests.Runs.Coordination;

public sealed partial class RunCoordinatorTests
{
    [Fact]
    public async Task AnswerAsync_AllowAtALockedFilesDecision_CarriesOnAndLands()
    {
        // The Edit's commit held a locked file, so the run waits at Allow or Drop before its Review
        // (ADR-010, addendum of 2026-10-13); a loop's choice is refused there.
        await WithFreshStore(async store =>
        {
            var steps = new PretendSteps(step => step == "Edit"
                ? PretendSteps.Fine(step) with { Held = ["CLAUDE.md"] }
                : PretendSteps.Fine(step) with { Verdict = ReviewVerdict.Pass });
            var person = new PretendPersonSteps();
            var landing = new PretendLanding();

            using var coordinator = new RunCoordinatorBuilder(store)
                .WithAgentSteps(steps)
                .WithPersonSteps(person)
                .WithLanding(landing)
                .Build();

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            waiting.Steps[decideAt].Origin.ShouldBe(RunStepOrigin.LockedFiles);
            waiting.Steps[decideAt - 1].Kind.ShouldBe(RunStepKind.Edit);
            steps.Ran.ShouldNotContain("Review");

            var refused = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            refused!.Succeeded.ShouldBeFalse();

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Allow);

            answer!.Succeeded.ShouldBeTrue();

            var finished = await WaitForEnd(store, started.Id);

            finished.State.ShouldBe(RunState.Finished);
            finished.Steps[decideAt].Decision.ShouldBe(DecideAnswer.Allow);
            finished.Steps[decideAt].Detail.ShouldEndWith(LoopRules.AllowEnding, Case.Sensitive);
            steps.Ran.ShouldContain("Review");
            landing.WasAsked.ShouldBeTrue();

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
