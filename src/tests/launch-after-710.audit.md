# Six step classes after #710

Measured on 2026-10-28 with `count-git-launches.ps1`, filtered to the six classes. The full
run is in `launch-after-710.by-test.csv`; the class totals are in `launch-after-710.csv`. The
machine averaged 16.6% CPU, so the count is stamped **not quiet**: the launch counts still hold,
and the seconds below are only indicative.

| Class | Cases before | Cases after | Launches before | Launches after | Seconds after |
|---|---:|---:|---:|---:|---:|
| Asked-again | 20 | 20 | 493 | 52 | 86.3 |
| Fix | 9 | 8 | 420 | 74 | 92.6 |
| Check | 15 | 15 | 299 | 143 | 185.3 |
| Second reviewer | 3 | 3 | 266 | 116 | 195.8 |
| Session | 14 | 14 | 213 | 83 | 106.0 |
| Person steps | 14 | 14 | 205 | 193 | 249.0 |
| **Total** | **75** | **74** | **1,896** | **661** | **915.0** |

The Cases after column counts the restored `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons`;
the Launches after and Seconds after columns are the 73-case counted run, which predates it (the
restored test's own run is below).

The before figures are `launch-after-656.csv`'s rows for these six classes. They are 1,896, not
the card's 1,880: the card keeps the 2026-10-27 count of 477 for asked-again, while that
measurement says 493, which is the whole 16-launch difference. The case count is a separate
figure: 74 after against the card's 75, because one Fix mapping method below was sent back to
#658's gate.

The counted run predates the restored `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons`. After
the restore the whole Fix class was counted on a quiet machine at `8d3b61e5`: 8 cases passed, 74
launches, 9.9 s, and `-Check` found every counted test within its allowance
(`launch-after-710.fix.csv`, `launch-after-710.fix.by-test.csv`). The restored test's own row is 0
launches, and Fix's 74 match the 73-case run, so the six-class total stays 661; with the other five
classes green in the counted run, that class run is the green evidence for the 74-case tree.

**The 42 no-artifact tests.** Counted in cases, the change reaches and passes the card's 42: 43 of
the 74 cases now run without real git. By method that is 38 — 36 on `SeededRepository` (14
asked-again, 5 Fix, 9 Check, 1 second reviewer, 6 Session, 1 Person) and 2 with no repository at
all (one Session, one Person) — and those 36 seeded methods carry 41 of the cases. The card's
per-class column (14+7+10+2+9+6 = 48) does not sum to that 42 and its entries are not all one unit:
asked-again's 14 is its seeded methods, Session's 9 its seeded-plus-no-repository cases, and the
column as a whole predates the recut, so the per-test rows below are the record How 1 is checked
against. The other 26 methods (31 cases) stayed real — asked-again 2, Fix 3, Check 6, second
reviewer 2, Session 4, Person 9. Twenty-five of their rows name what the test reads: twenty-four
a commit, and `AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` the held file on disk
rather than through a commit. The twenty-sixth,
`RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag`, reads neither: it is kept real for the
review-loop flag the card's item 3 names, and its row says so.

**Aims.** The total beats the 1,000 aim and the 900 stretch. Five of the six classes beat
their row aims; Person steps miss theirs.

| Class | Aim | Measured | Result |
|---|---:|---:|---|
| Asked-again | ≤250 | 52 | met |
| Fix | ≤250 | 74 | met |
| Check | ≤200 | 143 | met |
| Second reviewer | ≤180 | 116 | met |
| Session | ≤140 | 83 | met |
| Person steps | ≤170 | 193 | **missed by 23** |
| Total | ≤1,000 (stretch 900) | 661 | met |

**Person steps misses its aim.** Nine of its eleven tests still read a real commit, its
trailers, the guard's held-file restore or the working copy, and that is what the card keeps
real. Beside `AnswerAsync_Always_StampsTheFinishedStepFromTheRunnersClock`, which moved,
`AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` asks git nothing on its answer path:
its two cases refuse before the seal, one for want of a guard and one on a substitute guard that
throws. Its 14 launches are `TempRepository`'s own setup, and its row reads the held file on
disk; moving it onto the seeded store would save those 14 and still leave the class 9 over its
170 aim, so the miss stands rather than being met by weakening the nine. The class is recorded
as a miss.

**Total and floor.** 661 is the measured total for the six classes, not a floor. Each real
test's floor, where one is recorded, is the Floor column; it is the floor its subject needs,
taken from `test-launch-exceptions.csv`. A real test at or under the default 20-launch allowance
has no exception row, so no floor is recorded for it and the table marks it \*. The 13 recorded
floors sum to 248: that is the lower bound those real subjects need, not the measured total. The
six-class floor is about **461**, the 248 plus the 213 launches those 13 under-20 real tests
measure today; that is the floor this cut can claim, and it is under both the 1,000 aim and the
900 stretch.

## Asked-again

| Test | Level | Artifact / reason | Launches | Floor | Verbs |
|---|---|---|---:|---:|---|
| `RunAsync_CheckPressesOnTheSecondAsk_EndsWithItsAnswerAndSaysSo` | real | session trailer and commit subject | 18 | \* | add:3 config:3 commit:2 log:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 |
| `RunAsync_CheckFailsOrIsBlockedOnTheSecondAsk_KeepsThatAnswerAndSaysSo` | seeded | no artifact | 0 | — | |
| `RunAsync_AskedAgain_KeepsTheFirstRunsWordsAndDropsTheSecondsClosingWords` | real | words file in the first run's commit | 34 | 20 | add:6 config:6 commit:4 rev-parse:4 status:4 diff:2 init:2 interpret-trailers:2 push:2 show:2 |
| `RunAsync_PressesNothingOnTheSecondAskEither_FailsAfterTwoRequests` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckPressesThenEndsFailedOrTimedOutOnTheSecondAsk_StaysFailed` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckPressedAFailureButNoAnswer_KeepsTheFailureWhenTheAnswerComesOnTheSecondAsk` | seeded | no artifact | 0 | — | |
| `RunAsync_EndsWithoutItsAnswerAndCannotBeAsked_IsNotAskedAgain` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckCancelledAsItFinishes_IsNotAskedAgain` | seeded | no artifact | 0 | — | |
| `RunAsync_PlanEditOrFixThatPressesNothing_IsNeverAskedAgain` | seeded | runs plan and edit; the fix's earlier steps seeded | 0 | — | |
| `RunAsync_CheckAskedAgain_RecordsOneCostWithTheSumOfBothRuns` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckAskedAgain_PublishesBothRunsUnderTheSameStep` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckAskedAgain_LogsTheAskAndHowItEnded` | seeded | no artifact | 0 | — | |
| `RunAsync_ReviewPressesOnTheSecondAsk_EndsWithItsVerdictAndSaysSo` | seeded | no artifact | 0 | — | |
| `RunAsync_ReviewAskedAgain_SendsTheSamePointOnBothLaunches` | seeded | no artifact | 0 | — | |
| `RunAsync_ReviewTheLoopOwns_FindingsWithoutAVerdictAreNotTheAnswer` | seeded | no artifact | 0 | — | |
| `RunAsync_ReviewPressedBeforeItEnded_IsNotAskedAgain` | seeded | no artifact | 0 | — | |

## Fix

| Test | Level | Artifact / reason | Launches | Floor | Verbs |
|---|---|---|---:|---:|---|
| `RunAsync_CheckFailsWithTheLoopUnused_CommitsItsRecordAsFixRequested` | real | check's record page in its commit | 17 | \* | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 |
| `RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix` | real | fix commit's `Outcome` trailer | 28 | 20 | add:7 commit:5 rev-parse:5 config:3 show:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 status:1 |
| `RunAsync_FixAnswers_HandsThemBack` | seeded | earlier plan and review seeded directly | 0 | — | |
| `RunAsync_FixWhoseWordsCannotBeWritten_StillHandsItsAnswersToTheStore` | seeded | no commit read; the words file is blocked on disk | 0 | — | |
| `RunAsync_FixAfterACheck_OffersAnswerFinding` | seeded | earlier steps seeded directly | 0 | — | |
| `RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag` | real | no review-loop flag on the fix's result | 29 | 20 | add:8 commit:6 rev-parse:6 config:3 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 |
| `RunAsync_FixWithoutButtons_DoesNotRunTheAgent` | seeded | earlier steps seeded directly | 0 | — | |
| `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons` | seeded | earlier plan and review seeded directly | 0 | — | |
| `RunAsync_FixAnsweringAReview_OffersAnswerFinding` | removed → #658 | mapping only; sent back to #658's gate | — | — | |

`RunAsync_FixAnsweringAReview_OffersAnswerFinding` is one of the four replays How 2 names, but
the only thing it decides is the `FixReview` → `ButtonSet.Fix` mapping, which the unit row
`AgentStepRunnerTests.ButtonsFor_TheRoleAndLoop_OffersTheSetsTheJobCanAnswer` already decides.
Under How 5 it is sent back to #658's gate rather than moved onto seeded words, and it is
recorded here rather than deleted without a trace.

Its rule reaches no real parts. The unit row
`AgentStepRunnerTests.ButtonsFor_TheRoleAndLoop_OffersTheSetsTheJobCanAnswer` decides it, and two
seeded integration tests drive its two arms through the runner without real git.
`RunAsync_FixAnswers_HandsThemBack` drives a loop-owned `FixReview` step that presses an
AnswerFinding, and `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons` drives the other arm of
the same mapping: an Edit answering a plan review, which no loop owns, runs with the review's
words in its prompt and no buttons at all.
`RunAsync_PlanEditOrFixThatPressesNothing_IsNeverAskedAgain` also runs an Edit whose
`ButtonsAddress` is null, but that Edit answers a Plan, so it drives `Change => null` and not the
`FixReview` arm.

## Check

| Test | Level | Artifact / reason | Launches | Floor | Verbs |
|---|---|---|---:|---:|---|
| `RunAsync_CheckPressesBlocked_ReturnsBlockedAndTheSubjectSaysBlocked` | real | commit subject | 17 | \* | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 |
| `RunAsync_CheckWithoutButtons_DoesNotRunTheAgent` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckPressesFailAndTwoFailures_StoresBothAndTheLedgerHoldsBoth` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckPressesFailWithNoFailure_StoresOneUnnamedFailureNumberedInItsWordsFile` | real | unnamed failure in the words file sealed by the check's commit | 17 | \* | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 |
| `RunAsync_CheckPassesWithAVerifyLine_SaysItBesideThePass` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckCommitCannotBeWritten_Fails` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckWhoseCommitFails_HandsNoFindingsAndItsFileCarriesThem` | seeded | no artifact; the words file is on disk | 0 | — | |
| `RunAsync_CheckPressesFailAndCommitCannotBeWritten_ReturnsNoCheckVerdict` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckWordsFileCannotBeWritten_FailsAndReturnsNoCheckVerdict` | real | commit subject and `Outcome` trailer | 18 | \* | add:3 config:3 commit:2 log:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 |
| `RunAsync_CheckLeftNoWords_FailsWithoutAskingTheAgent` | seeded | earlier steps seeded directly | 0 | — | |
| `RunAsync_CheckGivesAVerdict_ReturnsIt` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckGivesNoVerdict_ReturnsNone` | seeded | no artifact | 0 | — | |
| `RunAsync_CheckAgentFailsAfterPressingFail_ReturnsNoVerdict` | real | check's record page in its commit | 17 | \* | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 |
| `RunAsync_CheckWritesFiles_CommitsThemApartUnderTheCheck` | real | name lists of the check's commit and the commit apart, and its subject | 23 | 18 | add:4 commit:3 config:3 rev-parse:3 interpret-trailers:2 show:2 status:2 diff:1 init:1 log:1 push:1 |
| `RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt` | real | commit-apart name list and the origin branch that never received it | 51 | 20 | add:5 rev-parse:5 commit:4 config:4 status:3 clone:2 diff:2 for-each-ref:2 gc:2 interpret-trailers:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 unpack-objects:2 upload-pack:2 branch:1 cat-file:1 init:1 ls-tree:1 reset:1 show:1 symbolic-ref:1 worktree:1 |

## Second reviewer

| Test | Level | Artifact / reason | Launches | Floor | Verbs |
|---|---|---|---:|---:|---|
| `RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndPutsItBack` | real | partner's words file on disk, its commit, and no removal commit | 89 | 30 | rev-parse:19 add:16 commit:14 show:10 config:9 diff:5 status:5 log:4 init:3 interpret-trailers:2 push:2 |
| `RunAsync_SecondReviewer_SeesItsPartnerEndedAndTheCommitShowsBoth` | seeded | record page read through the store; both endings, not the store's shared short id | 0 | — | |
| `RecordCancelAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsNoRemovalOfThem` | real | cancel commit's name-status and the restored partner file | 27 | 24 | rev-parse:7 add:6 commit:5 config:3 checkout:2 init:1 interpret-trailers:1 push:1 show:1 |

The middle row was named for a partner that ran with no ending; the fixture now seeds the partner
succeeded, so the name says what the page shows. The counted CSV still carries its former name,
`RunAsync_SecondReviewer_SeesItsPartnerRunningWithNoEndingAndTheCommitShowsBoth`; a rename starts
no git, so its 0 stands.

## Session

| Test | Level | Artifact / reason | Launches | Floor | Verbs |
|---|---|---|---:|---:|---|
| `RunAsync_OutOfAllowance_CommitsAndRecordsItAsInterrupted` | real | commit subject, `Outcome` trailer and record page | 19 | \* | add:4 config:3 commit:2 log:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 |
| `RunAsync_TheCostGate_RecordsOnlyAStartedAgentWhenTheSwitchIsOn` | seeded | no artifact | 0 | — | |
| `RunAsync_SwitchOn_RecordsTheStepsCost` | seeded | no artifact | 0 | — | |
| `RunAsync_WithAClock_StampsTheStepAndItsCostFromIt` | real | record page's stamp | 16 | \* | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 |
| `RunAsync_CostCannotBeWritten_LogsOneWarningAndKeepsTheOutcome` | seeded | no artifact | 0 | — | |
| `RunAsync_AgentCannotStart_StillRecordsProgram` | seeded | no artifact | 0 | — | |
| `RunAsync_EachAttempt_WritesTheAttemptAndItsCauseInItsCommit` | real | `Attempt`, `Cause` and `Session` trailers | 32 | 18 | add:6 config:6 commit:4 rev-parse:4 diff:2 init:2 interpret-trailers:2 log:2 push:2 status:2 |
| `RunAsync_NoSessionId_OmitsSessionTrailer` | real | commit trailers, with `Session` absent | 16 | \* | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 status:1 |
| `RunAsync_NoWorkingCopy_CouldNotRun` | no repository | no working copy | 0 | — | |
| `RunAsync_AgentEvents_PublishedToHub` | seeded | no artifact | 0 | — | |
| `RunAsync_AgentCannotStart_PublishesTrouble` | seeded | no artifact | 0 | — | |

## Person steps

| Test | Level | Artifact / reason | Launches | Floor | Verbs |
|---|---|---|---:|---:|---|
| `AnswerAsync_WaitingPersonStep_SealsTheWordsInTheStepFile` | real | words file in the commit, name list and subject | 16 | \* | add:3 config:3 commit:2 log:2 rev-parse:2 show:2 init:1 interpret-trailers:1 |
| `AnswerAsync_Always_WritesEveryTrailerButAgent` | real | commit trailers, with `Agent` and `Session` absent | 14 | \* | add:3 config:3 rev-parse:3 commit:2 init:1 interpret-trailers:1 log:1 |
| `AnswerAsync_WorkingCopyAlreadyChanged_LeavesThoseFilesAlone` | real | commit name list and the unchanged working copy | 14 | \* | add:3 config:3 commit:2 rev-parse:2 init:1 interpret-trailers:1 show:1 status:1 |
| `AnswerAsync_ACauseStopsTheAnswer_RefusesAndLeavesTheRunWaiting` | real | unchanged commit count and the waiting record | 27 | 16 | config:9 add:5 commit:4 init:3 rev-parse:3 rev-list:2 interpret-trailers:1 |
| `AnswerAsync_Always_StampsTheFinishedStepFromTheRunnersClock` | seeded | record file on disk | 0 | — | |
| `AnswerAsync_NoWorkingCopy_Refuses` | no repository | no working copy | 0 | — | |
| `AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` | real | the held file's bytes on disk | 14 | \* | config:6 add:2 commit:2 init:2 rev-parse:2 |
| `AnswerAsync_AllowForOneHeldFileAndDropForAnother_RestoresOnlyTheDroppedOne` | real | restored file bytes and the answer commit's name list | 22 | 14 | add:5 commit:4 rev-parse:4 config:3 interpret-trailers:2 init:1 ls-tree:1 restore:1 show:1 |
| `AnswerAsync_AllowAndDropAtAJoinedPause_TheRealGuardHoldsNeitherFileAgain` | real | real guard reads the files and commits, and holds neither | 36 | 16 | ls-tree:11 add:5 commit:4 rev-parse:4 cat-file:3 config:3 diff:2 interpret-trailers:2 init:1 restore:1 |
| `AnswerAsync_DropAfterAnAllowAndALaterChange_RestoresTheAllowedContent` | real | restored file bytes from the allowed commit | 26 | 16 | add:6 commit:5 rev-parse:5 config:3 ls-tree:3 cat-file:1 init:1 interpret-trailers:1 restore:1 |
| `AnswerAsync_DropAfterAReviewsCommitApart_PutsTheReviewsOwnVersionBack` | real | restored file bytes and the parent commit's id | 24 | 16 | rev-parse:6 add:5 commit:5 config:3 interpret-trailers:2 init:1 ls-tree:1 restore:1 |

## Planted bugs

Each bug was planted in the production code on its own, the named test run red, the edit
reverted, and the six named tests run green together on the reverted tree. The final diff has
no production change.

| Bug | Planted change | Named test | Red |
|---|---|---|---|
| The second ask's words replace the first run's | `WatchedAgent.ThenAsked`: `Message = ask.Outcome == Succeeded ? Message : ask.Message` → `Message = ask.Message` | `AgentStepRunnerRunAsyncAskedAgainTests.RunAsync_AskedAgain_KeepsTheFirstRunsWordsAndDropsTheSecondsClosingWords` (Check and Review) | 2 failed, 0 passed: `words should contain "FIRST-RUN-WORDS" but was actually "SECOND-RUN-WORDS"` |
| `FixReview` mapped to `Review` | `AgentStepRunner.ButtonsFor`: the `ButtonSet.Fix` arm of `StepRole.FixReview => OwnedByReviewLoop ? ButtonSet.Fix : null` → `ButtonSet.Review` | `AgentStepRunnerTests.ButtonsFor_TheRoleAndLoop_OffersTheSetsTheJobCanAnswer` (unit) | 1 failed, 15 passed: `should be ButtonSet.Fix but was ButtonSet.Review` |
| A failed check with no named failure records none | `AgentStepRunner`: the `ReplyJudge.WithUnnamedFailure(...)` block removed | `AgentStepRunnerRunAsyncCheckTests.RunAsync_CheckPressesFailWithNoFailure_StoresOneUnnamedFailureNumberedInItsWordsFile` | 1 failed: `result.Findings...Reports should have single item but had 0` |
| A session trailer dropped from the commit | `AgentStepRunner.RecordAsync`: `Session = watched.SessionId` dropped from the seal request | `AgentStepRunnerRunAsyncSessionTests.RunAsync_EachAttempt_WritesTheAttemptAndItsCauseInItsCommit` (both attempts) | 2 failed: `KeyNotFoundException: The given key 'Session' was not present in the dictionary` |
| The second reviewer's partner file removed | `ReviewerIsolation.DisposeAsync`: `File.Move(_aside, _words, overwrite: true)` dropped | `AgentStepRunnerRunAsyncSecondReviewerTests.RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndPutsItBack` | 1 failed: `File.Exists(...) should be True but was False — the partner's words file was not put back` |
| A person's answer not sealed | `PersonStepRunner`: `WordsFile = wordsFile` dropped from the seal request | `PersonStepRunnerTests.AnswerAsync_WaitingPersonStep_SealsTheWordsInTheStepFile` | 1 failed: the words file read back from the commit was `""` where `"Looks good.\nGo ahead."` was expected |

Green after the last revert: the five integration tests passed together (7 cases: the
asked-again and session theories carry two each) and the unit theory passed all 16 rows.

**`BeforeTheFixAsync`.** Neither Fix nor Asked-again calls it any more: their earlier steps are
seeded directly. The helper survives at `AgentStepRunnerTestsBase.cs:193`, and its one remaining
call is `AgentStepRunnerRunAsyncThreadTests.cs:94`, a class outside these six. How 2 scopes the
Done-when line to Fix and Asked-again, so the line is answered for the two classes and the helper
is left for ThreadTests.

## Allowances

Every test over 20 has a row in `test-launch-exceptions.csv`: the two second-reviewer rows, the
two Check rows, the two Fix rows, the asked-again words-file row, the session attempt row, and
the five Person rows. No remaining test starts more than its allowance, and none is below its
recorded floor.
