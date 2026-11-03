# Plain-repository tests after #795

Measured on 2026-11-02 with `count-git-launches.ps1`, filtered to the six classes
(`AgentStepRunnerRunAsyncThreadTests`, `…PlanTests`, `…EditTests`, `…CommitTests`,
`RunCoordinatorRetryAsyncTests`, `PullRequestWordsTests`), git 2.43.0.windows.1. Both runs were
quiet:

| Run | Tree | Files | CPU |
|---|---|---|---:|
| before | the untouched `d619fe52`, the tree the card started from | `launch-before-704p.csv`, `.by-test.csv` | 6.6% |
| after | the run branch at `0acaa5e4` | `launch-after-704p.csv`, `.by-test.csv` | 2.0% |

The run's own Check had written an after count before its review's fix took one more `rev-parse`
out of `RetryAsync_LeftBehindCommitRefusedByGit_RefusesTheRetryAndKeepsWhatWasLeft`. It was measured
again by hand at the branch's head and the two files replaced.

**68 cases passed in both runs. The thirteen tests: about 555 launches before, 257 after** (card's
aim: about 260). With the ninth test the card moves with the retry helpers
(`LeftBehindCommitRefusedByGit`, 12 → 4), **567 → 261**. The six classes go 823 → 517 launches and
55.6 s → 26.8 s on the counter's clock. The once-per-process shape builds are **25** more launches,
reported apart (the counter's "unattributed" line reads 27; 2 of those are present in every run,
the before run included), for **282 counting the builds**.

`AgentStepRunnerRunAsyncCommitTests` is also in #794, so it is compared test by test: this card moves
only `TwoCheckSteps` (28 → 0); `AStepEnds` is #794's.

## Planted bugs

Each was planted in the run branch's tree, the named test run alone, and the file put back with
`git checkout`; `git diff` was empty after each. None of the sites is on `.kncode/locked-files`.

| # | Bug | Where | Test that went red |
|---|---|---|---|
| 1 | The second review is not handed the earlier review's file (the earlier review is never added to the thread) | `StepInstructions.ThreadAsync` | `RunAsync_SecondReview_SendsTheEarlierReviewsFile`, on the seeded store (182 ms, no git) |
| 2 | A retry goes back to the failed attempt instead of its starting point (`step.Commit` for `step.StartCommit`) | `RunCoordinator.cs`, the `goBack` choice | `RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo` |
| 3 | The edit's "no change" check counts the run record (the `ExceptBookkeeping` pathspec dropped from `status`) | `StepCommits.AnythingChangedAsync` | `RunAsync_EditOnlyTouchesRecord_FailsAsNoChange` |
| 4 | The step's `Step-Position` is off by one | `StepTrailers`, the opening trailers | `RunAsync_TwoCheckSteps_CommitsEachPosition`, on the seeded store (140 ms, no git) |
| 5 | (optional) A retry goes back to the run's `BaseCommit`, losing an earlier held file | `RunCoordinator.cs`, the `goBack` choice | `RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt` |

All five went red as a failing assertion (not a build error).

## Allowance file

`-Check -Update`, filtered to the six classes, lowered the rows to the counts below. The eight tests
now at 20 or fewer lost their rows: they fall under the 20-launch default. Five retry rows stay.
Two reasons were corrected to say what the body asserts:
`ALaterFailedStep` ("the commits that keep the earlier file held" → the guard still holds the
earlier file, which it reads from git history, and the failed step's own file is gone from disk) and
`RetryCommitFails` ("the blobs git put back" → the files git put back, its status and `HEAD^`).
`-Update` writes the rows it changes without the quotes around the reason; the quotes were put back
by hand so every row reads the same.

## The wasted lookups in `ALaterFailedStep`

They stay, as the card says. `TempRun` sets `BaseBranch = "main"` on a repository with no origin, so
each guard call runs `merge-base <rev> origin/main`, fails and falls back: **16 of its 64**
(`merge-base:16`, with the 16 `ls-tree` reads that follow). The coordinator refuses a retry whose run
has no base branch, and the guard launches `merge-base` whenever the branch is set, so they cannot
go here. No other retry test pays this (`FailedEdit`'s one `merge-base` is its own ancestry check).

## The fourteen tests

Levels: *seeded* runs on `SeededRepository` / `InMemoryStepCommits` and starts no git; *real* runs
real git. Verdicts: *rule* proves our own rule without git; *wiring* proves our code against git's
real answer.

| # | Test | Level | Start | The git answer it reads | before → after | Floor (card's sense) | Five most-used verbs (after) | Verdict |
|---|---|---|---|---|---:|---:|---|---|
| 1 | `AgentStepRunnerRunAsyncThreadTests.RunAsync_SecondReview_SendsTheEarlierReviewsFile` | seeded | `SeededRepository` | none, seeded (`secondReviewer.Prompts`) | 66 → 0 | 0 | none | rule — row deleted |
| 2 | `AgentStepRunnerRunAsyncThreadTests.RunAsync_AfterADecision_HandsThePersonsAnswerToTheFix` | seeded | `SeededRepository`, `BeforeTheFixSeededAsync` | none, seeded (`fixer.Prompts`) | 60 → 0 | 0 | none | rule — row deleted |
| 3 | `AgentStepRunnerRunAsyncThreadTests.RunAsync_AnswerCannotBeRead_WarnsInTheRunnersLogAndRunsOnThePlanAlone` | seeded | `SeededRepository` | none, seeded (the logger's entries) | 33 → 0 | 0 | none | rule — row deleted |
| 4 | `AgentStepRunnerRunAsyncPlanTests.RunAsync_EditStep_SendsThePlanStepsFile` | seeded | `SeededRepository` | none, seeded (`editor.Prompts`) | 26 → 0 | 0 | none | rule — row deleted |
| 5 | `AgentStepRunnerRunAsyncCommitTests.RunAsync_TwoCheckSteps_CommitsEachPosition` | seeded | `SeededRepository` | none, seeded (the trailers each step handed the store) | 28 → 0 | 0 | none | rule — row deleted |
| 6 | `RunCoordinatorRetryAsyncTests.RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt` | real | `ALaterStepFailedAfterAHeldChange` | the guard's holds read from history; files on disk | 79 → 64 | 64 | ls-tree ×16, merge-base ×16, diff ×9, show ×7, cat-file ×5 | wiring — row kept at 64 |
| 7 | `RunCoordinatorRetryAsyncTests.RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime` | real | `FailedEditCommitted` | disk, `status`, `HEAD^` | 52 → 42 | 42 | show ×13, rev-parse ×9, diff ×4, clean ×3, merge ×3 | wiring — row kept at 42 |
| 8 | `RunCoordinatorRetryAsyncTests.RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack` | real | `Base` | subjects and trailers of `HEAD` and `HEAD^` | 49 → 42 | 42 | show ×13, rev-parse ×9, diff ×4, log ×4, add ×2 | wiring — row kept at 42 |
| 9 | `RunCoordinatorRetryAsyncTests.RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo` | real | `FailedEditCommitted` | parent, tree equality, ancestry, disk | 47 → 37 | 37 | show ×13, rev-parse ×11, diff ×4, add ×1, clean ×1 | wiring — row kept at 37 |
| 10 | `RunCoordinatorRetryAsyncTests.RetryAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsWhatItLeftWithoutThem` | real | `ReviewWordsAndRecordCommitted` | `HEAD^`'s subject and paths | 38 → 28 | 28 | rev-parse ×6, show ×5, add ×2, checkout ×2, commit ×2 | wiring — row kept at 28 |
| 11 | `AgentStepRunnerRunAsyncEditTests.RunAsync_EditOnlyTouchesRecord_FailsAsNoChange` | real | `RunRecordCommitted` | commit count, `HEAD`'s message and outcome trailer | 29 → 14 | 14 | add ×3, log ×2, rev-list ×2, rev-parse ×2, commit ×1 | wiring — row deleted |
| 12 | `AgentStepRunnerRunAsyncPlanTests.RunAsync_PlanStepFinishes_CommitsTheRecordAndItsWordsFileOnly` | real | `Base` | commit count, the words file at `HEAD`, `HEAD`'s paths | 21 → 15 | 15 | show ×3, add ×2, log ×2, rev-parse ×2, commit ×1 | wiring — row deleted |
| 13 | `PullRequestWordsTests.Body_AHeldLockedFile_IsNamedWhileUnansweredAndTheSectionGoesAfterAnAllow` | real | `StepChangedTheLockedFile` | the body; the guard reads the commit | 27 → 15 | 15 | ls-tree ×8, cat-file ×3, diff ×2, show ×2 | wiring — row deleted |
| 14 | `RunCoordinatorRetryAsyncTests.RetryAsync_LeftBehindCommitRefusedByGit_RefusesTheRetryAndKeepsWhatWasLeft` (moves with the helpers) | real | `Base` | `HEAD` unmoved after the refusal | 12 → 4 | 4 | rev-parse ×2, status ×2 | wiring — had no row |
| | **The thirteen** | | | | **555 → 257** | | | |
| | **With the fourteenth** | | | | **567 → 261** | | | |

*Floor* here is the card's sense: what the test still starts once its setup is gone, which is
its after count. The allowance file's fourth column is the counter's own floor, which `-Update`
only ever lowers; for the five rows that stay it still reads 20 or 18, below each test's count, so
`-Check` reports nothing for them. `ALaterFailedStep`'s 64 includes the 16 wasted `merge-base`
lookups explained above: it is the floor today, not the floor of its subject.

`ReviewWordsAndRecordCommitted` saved 10 launches, more than the card's estimate of about 4, so it
was kept rather than going back to the base and the body's own commit.

## Isolation

The six classes and `Runs.BranchRecord` (which shares `TemplateRepository`) passed twice in a row:
148 of 148 each time.

## The whole suite

`-Check src/tests/test-launch-exceptions.csv` over the whole integration suite, quiet (3.8% CPU):
1,020 passed, 10 skipped, 0 failed; every counted test is within its allowance, and none below its
floor.
