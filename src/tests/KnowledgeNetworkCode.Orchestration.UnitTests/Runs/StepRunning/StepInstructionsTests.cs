using KnowledgeNetworkCode.Orchestration.Agents;
using KnowledgeNetworkCode.Orchestration.Git;
using KnowledgeNetworkCode.Orchestration.Runs.BranchRecord;
using KnowledgeNetworkCode.Orchestration.Runs.RunModel;
using KnowledgeNetworkCode.Orchestration.Runs.StepRunning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.StepRunning;

/// <summary>
/// What a step is told, gathered out of the run rather than out of git: the prompt its job asks for,
/// what the person said, and the thread of earlier rounds.
/// </summary>
public sealed partial class StepInstructionsTests
{
    private const string RunBranch = "run/31-the-agent-steps-0badcafe";

    private const string Directory = "somewhere";

    private const string PlanWords = "1. Buffer the reads.\nAssumptions: none";

    private const string ReviewWords = "Must fix:\n1. src/Reader.cs:2 does not buffer.";

    private const string CheckWords = "FAIL\nReaderTests fails.";

    private static readonly TaskBrief Brief = new()
    {
        Repository = "someone/some-repo",
        CardNumber = 31,
        Title = "The agent steps",
        Body = "Make plan, edit, check and review real.",
    };

    [Fact]
    public async Task PromptAsync_FixAfterACheckDecision_SendsTheFixAfterCheckPromptWithTheAnswer()
    {
        var run = Build(
                StepBuilder.Prepare(),
                StepBuilder.Plan(),
                StepBuilder.Edit(),
                StepBuilder.Review(),
                StepBuilder.Check(),
                StepBuilder.Approve().InsertedBy(RunStepOrigin.LandLoop, LoopRules.DefaultLimit),
                StepBuilder.Edit(),
                StepBuilder.Land())
            .WithStep(4, step => step with
            {
                CheckVerdict = CheckVerdict.Fail,
                Findings = CheckFailure("ReaderTests fails."),
            });

        var answer = "Fix the reader; leave the test alone.";
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(3, ReviewWords)
            .Sealed(4, CheckWords)
            .Sealed(5, answer)
            .Decided(5, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldBe(AgentPrompts.FixAfterCheck(
            Brief, CheckWords, answer, FindingsLedger.ForStep(scenario.Run, 6)));
        prompt.ShouldContain("<open-findings>", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ReviewInTheLoop_IsHandedTheOpenFindingsWithTheirIds()
    {
        var run = Build(
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 0),
                StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
                StepBuilder.Check(),
                StepBuilder.Land())
            .WithStep(0, step => step with { Findings = Reported("R0-1") });

        var scenario = new Scenario(run).Sealed(0, ReviewWords);

        var prompt = await scenario.PromptAsync(1);

        prompt.ShouldContain("<open-findings>", Case.Sensitive);
        prompt.ShouldContain("R0-1", Case.Sensitive);
        prompt.ShouldContain("yours-to-answer", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_ReviewInTheLoopWithNothingOpen_HandsNoFindingsBlock()
    {
        var run = Build(
            StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Review().InStage(RunStage.Review).InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run).Sealed(0, ReviewWords);

        var prompt = await scenario.PromptAsync(1);

        prompt.ShouldNotContain("<open-findings>", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_FixAfterReviewWithAGateBefore_SendsTheAnswer()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var answer = "Leave finding 1; the files are tiny.";
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "one\n")
            .Sealed(3, ReviewWords)
            .Sealed(4, answer);

        var prompt = await scenario.PromptAsync(5);

        prompt.ShouldBe(AgentPrompts.Fix(Brief, PlanWords, ReviewWords, answer));
    }

    [Fact]
    public async Task PromptAsync_ReviewWithAGateBefore_SendsTheAnswer()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Approve(),
            StepBuilder.Review(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var answer = "Unbuffered is what I asked for.";
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Buffered the reads.")
            .Sealed(3, answer);

        var prompt = await scenario.PromptAsync(4);

        prompt.Replace("\r\n", "\n").ShouldContain($"<person-answer>\n{answer}\n</person-answer>", Case.Sensitive);
        prompt.ShouldContain("judge the change against the person's answer", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_TwoGatesBefore_SendsOnlyTheNearestAnswer()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Approve(),
            StepBuilder.Edit(),
            StepBuilder.Approve(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "The first answer.")
            .Sealed(3, "one\n")
            .Sealed(4, "The second answer.")
            .Sealed(5, "Done again.");

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldContain("The second answer.", Case.Sensitive);
        prompt.ShouldNotContain("The first answer.", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_WordlessAccept_KeepsTheEarlierGatesAnswer()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Approve(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Keep the old reader.")
            .Sealed(3, "one\n")
            .Sealed(4, "Must fix: none.")
            .Sealed(5, "")
            .Decided(5, DecideAnswer.ContinueWithoutResolution);

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldContain("Keep the old reader.", Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_WordlessContinueWithFeedback_KeepsItAsTheLatestWord()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Approve(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "Keep the old reader.")
            .Sealed(3, "one\n")
            .Sealed(4, "Must fix: none.")
            .Sealed(5, "")
            .Decided(5, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldNotContain("Keep the old reader.", Case.Sensitive);
    }

    [Theory]
    [InlineData(RunStepOrigin.ConflictJudge)]
    [InlineData(RunStepOrigin.LockedFiles)]
    [InlineData(RunStepOrigin.OutsideCard)]
    public async Task PromptAsync_PauseOutsideTheLoop_SendsItsWordsUnlabelled(RunStepOrigin origin)
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(origin),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "one\n")
            .Sealed(3, ReviewWords)
            .Sealed(4, "Only words.")
            .Decided(4, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(5);

        prompt.ShouldContain("Only words.", Case.Sensitive);
        prompt.ShouldNotContain("Pause 5", Case.Sensitive);
    }

    [Theory]
    [InlineData(RunStepOrigin.LockedFiles)]
    [InlineData(RunStepOrigin.OutsideCard)]
    public async Task PromptAsync_WordlessPauseOutsideTheLoop_KeepsTheDecisionsWordsBeforeIt(RunStepOrigin origin)
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 0),
            StepBuilder.Approve().InsertedBy(origin),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var answer = "Buffer the reads in one place.";
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "one\n")
            .Sealed(3, ReviewWords)
            .Sealed(4, answer)
            .Sealed(5, "")
            .Decided(4, DecideAnswer.ContinueWithFeedback)
            .Decided(5, DecideAnswer.ContinueWithFeedback);

        var prompt = await scenario.PromptAsync(6);

        prompt.ShouldContain(answer, Case.Sensitive);
    }

    [Fact]
    public async Task PromptAsync_PauseAskedTwice_SendsTheWordsOfEveryAskingOldestFirstAndOnce()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Edit(),
            StepBuilder.Review(),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ReviewLoop, 1),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ConflictJudge),
            StepBuilder.Approve().InsertedBy(RunStepOrigin.ConflictJudge),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var concern = new PauseConcern
        {
            Id = "5.1",
            Kind = PauseConcernKind.JudgeQuestion,
            Sentence = "Why?",
        };

        run = run
            .WithStep(5, step => step with { Concerns = [concern] })
            .WithStep(6, step => step with { Concerns = [concern] });

        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Sealed(2, "one\n")
            .Sealed(3, ReviewWords)
            .Sealed(4, "First words.")
            .Sealed(5, "Second words.")
            .Sealed(6, "Third words.")
            .Decided(4, DecideAnswer.ContinueWithFeedback)
            .Decided(5, DecideAnswer.ContinueWithFeedback)
            .Decided(6, DecideAnswer.ContinueWithFeedback);

        var prompt = (await scenario.PromptAsync(7)).Replace("\r\n", "\n");

        prompt.ShouldContain(
            "Pause 5:\nFirst words.\n\nPause 6, asked again:\nSecond words.\n\nPause 7, asked again:\nThird words.",
            Case.Sensitive);
        prompt.Split("First words.").Length.ShouldBe(2);
    }

    [Fact]
    public async Task PromptAsync_AnswerCannotBeRead_LogsAndRunsWithoutIt()
    {
        var run = Build(
            StepBuilder.Prepare(),
            StepBuilder.Plan(),
            StepBuilder.Approve(),
            StepBuilder.Edit(),
            StepBuilder.Check(),
            StepBuilder.Land());

        var logger = new RecordingLogger<StepInstructions>();
        var scenario = new Scenario(run)
            .Sealed(1, PlanWords)
            .Unreadable(2);

        var prompt = await scenario.PromptAsync(3, logger);

        prompt.ShouldBe(AgentPrompts.Edit(Brief, PlanWords));
        logger.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("could not read the answer"));
    }

    private static Run Build(params StepBuilder[] steps) =>
        RunBuilder.WithSteps(steps)
            .InDirectory(Directory)
            .OnBranch(RunBranch)
            .CutFrom("main", "base-commit")
            .Build();

    private static StepFindings Reported(string id) => new()
    {
        Reports =
        [
            new FindingReport
            {
                Id = id,
                Bucket = FindingBucket.MustFix,
                What = "the reader does not buffer",
                File = "src/Reader.cs",
                Line = 2,
                Breaks = "the card asks for buffering",
            },
        ],
    };

    private static StepFindings CheckFailure(string failure) => new()
    {
        Reports =
        [
            new FindingReport
            {
                Id = "C0-1",
                Bucket = FindingBucket.MustFix,
                What = failure,
                Failure = failure,
            },
        ],
    };

    /// <summary>How many times some text appears in a prompt.</summary>
    private static int CountOf(string text, string prompt)
    {
        var count = 0;

        for (var at = prompt.IndexOf(text, StringComparison.Ordinal);
            at >= 0;
            at = prompt.IndexOf(text, at + 1, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    /// <summary>
    /// A run with its earlier steps' words held by the scripted commits, keyed by the path a step's
    /// file is written at, so a prompt can be read without starting git.
    /// </summary>
    private sealed class Scenario(Run run)
    {
        private readonly Dictionary<string, Func<Task<string>>> _reads = new(StringComparer.Ordinal);

        private string _diff = "";

        private string _commitChange = "";

        private IReadOnlyList<string> _sides = [];

        private MergeHistory _history = MergeHistory.Nothing;

        private Exception? _historyFailure;

        public Run Run { get; private set; } = run;

        /// <summary>The arguments the last history read was given, or null when none was made.</summary>
        public (string First, string Second, IReadOnlyList<string> Paths, int Newest)? HistoryAsked { get; private set; }

        /// <summary>Whether a read of the sides was asked for at all.</summary>
        public bool SidesAsked { get; private set; }

        public Scenario Diff(string diff)
        {
            _diff = diff;

            return this;
        }

        public Scenario CommitChange(string change)
        {
            _commitChange = change;

            return this;
        }

        public Scenario MergeSides(params string[] sides)
        {
            _sides = sides;

            return this;
        }

        public Scenario History(MergeHistory history)
        {
            _history = history;

            return this;
        }

        public Scenario HistoryUnreadable()
        {
            _historyFailure = new GitCommandException(
                "git could not be started", GitFailure.CouldNotRunGit);

            return this;
        }

        public Scenario Sealed(int position, string words)
        {
            Run = CommitAt(position);

            _reads[PathOf(Run, position)] = () => Task.FromResult(words);

            return this;
        }

        public Scenario Succeeded(int position)
        {
            Run = Run.WithStep(position, step => step with { State = RunStepState.Succeeded });

            return this;
        }

        public Scenario LostFile(int position) => Sealed(position, "");

        /// <summary>The step sealed no commit. Words already scripted for it stay readable on purpose, so a prompt that shows them proves the code read a step it should have skipped.</summary>
        public Scenario WithoutCommit(int position)
        {
            Run = Run.WithStep(position, step => step with { Commit = null });

            return this;
        }

        public Scenario Unreadable(int position)
        {
            Run = CommitAt(position);

            _reads[PathOf(Run, position)] = () => Task.FromException<string>(
                new GitCommandException("git could not be started", GitFailure.CouldNotRunGit));

            return this;
        }

        public Scenario Decided(int position, DecideAnswer choice)
        {
            Run = Run.WithStep(position, step => step with { Decision = choice });

            return this;
        }

        public async Task<string> PromptAsync(
            int position,
            ILogger<StepInstructions>? logger = null,
            IReadOnlyList<string>? conflicted = null)
        {
            var commits = Substitute.For<IStepCommits>();

            commits
                .DiffAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(_diff));

            commits
                .CommitChangeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(_commitChange));

            commits
                .MergeSideChangesAsync(
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    Arg.Any<IReadOnlyList<string>>(),
                    Arg.Any<CancellationToken>())
                .Returns(_ =>
                {
                    SidesAsked = true;

                    return Task.FromResult(_sides);
                });

            commits
                .MergeHistoryAsync(
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    Arg.Any<string>(),
                    Arg.Any<IReadOnlyList<string>>(),
                    Arg.Any<int>(),
                    Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    HistoryAsked = (
                        call.ArgAt<string>(1),
                        call.ArgAt<string>(2),
                        call.ArgAt<IReadOnlyList<string>>(3),
                        call.ArgAt<int>(4));

                    return _historyFailure is { } failure
                        ? Task.FromException<MergeHistory>(failure)
                        : Task.FromResult(_history);
                });

            foreach (var (path, read) in _reads)
            {
                commits
                    .FileAsync(Arg.Any<string>(), Arg.Any<string>(), path, Arg.Any<CancellationToken>())
                    .Returns(_ => read());
            }

            var instructions = new StepInstructions(commits, logger ?? NullLogger<StepInstructions>.Instance);

            var (prompt, _) = await instructions.PromptAsync(
                Run, position, Brief, Directory, StepAssignment.Of(Run, position), CancellationToken.None,
                conflicted);

            return prompt;
        }

        private Run CommitAt(int position) =>
            Run.WithStep(position, step => step with { Commit = $"commit-{Run.Steps[position].Id}" });

        private static string PathOf(Run run, int position) =>
            StepFiles.PathOf(run, run.Steps[position].Id, run.Steps[position]);
    }
}
