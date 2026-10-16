using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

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

            using var coordinator = Coordinated(
                store, steps, person, landing, new PretendWorkspaces(), new DefaultWorkflowSource());

            var started = await coordinator.StartAsync(Request());
            var waiting = await WaitForDecide(store, started.Id);

            var decideAt = waiting.Steps.ToList().FindIndex(step => step.Name == "Decide");

            Assert.Equal(RunStepOrigin.LockedFiles, waiting.Steps[decideAt].Origin);
            Assert.Equal(RunStepKind.Edit, waiting.Steps[decideAt - 1].Kind);
            Assert.DoesNotContain("Review", steps.Ran);

            var refused = await coordinator.AnswerAsync(started.Id, "Go on.", DecideAnswer.ContinueWithFeedback);

            Assert.False(refused!.Succeeded);

            var answer = await coordinator.AnswerAsync(started.Id, "", DecideAnswer.Allow);

            Assert.True(answer!.Succeeded);

            var finished = await WaitForEnd(store, started.Id);

            Assert.Equal(RunState.Finished, finished.State);
            Assert.Equal(DecideAnswer.Allow, finished.Steps[decideAt].Decision);
            Assert.EndsWith(LoopRules.AllowEnding, finished.Steps[decideAt].Detail);
            Assert.Contains("Review", steps.Ran);
            Assert.True(landing.WasAsked);

            await coordinator.DiscardAsync(started.Id);
        });
    }
}
