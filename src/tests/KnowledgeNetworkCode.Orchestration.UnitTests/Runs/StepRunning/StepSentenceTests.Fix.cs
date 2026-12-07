using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>The board's sentence for a Fix, which says what it did rather than what it was asked.</summary>
public sealed partial class StepSentenceTests
{
    [Theory]
    [InlineData(
        StepRole.FixReview,
        false,
        0,
        0,
        0,
        "Nothing to fix.\nAssumptions: none",
        "Nothing to fix. Recorded as abcdef1.")]
    [InlineData(
        StepRole.FixReview,
        false,
        0,
        0,
        0,
        "1. not fixed: I disagree.\nAssumptions: none",
        "Changed nothing in 2s. It said: 1. not fixed: I disagree. Recorded as abcdef1.")]
    [InlineData(
        StepRole.FixReview,
        false,
        0,
        0,
        0,
        "1. not fixed: the loop already buffers, so there is nothing to fix.\nAssumptions: none",
        "Changed nothing in 2s. It said: 1. not fixed: the loop already buffers, so there is nothing to fix. Recorded as abcdef1.")]
    [InlineData(
        StepRole.FixReview,
        true,
        1,
        3,
        1,
        "1. fixed: buffered the reads.",
        "Changed 1 file, 3 lines added and 1 removed in 2s. Recorded as abcdef1.")]
    [InlineData(
        StepRole.FixReview,
        true,
        1,
        3,
        1,
        "Nothing to fix.\nAssumptions: none",
        "Changed 1 file, 3 lines added and 1 removed in 2s. Recorded as abcdef1.")]
    [InlineData(
        StepRole.FixCheck,
        false,
        0,
        0,
        0,
        "Nothing to fix: ReaderTests is flaky and outside this card.",
        "Changed nothing in 2s. It said: Nothing to fix: ReaderTests is flaky and outside this card. Recorded as abcdef1.")]
    [InlineData(
        StepRole.FixCheck,
        false,
        0,
        0,
        0,
        "ReaderTests is flaky and outside this card, so I changed nothing.",
        "Changed nothing in 2s. It said: ReaderTests is flaky and outside this card, so I changed nothing. Recorded as abcdef1.")]
    [InlineData(
        StepRole.FixCheck,
        true,
        2,
        5,
        0,
        "Fixed the reader test.",
        "Changed 2 files, 5 lines added and 0 removed in 2s. Recorded as abcdef1.")]
    public void Explain_Fix_SaysWhatItChanged(
        StepRole role,
        bool touchedFiles,
        int files,
        int added,
        int removed,
        string message,
        string expected)
    {
        var step = new RunStep
        {
            Name = "Edit",
            Kind = RunStepKind.Edit,
            Performer = RunPerformer.Agent,
        };

        var watched = new WatchedAgent
        {
            Outcome = AgentOutcome.Succeeded,
            Message = message,
            Duration = TimeSpan.FromSeconds(2),
        };

        var verdict = new StepJudgement(true, true, null);

        var sentence = StepSentence.Explain(
            step,
            watched,
            verdict,
            checkVerdict: null,
            new DiffSize(files, added, removed),
            commit: "abcdef1",
            role,
            touchedFiles,
            reviewVerdict: null);

        sentence.ShouldBe(expected);
    }
}
