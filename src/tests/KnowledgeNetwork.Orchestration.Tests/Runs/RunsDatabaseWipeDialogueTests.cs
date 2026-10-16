using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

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

        Assert.Equal(RunsDatabaseWipeOutcome.Wiped, outcome);
        Assert.Equal(1, _wipe.Wipes);
        Assert.Equal(1, _startedAgain);
        Assert.Contains("Wipe the runs database and start fresh? [y/N]", _screen.ToString());
        Assert.Contains("Wiped the runs database, releasing 2 working copies and deleting 3 files.", _screen.ToString());
        Assert.Contains("This start carries on with no runs.", _screen.ToString());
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

        Assert.Equal(RunsDatabaseWipeOutcome.Wiped, await Run(canAsk: true, assumeYes: false));
        Assert.Equal(1, _wipe.Wipes);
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

        Assert.Equal(RunsDatabaseWipeOutcome.Declined, outcome);
        Assert.Equal(0, _wipe.Wipes);
        Assert.Equal(0, _startedAgain);
        Assert.Contains("Nothing was deleted.", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_NoPersonAndNoYes_RefusesAndSaysHowToWipe()
    {
        var outcome = await Run(canAsk: false, assumeYes: false);

        Assert.Equal(RunsDatabaseWipeOutcome.NotAsked, outcome);
        Assert.Equal(0, _wipe.Wipes);
        Assert.Empty(_answers);
        Assert.Contains("Nothing was deleted. Run this with --yes to wipe and start fresh.", _screen.ToString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RunAsync_Yes_WipesWithoutAskingAnyone(bool canAsk)
    {
        var outcome = await Run(canAsk, assumeYes: true);

        Assert.Equal(RunsDatabaseWipeOutcome.Wiped, outcome);
        Assert.Equal(1, _wipe.Wipes);
        Assert.DoesNotContain("[y/N]", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_RunsThatMayHoldWork_AreNamedBeforeTheQuestion()
    {
        _wipe.Preview = _wipe.Preview with { PendingWork = [Listed("Fix the thing", @"C:\w\runs\31-aaaa")] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        var shown = _screen.ToString();

        Assert.Contains(@"C:\w\runs\31-aaaa — Fix the thing", shown);
        Assert.True(shown.IndexOf("Fix the thing", StringComparison.Ordinal) < shown.IndexOf("[y/N]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_YesWithRunsThatMayHoldWork_NamesThemAnyway()
    {
        _wipe.Preview = _wipe.Preview with { PendingWork = [Listed("Fix the thing", @"C:\w\runs\31-aaaa")] };

        await Run(canAsk: true, assumeYes: true);

        Assert.Contains("--yes was given", _screen.ToString());
        Assert.Contains(@"C:\w\runs\31-aaaa — Fix the thing", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_ListOfRunsUnreadable_SaysWorkingCopiesMayBeLeftBehind()
    {
        _wipe.Preview = _wipe.Preview with { RunsListed = false, RunsFolder = @"C:\w\runs" };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        Assert.Contains("could not be read", _screen.ToString());
        Assert.Contains(@"removes every working copy in C:\w\runs that no run owns", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_FoldersTheFileDoesNotListThatMayHoldWork_AreNamedBeforeTheQuestion()
    {
        _wipe.Preview = _wipe.Preview with { UnlistedWork = [@"C:\w\runs\31-orphan00"] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        var shown = _screen.ToString();

        Assert.Contains(@"C:\w\runs\31-orphan00", shown);
        Assert.Contains("the clean-up that follows the start removes them", shown);
        Assert.True(shown.IndexOf("31-orphan00", StringComparison.Ordinal) < shown.IndexOf("[y/N]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_YesWithFoldersTheFileDoesNotList_NamesThemAnyway()
    {
        _wipe.Preview = _wipe.Preview with { UnlistedWork = [@"C:\w\runs\31-orphan00"] };

        await Run(canAsk: false, assumeYes: true);

        Assert.Contains("--yes was given", _screen.ToString());
        Assert.Contains(@"C:\w\runs\31-orphan00", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_CopiesOutsideTheRunsFolder_AreSaidToBeLeftAlone()
    {
        _wipe.Preview = _wipe.Preview with { LeftInPlace = [Listed("Odd one", @"C:\repos\clone")] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        Assert.Contains("leaves them where they are", _screen.ToString());
        Assert.Contains(@"C:\repos\clone — Odd one", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_FileWillNotDelete_SaysSoAndDoesNotStartAgain()
    {
        // As the check before releasing leaves it: nothing released, nothing else changed.
        _wipe.Result = _wipe.Result with { Released = [], DeletedFiles = [], UndeletedFiles = [DatabasePath] };
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        Assert.Equal(RunsDatabaseWipeOutcome.Failed, outcome);
        Assert.Equal(0, _startedAgain);
        Assert.Contains("could not be wiped", _screen.ToString());
        Assert.Contains(DatabasePath, _screen.ToString());
        Assert.Contains("The tool did not start.", _screen.ToString());
        Assert.Contains("Nothing else was changed.", _screen.ToString());
        Assert.DoesNotContain("carries on", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_FileWillNotDeleteAfterCopiesWereReleased_SaysHowManyAreGone()
    {
        _wipe.Result = _wipe.Result with { UndeletedFiles = [DatabasePath] };
        _answers.Enqueue("y");

        await Run(canAsk: true, assumeYes: false);

        Assert.Contains("2 working copies had already been removed.", _screen.ToString());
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

        Assert.DoesNotContain("Nothing else was changed.", _screen.ToString());
        Assert.Contains("1 database file had already been deleted.", _screen.ToString());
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

        Assert.Contains(@"C:\w\runs\31-bbbb — Stuck", _screen.ToString());
        Assert.DoesNotContain("clean-up that follows", _screen.ToString());
        Assert.DoesNotContain("Nothing else was changed.", _screen.ToString());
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

        Assert.Contains("1 working copy had already been removed.", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_ListOfRunsUnreadable_DoesNotSayFoldersAreNotListedByAnyRun()
    {
        _wipe.Preview = _wipe.Preview with { RunsListed = false, UnlistedWork = [@"C:\w\runs\31-orphan00"] };
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        Assert.DoesNotContain("not listed by any run", _screen.ToString());
        Assert.Contains(@"C:\w\runs\31-orphan00", _screen.ToString());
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

        Assert.Contains("releasing 1 working copy and deleting 3 files", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_FreshStoreCannotBeOpenedForSomeOtherReason_SaysSoInsteadOfLettingItEscape()
    {
        _startAgainThrows = new InvalidOperationException("Disk full.");
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        Assert.Equal(RunsDatabaseWipeOutcome.Failed, outcome);
        Assert.Contains("Disk full.", _screen.ToString());
        Assert.Contains("the fresh database could not be opened", _screen.ToString());
        Assert.Contains("The tool did not start.", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_CopyWillNotRelease_NamesItAfterTheWipe()
    {
        _wipe.Result = _wipe.Result with { NotReleased = [Listed("Stuck", @"C:\w\runs\31-bbbb")] };
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        Assert.Equal(RunsDatabaseWipeOutcome.Wiped, outcome);
        Assert.Contains("could not be removed by the wipe itself", _screen.ToString());
        Assert.Contains(@"C:\w\runs\31-bbbb — Stuck", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_StoreRefusesAgain_SaysSoInsteadOfLettingItEscape()
    {
        _startAgainThrows = new RunsDatabaseRefusedException(
            "Still refused.", RunsDatabaseProblem.Older, DatabasePath, 7);
        _answers.Enqueue("y");

        var outcome = await Run(canAsk: true, assumeYes: false);

        Assert.Equal(RunsDatabaseWipeOutcome.Failed, outcome);
        Assert.Contains("Still refused.", _screen.ToString());
        Assert.Contains("The tool did not start.", _screen.ToString());
    }

    [Fact]
    public async Task RunAsync_Always_BeginsWithTheStoresOwnSentence()
    {
        _answers.Enqueue("n");

        await Run(canAsk: true, assumeYes: false);

        Assert.StartsWith("The store's sentence.", _screen.ToString());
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
