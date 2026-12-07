using KnowledgeNetworkCode.Orchestration.Runs.Storage;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Runs.Storage;

/// <summary>
/// The start's conversation about a refused runs database, run against a pretend screen and
/// keyboard: when it asks, what it names, what it does on each answer, and that every way it can
/// stop is said in words.
/// </summary>
public sealed class RunsDatabaseWipeDialogueTests
{
    private const string DatabasePath = @"C:\data\runs.db";

    private readonly PretendWipe _wipe = new();
    private readonly StringWriter _screen = new();
    private readonly Queue<string?> _answers = new();
    private int _startedAgain;
    private Exception? _startAgainThrows;

    [Fact]
    public async Task RunAsync_PersonSaysYes_WipesAndStartsAgain()
    {
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.Wiped);
        _wipe.Wipes.ShouldBe(1);
        _startedAgain.ShouldBe(1);
        _screen.ToString().ShouldContain("Wipe the runs database and start fresh? [y/N]", Case.Sensitive);
        _screen.ToString().ShouldContain("Wiped the runs database, releasing 2 working copies and deleting 3 files.", Case.Sensitive);
        _screen.ToString().ShouldContain("This start carries on with no runs.", Case.Sensitive);
    }

    [Theory]
    [InlineData("y")]
    [InlineData("Y")]
    [InlineData("yes")]
    [InlineData("YES")]
    [InlineData("  yes  ")]
    public async Task RunAsync_AnyWayOfSayingYes_Wipes(string answer)
    {
        _answers.Enqueue(answer);

        (await Run(canAsk: true, assumeYes: false)).ShouldBe(RunsDatabaseWipeOutcome.Wiped);
        _wipe.Wipes.ShouldBe(1);
    }

    [Theory]
    [InlineData("n")]
    [InlineData("")]
    [InlineData("maybe")]
    [InlineData(null)]
    public async Task RunAsync_AnythingButYes_DeletesNothing(string? answer)
    {
        _answers.Enqueue(answer);

        var outcome = await Run(canAsk: true, assumeYes: false);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.Declined);
        _wipe.Wipes.ShouldBe(0);
        _startedAgain.ShouldBe(0);
        _screen.ToString().ShouldContain("Nothing was deleted.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_NoPersonAndNoYes_RefusesAndSaysHowToWipe()
    {
        var outcome = await Run(canAsk: false, assumeYes: false);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.NotAsked);
        _wipe.Wipes.ShouldBe(0);
        _answers.ShouldBeEmpty();
        _screen.ToString().ShouldContain("Nothing was deleted. Run this with --yes to wipe and start fresh.", Case.Sensitive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_Yes_WipesWithoutAskingAnyone(bool canAsk)
    {
        var outcome = await Run(canAsk, assumeYes: true);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.Wiped);
        _wipe.Wipes.ShouldBe(1);
        _screen.ToString().ShouldNotContain("[y/N]", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_RunsThatMayHoldWork_AreNamedBeforeTheQuestion()
    {
        _wipe.Preview = _wipe.Preview with { PendingWork = [Listed("Fix the thing", @"C:\w\runs\31-aaaa")] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        var shown = _screen.ToString();

        shown.ShouldContain(@"C:\w\runs\31-aaaa — Fix the thing", Case.Sensitive);
        (shown.IndexOf("Fix the thing", StringComparison.Ordinal) < shown.IndexOf("[y/N]", StringComparison.Ordinal)).ShouldBeTrue();
    }

    [Fact]
    public async Task RunAsync_YesWithRunsThatMayHoldWork_NamesThemAnyway()
    {
        _wipe.Preview = _wipe.Preview with { PendingWork = [Listed("Fix the thing", @"C:\w\runs\31-aaaa")] };

        await Run(canAsk: true, assumeYes: true);

        _screen.ToString().ShouldContain("--yes was given", Case.Sensitive);
        _screen.ToString().ShouldContain(@"C:\w\runs\31-aaaa — Fix the thing", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_ListOfRunsUnreadable_SaysWorkingCopiesMayBeLeftBehind()
    {
        _wipe.Preview = _wipe.Preview with { RunsListed = false, RunsFolder = @"C:\w\runs" };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldContain("could not be read", Case.Sensitive);
        _screen.ToString().ShouldContain(@"removes every working copy in C:\w\runs that no run owns", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FoldersTheFileDoesNotListThatMayHoldWork_AreNamedBeforeTheQuestion()
    {
        _wipe.Preview = _wipe.Preview with { UnlistedWork = [@"C:\w\runs\31-orphan00"] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        var shown = _screen.ToString();

        shown.ShouldContain(@"C:\w\runs\31-orphan00", Case.Sensitive);
        shown.ShouldContain("the clean-up that follows the start removes them", Case.Sensitive);
        (shown.IndexOf("31-orphan00", StringComparison.Ordinal) < shown.IndexOf("[y/N]", StringComparison.Ordinal)).ShouldBeTrue();
    }

    [Fact]
    public async Task RunAsync_YesWithFoldersTheFileDoesNotList_NamesThemAnyway()
    {
        _wipe.Preview = _wipe.Preview with { UnlistedWork = [@"C:\w\runs\31-orphan00"] };

        await Run(canAsk: false, assumeYes: true);

        _screen.ToString().ShouldContain("--yes was given", Case.Sensitive);
        _screen.ToString().ShouldContain(@"C:\w\runs\31-orphan00", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_CopiesOutsideTheRunsFolder_AreSaidToBeLeftAlone()
    {
        _wipe.Preview = _wipe.Preview with { LeftInPlace = [Listed("Odd one", @"C:\repos\clone")] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldContain("leaves them where they are", Case.Sensitive);
        _screen.ToString().ShouldContain(@"C:\repos\clone — Odd one", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FileWillNotDelete_SaysSoAndDoesNotStartAgain()
    {
        // As the check before releasing leaves it: nothing released, nothing else changed.
        _wipe.Result = _wipe.Result with { Released = [], DeletedFiles = [], UndeletedFiles = [DatabasePath] };
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.Failed);
        _startedAgain.ShouldBe(0);
        _screen.ToString().ShouldContain("could not be wiped", Case.Sensitive);
        _screen.ToString().ShouldContain(DatabasePath, Case.Sensitive);
        _screen.ToString().ShouldContain("The tool did not start.", Case.Sensitive);
        _screen.ToString().ShouldContain("Nothing else was changed.", Case.Sensitive);
        _screen.ToString().ShouldNotContain("carries on", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FileWillNotDeleteAfterCopiesWereReleased_SaysHowManyAreGone()
    {
        _wipe.Result = _wipe.Result with { UndeletedFiles = [DatabasePath] };
        _answers.Enqueue("y");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldContain("2 working copies had already been removed.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FileRefusesAfterSomethingWasDeleted_DoesNotSayNothingChanged()
    {
        // A read-only or protected file passes the early check and refuses only when deleted.
        _wipe.Result = _wipe.Result with
        {
            Released = [],
            DeletedFiles = [@"C:\data\runs.db-wal"],
            UndeletedFiles = [@"C:\data\runs.db-shm", DatabasePath],
        };

        _answers.Enqueue("y");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldNotContain("Nothing else was changed.", Case.Sensitive);
        _screen.ToString().ShouldContain("1 database file had already been deleted.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FileWillNotDeleteAndCopyWouldNotRelease_DoesNotPromiseACleanUp()
    {
        _wipe.Result = _wipe.Result with
        {
            Released = [],
            DeletedFiles = [],
            NotReleased = [Listed("Stuck", @"C:\w\runs\31-bbbb")],
            UndeletedFiles = [DatabasePath],
        };

        _answers.Enqueue("y");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldContain(@"C:\w\runs\31-bbbb — Stuck", Case.Sensitive);
        _screen.ToString().ShouldNotContain("clean-up that follows", Case.Sensitive);
        _screen.ToString().ShouldNotContain("Nothing else was changed.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FileWillNotDeleteAfterTwoRunsNamedOneFolder_CountsTheFolderOnce()
    {
        _wipe.Result = _wipe.Result with
        {
            Released = [Listed("One", @"C:\w\runs\same"), Listed("Two", @"c:\w\RUNS\same")],
            UndeletedFiles = [DatabasePath],
        };

        _answers.Enqueue("y");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldContain("1 working copy had already been removed.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_ListOfRunsUnreadable_DoesNotSayFoldersAreNotListedByAnyRun()
    {
        _wipe.Preview = _wipe.Preview with { RunsListed = false, UnlistedWork = [@"C:\w\runs\31-orphan00"] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldNotContain("not listed by any run", Case.Sensitive);
        _screen.ToString().ShouldContain(@"C:\w\runs\31-orphan00", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_TwoRunsNameOneFolder_CountsTheFolderOnce()
    {
        _wipe.Result = _wipe.Result with
        {
            Released = [Listed("One", @"C:\w\runs\same"), Listed("Two", @"c:\w\RUNS\same")],
        };

        _answers.Enqueue("y");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldContain("releasing 1 working copy and deleting 3 files", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_FreshStoreCannotBeOpenedForSomeOtherReason_SaysSoInsteadOfLettingItEscape()
    {
        _startAgainThrows = new InvalidOperationException("Disk full.");
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.Failed);
        _screen.ToString().ShouldContain("Disk full.", Case.Sensitive);
        _screen.ToString().ShouldContain("the fresh database could not be opened", Case.Sensitive);
        _screen.ToString().ShouldContain("The tool did not start.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_CopyWillNotRelease_NamesItAfterTheWipe()
    {
        _wipe.Result = _wipe.Result with { NotReleased = [Listed("Stuck", @"C:\w\runs\31-bbbb")] };
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.Wiped);
        _screen.ToString().ShouldContain("could not be removed by the wipe itself", Case.Sensitive);
        _screen.ToString().ShouldContain(@"C:\w\runs\31-bbbb — Stuck", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_StoreRefusesAgain_SaysSoInsteadOfLettingItEscape()
    {
        _startAgainThrows = new RunsDatabaseRefusedException(
            "Still refused.", RunsDatabaseProblem.Older, DatabasePath, 7);
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        outcome.ShouldBe(RunsDatabaseWipeOutcome.Failed);
        _screen.ToString().ShouldContain("Still refused.", Case.Sensitive);
        _screen.ToString().ShouldContain("The tool did not start.", Case.Sensitive);
    }

    [Fact]
    public async Task RunAsync_Always_BeginsWithTheStoresOwnSentence()
    {
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        _screen.ToString().ShouldStartWith("The store's sentence.", Case.Sensitive);
    }

    private async Task<RunsDatabaseWipeOutcome> Run(bool canAsk, bool assumeYes) =>
        await new RunsDatabaseWipeDialogue(_wipe, _screen, () => _answers.Count > 0 ? _answers.Dequeue() : null).RunAsync(
            new RunsDatabaseRefusedException("The store's sentence.", RunsDatabaseProblem.Older, DatabasePath, 7),
            canAsk,
            assumeYes,
            startAgain: () =>
            {
                _startedAgain++;

                return _startAgainThrows is null ? Task.CompletedTask : Task.FromException(_startAgainThrows);
            });

    private static RefusedRunWorkspace Listed(string title, string directory) =>
        new("11111111", title, "someone/some-repo", directory, "run/31-x-11111111", "main", "9f3b0cb");

    private sealed class PretendWipe : IRunsDatabaseWipe
    {
        public int Wipes { get; private set; }

        public RunsDatabasePreview Preview { get; set; } = new()
        {
            PendingWork = [],
            LeftInPlace = [],
            UnlistedWork = [],
            RunsListed = true,
            RunsFolder = @"C:\w\runs",
        };

        public RunsDatabaseWipeResult Result { get; set; } = new()
        {
            Released = [Listed("One", @"C:\w\runs\a"), Listed("Two", @"C:\w\runs\b")],
            NotReleased = [],
            LeftInPlace = [],
            PendingWork = [],
            DeletedFiles = ["a", "b", "c"],
            UndeletedFiles = [],
            RunsListed = true,
        };

        public Task<RunsDatabasePreview> PreviewAsync(string databasePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(Preview);

        public Task<RunsDatabaseWipeResult> WipeAsync(string databasePath, CancellationToken cancellationToken = default)
        {
            Wipes++;

            return Task.FromResult(Result);
        }
    }
}
