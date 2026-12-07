# The whole suite after #704

The final count for the *Seed the past* epic (#704, item 3.1), written up beside the earlier counts,
with each line of the epic's *Definition of done* checked against it. Written 2026-12-05 from the
two measured files and the code in the checkout; **this audit did not run the counter** and did not
run any test (the card forbids both: a run's own agent and Check would load the machine, and the
counter refuses to start above 10% CPU).

The count was made by hand on 2026-12-05, one class at a time, on a quiet machine, with:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 `
  -Csv src/tests/launch-after-704.csv -PerTest src/tests/launch-after-704.by-test.csv `
  -Against src/tests/launch-after-656.csv -Check src/tests/test-launch-exceptions.csv
```

Both files record `# commit: a363d17` (main when counted; main had no later commit when the card was
written), git 2.43.0.windows.1, CPU average **3.2%**, stamped **quiet**. They were merged by pull
request #826. `launch-after-704.csv` is per class (tests, git launches, launches per test, other
programs, quiet seconds); `launch-after-704.by-test.csv` is per test method (launches and verbs; its
header gives the unattributed launches).

Two commit names below, `53becf85` (the lock-in count, `launch-after-656.csv`, 2026-10-27) and
`d619fe52` (the interim count, 2026-11-02), come from before this repository's history was rewritten.
They do not resolve here and are copied as written.

## The figures

| | Lock-in `53becf85` | Interim `d619fe52` | Now `a363d17` |
|---|---:|---:|---:|
| Cases | 967 | 1,030 | **1,027** |
| Attributed launches | 6,280 | 3,478 | **2,620** |
| Unattributed launches | 2 | 414 | **446** |
| All launches | 6,282 | 3,892 | **3,066** |
| Quiet seconds (the counter's clock, classes one at a time) | 1,100.9 | 213 | **173.2** |

*Attributed* launches are the ones the counter charged to a test. *Unattributed* ones are the
programs the once-per-process shape builds start (the shapes the tests copy: `TemplateRepository`,
`PreparedOriginRepository`) and the toolchain's `git --version` probes; they belong to no test's own
subject, which is why 446 now is not a regression of the tests (the lock-in's 2 were only the
probes). The class file counts cases (a `[Theory]` row is a case); the by-test file has **919** rows,
one per test method, and **185** of them start git.

**Against the aim.** The aim, as the card for this count gives it, is 4,700 to 4,950 launches, set
against all launches (attributed and unattributed together). **3,066 is below the aim by 1,634 at
the low end** and by 1,884 at the high end: the suite starts fewer git programs than the epic asked
for. That is a result, not a failure. From the lock-in to now, all launches fell 6,282 → 3,066
(−51%) and attributed launches 6,280 → 2,620 (−58%).

**Where the count was taken.** The checkout this audit reads is the plan commit for this card on top
of `3d9417a`, which is pull request #826's commit (the two measured files) on `a363d17`. This run
could not run git, so that `src/tests` is the counted code rests on that commit order and on every
one of the 919 by-test names resolving in the checkout (they do: 880 are methods of the
integration project, and the other 39 are inherited facts and rules that live in `TestSupport`: 26 of
`StepCommitsContract`'s facts, run by `StepCommitsTests`, and the 13 rules `TestRulesTests` runs). Where a
body was read against its verbs for this audit, nothing in it suggested that the checkout is newer
than the count.

**Suites at the counted commit** (both on the same quiet machine):

- integration, during the count (classes one at a time): **1,017 passed, 10 skipped** (the real-agent
  tests), **0 failed**, 1,027 cases;
- integration, a normal `dotnet test src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests`:
  **0 failed**, 17 s test time, 22 s wall clock;
- unit, `dotnet test src/tests/KnowledgeNetworkCode.Orchestration.UnitTests`: **2,873 passed, 0 failed**.

## The per-class table

Class names drop the `KnowledgeNetworkCode.Orchestration.IntegrationTests.` prefix. Each cell is
*lock-in → now* (`launch-after-656.csv` → `launch-after-704.csv`); seconds are the counter's quiet
seconds and say little (CONTRIBUTING.md). The interim row has no per-class file here, and the
`launch-after-782.*` files are filtered to five classes, so neither is used as a "before". *Card* is
the card whose pull request changed the class: #708, #709, #710, #713, #714, #794 (#801), #795
(#798) and #782 (#802). A class under two cards gets both, and **none** means nobody carded it, even
where its case count changed.

| Class | Cases | Launches | Seconds | Card |
|---|---:|---:|---:|---|
| `Agents.ClaudeCodeHarnessTests` | 4 → 4 | 0 → 0 | 0.0 → 0.0 | none |
| `Agents.OpencodeHarnessTests` | 4 → 4 | 0 → 0 | 0.0 → 0.0 | none |
| `Processes.ProcessRunnerTests` | 3 → 3 | 0 → 0 | 0.4 → 1.2 | none |
| `Processes.StreamingProcessRunnerTests` | 18 → 18 | 0 → 0 | 1.2 → 1.8 | none |
| `Runs.BranchRecord.LockedFilesGuardTests` | 30 → 30 | 962 → 210 | 361.8 → 20.1 | #714 |
| `Runs.BranchRecord.StepCommitsTests` | 41 → 48 | 412 → 336 | 55.9 → 16.0 | #709, #782 (#802) |
| `Runs.BranchRecord.StepSealTests` | 2 → 2 | 27 → 27 | 2.3 → 1.1 | none |
| `Runs.Coordination.ConflictJudgeTests` | 57 → 61 | 21 → 21 | 3.7 → 2.4 | #782 (#802) |
| `Runs.Coordination.RunCoordinatorAnswerAsyncLockedFilesTests` | 18 → 18 | 0 → 0 | 0.6 → 0.5 | none |
| `Runs.Coordination.RunCoordinatorAnswerAsyncOutsideCardTests` | 9 → 10 | 0 → 0 | 0.2 → 0.2 | none |
| `Runs.Coordination.RunCoordinatorAnswerAsyncReadingTests` | 24 → 24 | 0 → 0 | 1.0 → 1.1 | none |
| `Runs.Coordination.RunCoordinatorAnswerAsyncTests` | 48 → 48 | 0 → 0 | 2.0 → 1.8 | none |
| `Runs.Coordination.RunCoordinatorCancelAsyncTests` | 32 → 34 | 0 → 0 | 2.7 → 3.1 | none |
| `Runs.Coordination.RunCoordinatorDiscardAsyncTests` | 28 → 30 | 0 → 0 | 0.8 → 0.8 | none |
| `Runs.Coordination.RunCoordinatorDisposeTests` | 13 → 13 | 0 → 0 | 0.6 → 0.5 | none |
| `Runs.Coordination.RunCoordinatorEndInterruptedRunsAsyncTests` | 23 → 24 | 0 → 0 | 0.5 → 0.4 | none |
| `Runs.Coordination.RunCoordinatorJudgeTests` | 37 → 37 | 0 → 0 | 1.6 → 1.4 | none |
| `Runs.Coordination.RunCoordinatorMergeAsyncTests` | 17 → 17 | 0 → 0 | 0.6 → 0.6 | none |
| `Runs.Coordination.RunCoordinatorOneWriteTests` | 9 → 9 | 0 → 0 | 0.8 → 0.3 | none |
| `Runs.Coordination.RunCoordinatorPicksTests` | 1 → 3 | 0 → 0 | 0.0 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorQueueTests` | 8 → 8 | 0 → 0 | 0.4 → 0.3 | none |
| `Runs.Coordination.RunCoordinatorResumeAsyncTests` | 6 → 6 | 0 → 0 | 0.2 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorRetryAsyncTests` | 44 → 46 | 264 → 217 | 28.6 → 10.7 | #795 (#798) |
| `Runs.Coordination.RunCoordinatorReviewCommentTests` | – → 11 | – → 0 | – → 0.5 | none (new) |
| `Runs.Coordination.RunCoordinatorStartAsyncAgentsTests` | 3 → 3 | 0 → 0 | 0.1 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncAllowanceTests` | 2 → 2 | 0 → 0 | 0.1 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncBlockCheckTests` | 4 → 4 | 0 → 0 | 0.1 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncCompactionTests` | 7 → 5 | 0 → 0 | 0.1 → 0.1 | #782 (#802) |
| `Runs.Coordination.RunCoordinatorStartAsyncDraftTests` | 16 → 19 | 0 → 0 | 0.4 → 0.5 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncLandTests` | 3 → 6 | 0 → 0 | 0.1 → 0.2 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncLevelTests` | 4 → 4 | 0 → 0 | 0.1 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncLimitsTests` | 3 → 3 | 0 → 0 | 0.3 → 0.5 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncMovesTests` | 13 → 13 | 0 → 0 | 0.4 → 0.4 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncOutsideCardTests` | 5 → 5 | 0 → 0 | 0.1 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncPowerTests` | 3 → 3 | 0 → 0 | 0.3 → 0.3 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncProfileTests` | 3 → 4 | 0 → 0 | 0.1 → 0.1 | #782 (#802) |
| `Runs.Coordination.RunCoordinatorStartAsyncQueueTests` | 12 → 12 | 0 → 0 | 3.1 → 3.9 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncReviewLoopTests` | 5 → 5 | 0 → 0 | 0.2 → 0.2 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncReviewPairTests` | – → 16 | – → 0 | – → 0.5 | none (new) |
| `Runs.Coordination.RunCoordinatorStartAsyncSecondReviewerTests` | 1 → 1 | 0 → 0 | 0.0 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncSilenceTests` | 5 → 5 | 0 → 0 | 0.5 → 0.5 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncValidationTests` | 4 → 4 | 0 → 0 | 0.1 → 0.1 | none |
| `Runs.Coordination.RunCoordinatorStartAsyncWalkTests` | 20 → 20 | 0 → 0 | 0.6 → 0.5 | none |
| `Runs.Coordination.RunCoordinatorWordsAsyncTests` | 7 → 7 | 16 → 16 | 1.6 → 0.8 | none |
| `Runs.Coordination.RunCoordinatorWriterSlotTests` | 7 → 7 | 0 → 0 | 0.2 → 0.2 | none |
| `Runs.PullRequestText.PullRequestWordsTests` | 1 → 1 | 27 → 15 | 2.3 → 1.2 | #795 (#798) |
| `Runs.StepRunning.AgentStepRunnerRecordCancelAsyncTests` | 1 → 1 | 17 → 17 | 6.2 → 0.7 | none |
| `Runs.StepRunning.AgentStepRunnerRunAsyncAgentTests` | 11 → 11 | 165 → 0 | 25.3 → 0.1 | #782 (#802) |
| `Runs.StepRunning.AgentStepRunnerRunAsyncAskedAgainTests` | 20 → 20 | 493 → 52 | 72.4 → 2.4 | #710 |
| `Runs.StepRunning.AgentStepRunnerRunAsyncCheckTests` | 15 → 15 | 299 → 141 | 43.0 → 6.1 | #710 |
| `Runs.StepRunning.AgentStepRunnerRunAsyncClaudeTests` | 1 → 1 | 0 → 0 | 0.0 → 0.0 | none |
| `Runs.StepRunning.AgentStepRunnerRunAsyncCommitTests` | 7 → 7 | 172 → 96 | 18.9 → 4.1 | #794 (#801), #795 (#798) |
| `Runs.StepRunning.AgentStepRunnerRunAsyncEditTests` | 6 → 6 | 101 → 86 | 12.5 → 3.9 | #795 (#798) |
| `Runs.StepRunning.AgentStepRunnerRunAsyncFixTests` | 9 → 8 | 420 → 74 | 47.2 → 3.2 | #710 |
| `Runs.StepRunning.AgentStepRunnerRunAsyncLimitsTests` | 2 → 2 | 23 → 23 | 1.7 → 1.0 | none |
| `Runs.StepRunning.AgentStepRunnerRunAsyncLockedFilesTests` | 3 → 3 | 162 → 70 | 24.2 → 3.0 | #794 (#801) |
| `Runs.StepRunning.AgentStepRunnerRunAsyncPlanTests` | 5 → 5 | 87 → 55 | 7.4 → 2.3 | #795 (#798) |
| `Runs.StepRunning.AgentStepRunnerRunAsyncResolveTests` | 10 → 10 | 473 → 149 | 57.4 → 6.2 | #713 |
| `Runs.StepRunning.AgentStepRunnerRunAsyncReviewTests` | 20 → 19 | 422 → 184 | 93.0 → 7.8 | #708 |
| `Runs.StepRunning.AgentStepRunnerRunAsyncSecondReviewerTests` | 3 → 4 | 266 → 150 | 29.9 → 6.6 | #710 |
| `Runs.StepRunning.AgentStepRunnerRunAsyncSessionTests` | 14 → 14 | 213 → 83 | 24.6 → 3.5 | #710 |
| `Runs.StepRunning.AgentStepRunnerRunAsyncThreadTests` | 3 → 3 | 159 → 0 | 21.8 → 0.1 | #795 (#798) |
| `Runs.StepRunning.BaseMergeTests` | 10 → 10 | 335 → 85 | 38.5 → 7.0 | #713 |
| `Runs.StepRunning.LandingStepTests` | 5 → 5 | 269 → 73 | 29.2 → 6.4 | #794 (#801) |
| `Runs.StepRunning.PersonStepRunnerTests` | 14 → 14 | 205 → 193 | 25.9 → 8.0 | #710 |
| `Runs.StepRunning.ReviewerIsolationTests` | 1 → 1 | 13 → 13 | 2.0 → 0.6 | none |
| `Runs.Storage.RunsDatabaseWipeTests` | 31 → 31 | 19 → 19 | 2.2 → 1.1 | none |
| `Runs.Storage.SqliteRunStoreTests` | 122 → 130 | 0 → 0 | 1.4 → 1.4 | none |
| `Settings.ListedProjectsTests` | 2 → 2 | 15 → 15 | 1.5 → 0.6 | none |
| `Settings.PersonalFileExclusionTests` | 6 → 6 | 42 → 42 | 3.6 → 1.7 | none |
| `Startup.AddressProbeTests` | 3 → 3 | 0 → 0 | 4.0 → 4.1 | none |
| `Startup.PageServerTests` | 4 → 4 | 0 → 0 | 9.0 → 9.0 | none |
| `TestRulesTests` | 13 → 13 | 0 → 0 | 0.2 → 0.2 | none |
| `Workspaces.WorkspaceProviderTests` | 22 → 22 | 181 → 158 | 21.2 → 6.7 | #794 (#801) |
| **Total** (attributed) | **967 → 1,027** | **6,280 → 2,620** | **1,100.9 → 173.2** | |

**Unattributed launches: 2 → 446.** **All launches: 6,282 → 3,066**, against the epic's aim of 4,700
to 4,950 (1,634 below its low end).

**New classes since the lock-in**, listed apart: `Runs.Coordination.RunCoordinatorReviewCommentTests`
(11 cases) and `Runs.Coordination.RunCoordinatorStartAsyncReviewPairTests` (16 cases), both with
0 launches. Together they are 27 of the 64 cases that classes gained since the lock-in; with the 4
cases lost below, the suite is 60 cases up (967 → 1,027).

## The three classes that lost cases

Only three classes ended with fewer cases than at the lock-in (a class-by-class comparison of the two
files; no other class fell). Each is accounted for by an entry in an earlier audit or by a decision
on a card; none is a case lost without a record.

| Class | Cases | The test removed | The entry that allowed it |
|---|---:|---|---|
| `Runs.StepRunning.AgentStepRunnerRunAsyncFixTests` | 9 → 8 | `RunAsync_FixAnsweringAReview_OffersAnswerFinding` | `launch-after-710.audit.md`, Fix table: recorded as **"removed → #658"**, "mapping only; sent back to #658's gate". It is the #658 gate entry. Its rule, the `FixReview` → `ButtonSet.Fix` mapping, is decided by the unit test `AgentStepRunnerTests.ButtonsFor_TheRoleAndLoop_OffersTheSetsTheJobCanAnswer` and driven through the runner by `RunAsync_FixAnswers_HandsThemBack` and `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons`, both still in the class. |
| `Runs.StepRunning.AgentStepRunnerRunAsyncReviewTests` | 20 → 19 | `RunAsync_ReviewMarksAFindingAgain_ReadsNoProgress` and `RunAsync_FirstReviewMarksAFindingAgain_ReadsNoProgressFalse` | **Not a #658 gate removal.** Both were deleted on 2026-10-28 by #726 (commit `0eaa2ba`, for #418), which took the `(again)` mark out of the review loop (ADR-013's addendum of 2026-10-28, "only the person's limit stops the review loop (#418)"): the rule they tested is gone. Since then one test was added, `CommitRoundApartAsync_FilesLeftByTheRound_CommitsAndPushesThemApartOnce`, so 20 − 2 + 1 = 19. |
| `Runs.Coordination.RunCoordinatorStartAsyncCompactionTests` | 7 → 5 | two rows of the theory `StartAsync_PointOutsideTheRange_IsRefusedBeforeARunIsStored` (5 rows → 3, one per role: writer, reviewer, second reviewer) | `launch-after-782.audit.md`, table row 4 and "What was kept, and why": the two dropped rows repeated a role and a bound already covered by `HarnessOptions.IsUsablePoint` and `ToolSettingsTests.WhyRefused_CompactionPointOutOfRange_Refuses`, which holds the 50,000 and 1,000,001 refusals; `-1` survives in the writer row because no unit test refuses it. |

The three removed names and the three kept rows were checked against the checkout: none of the removed
names is in the integration project any more, the two `ReadsNoProgress` names appear nowhere in
`src/tests`, and the theory has the three rows `("writer", -1)`, `("reviewer", 50_000)` and
`("second reviewer", 1_000_001)`.

## The classes that gained cases

Thirteen existing classes gained 37 cases since the lock-in (the two new classes above add 27 more, 64
in all). They are reported, not findings: the audits of the epic's cards do not claim them as their
own work, and where an audit says nothing, this one does not guess which work added them.

| Class | Cases | Card | What the audits say |
|---|---:|---|---|
| `Runs.BranchRecord.StepCommitsTests` | 41 → 48 (+7) | #709, #782 | #709's audit counts 41 cases and #782's counts 48 (the count at its plan commit): the seven came between the two. |
| `Runs.Coordination.ConflictJudgeTests` | 57 → 61 (+4) | #782 | #782's audit already counts 61: the four came before it. |
| `Runs.Coordination.RunCoordinatorStartAsyncProfileTests` | 3 → 4 (+1) | #782 | #782's audit counts 3, so this one came after it. |
| `Runs.Coordination.RunCoordinatorRetryAsyncTests` | 44 → 46 (+2) | #795 | #795's audit counts 68 cases in its six classes in both runs, which is 46 for this one: the two came before #795. |
| `Runs.StepRunning.AgentStepRunnerRunAsyncSecondReviewerTests` | 3 → 4 (+1) | #710 | #710's audit counts 3. |
| `Runs.Storage.SqliteRunStoreTests` | 122 → 130 (+8) | none | none. |
| `Runs.Coordination.RunCoordinatorStartAsyncDraftTests` | 16 → 19 (+3) | none | none. |
| `Runs.Coordination.RunCoordinatorStartAsyncLandTests` | 3 → 6 (+3) | none | none. |
| `Runs.Coordination.RunCoordinatorCancelAsyncTests` | 32 → 34 (+2) | none | none. |
| `Runs.Coordination.RunCoordinatorDiscardAsyncTests` | 28 → 30 (+2) | none | none. |
| `Runs.Coordination.RunCoordinatorPicksTests` | 1 → 3 (+2) | none | none. |
| `Runs.Coordination.RunCoordinatorAnswerAsyncOutsideCardTests` | 9 → 10 (+1) | none | none. |
| `Runs.Coordination.RunCoordinatorEndInterruptedRunsAsyncTests` | 23 → 24 (+1) | none | none. |

## The allowances

`test-launch-exceptions.csv` has **31** rows (test, allowance, reason, floor). The by-test file has
31 tests over 20 launches, and they are the same 31: none over 20 is without a row, and no row is for
a test at 20 or fewer (the counted command included `-Check`; this audit re-derived the match from
the two files). *Allowance* is the most launches the row lets the test start, *floor* is the
counter's own floor, which `-Update` only ever lowers (the earlier audits' *Floor (card's sense)* is
what the test starts once its setup is gone, which is the **Launches** column here).

For each row the body was read and set against its reason. A reason is *sound* when it names a git
answer the body asserts. Where it names one the body does not assert, or none, it goes to **#778**
(Simpler tests), which owns the reasons; the entries are in the Findings.

| # | Test | Launches | Allowance | File floor | Reason (the file's words) | What the body reads from git | Names an answer the body asserts? |
|---:|---|---:|---:|---:|---|---|---|
| 1 | `LockedFilesGuardTests.RestoreAllowedAsync_AMergedAllowedVersionWithTheAllowMode_IsWrittenAndStaged` | 32 | 32 | 32 | reads a merged allowed version with cat-file, merge-file and hash-object, restores it through update-index and checkout-index, and asserts the mode and bytes git wrote and the index it staged | the bytes git wrote to the working copy, the staged path (`diff --cached --name-only`), and the index mode 100755 | yes |
| 2 | `AgentStepRunnerRunAsyncSecondReviewerTests.RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndPutsItBack` | 89 | 89 | 30 | runs two reviewers through real git and asserts the partner's file is moved aside, put back, and left in its commit | the partner's file at `HEAD` against the partner's own commit (`show`), no commit removes it (`log --diff-filter=D`), no "Files left by" subject (`log`), and `status` clean after a throw; the move aside and put back are read on disk | yes — the reason says "two reviewers", but one reviewer runs (the second) and the partner is seeded |
| 3 | `AgentStepRunnerRunAsyncSecondReviewerTests.RunReviewAsync_BothReviewersRunning_WritesNothingUntilItsDraftIsSealed` | 34 | 34 | 18 | runs a paired reviewer against real git and asserts nothing reaches the branch until its draft is sealed, then its words file in the commit | `HEAD` unmoved and `status` clean before the seal, `HEAD` moved after it, and the record page in the sealed commit holds the first reviewer's ending; the check that the words file is in the commit cannot fail (`FileAsync` answers an empty string, never null, for a path that is not there) | **partly** — "then its words file in the commit" is not asserted: that check cannot fail |
| 4 | `AgentStepRunnerRunAsyncSecondReviewerTests.RecordCancelAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsNoRemovalOfThem` | 27 | 27 | 24 | cancels a second reviewer against real git and asserts the commit keeps its partners words | `show --name-status` of the cancel commit lacks the partner's file; the put-back is read on disk | yes |
| 5 | `AgentStepRunnerRunAsyncAskedAgainTests.RunAsync_AskedAgain_KeepsTheFirstRunsWordsAndDropsTheSecondsClosingWords` | 34 | 34 | 20 | asks again against real git and asserts the words file in the commit keeps the first run's words | the words file read out of the step's commit (`show <commit>:<path>`) | yes |
| 6 | `AgentStepRunnerRunAsyncCommitTests.RunAsync_AStepEnds_PushesTheBranch` | 31 | 31 | 20 | runs a step to its end against real git and asserts the branch it pushed | the origin ref (`rev-parse --verify` in the bare origin) | yes |
| 7 | `AgentStepRunnerRunAsyncResolveTests.RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit` | 33 | 33 | 33 | runs a resolve against real git and asserts the merge git sees closed before the commit, and the Resolve prompt reads the two sides' history | no `MERGE_HEAD`; `rev-list --parents` shows one parent | **partly** — "the Resolve prompt reads the two sides' history" is asserted nowhere in the body |
| 8 | `AgentStepRunnerRunAsyncResolveTests.RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge` | 33 | 33 | 33 | runs a resolve against real git and asserts the merge marker it finds and the commit it undoes, and the Resolve prompt reads the two sides' history | no `MERGE_HEAD` (`rev-parse -q --verify`); `rev-list --parents` shows one parent; the marker is found on disk in the files git listed | **partly** — "the Resolve prompt reads the two sides' history" is asserted nowhere in the body |
| 9 | `AgentStepRunnerRunAsyncResolveTests.RunAsync_Resolve_HandsTheAgentTheConflictedFiles` | 29 | 29 | 29 | runs a resolve against real git and asserts the conflicted files git left for the agent, and the Resolve prompt reads the two sides' history | the conflicted file git left (`diff --diff-filter=U`) reaches the agent's prompt; `rev-list --parents -n 1 HEAD` shows two parents | **partly** — "the Resolve prompt reads the two sides' history" is asserted nowhere in the body |
| 10 | `AgentStepRunnerRunAsyncResolveTests.RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent` | 23 | 23 | 23 | runs a resolve over a clean real merge and asserts the commit it wrote without the agent and its two parents | the merge git judged clean (the agent never ran); `rev-list --parents` shows two parents | yes |
| 11 | `AgentStepRunnerRunAsyncLockedFilesTests.RunAsync_AnEarlierStepsHeldListEdit_UnlocksNothingForALaterStep` | 29 | 29 | 20 | replays two steps against real git and asserts the held list's blob and the later held file | a guard hold, the allowed list's object id and its blob (`cat-file blob`) | yes |
| 12 | `AgentStepRunnerRunAsyncLockedFilesTests.RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndPushes` | 21 | 21 | 20 | runs an edit against real git and asserts the Held trailer git wrote and the branch it pushed | a guard hold, the head `Held` trailer (`log` with the trailer key), and the origin ref | yes |
| 13 | `AgentStepRunnerRunAsyncFixTests.RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag` | 29 | 29 | 20 | seeds the earlier steps and runs the fix against real git to assert a flag-looking line raises no review-loop flag | nothing: `Flag` is null by the step's role and `Succeeded` by a non-empty reply; git only supplies seeded words | **no** — the reason names no git answer the body asserts: it asserts no flag was raised, and git only supplies seeded words |
| 14 | `AgentStepRunnerRunAsyncFixTests.RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix` | 28 | 28 | 20 | seeds the earlier steps and asserts the fix's real commit still records that it succeeded with nothing to fix | head `Outcome` trailer, `Commit` not null, and "Nothing to fix" from `status` | yes |
| 15 | `AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndPushes` | 50 | 52 | 20 | runs a review against real git and asserts the held file's commit apart and the push | a guard hold (`Held`), the files committed apart (`status`), `HEAD` equals the commit, the head `Held` trailer, and the origin ref | yes — the allowance is 52 and the test starts 50 |
| 16 | `AgentStepRunnerRunAsyncReviewTests.CommitRoundApartAsync_FilesLeftByTheRound_CommitsAndPushesThemApartOnce` | 37 | 39 | 20 | commits a round's stray file through real git and asserts the commit apart, its trailer and the branch it pushed | the files left (`status`), the head message, the head `Outcome` trailer, and the origin ref; "once" is not counted | yes — the allowance is 39 and the test starts 37 |
| 17 | `AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewWritesFiles_CommitsThemApartWithTheStepsTrailers` | 36 | 36 | 20 | runs a review that writes files through real git and asserts the commit apart and its trailers | the files committed apart, `HEAD`, the head message and trailers, `show --name-only` of `HEAD^` and of `HEAD` after a second step | yes |
| 18 | `AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewDoesNotFinish_CommitsItsFilesApartToo` | 22 | 22 | 14 | runs a review that does not finish through real git and asserts the commit apart it still wrote | the files committed apart, the head message and the head `Outcome` trailer | yes |
| 19 | `AgentStepRunnerRunAsyncCheckTests.RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt` | 49 | 51 | 20 | runs a check against real git and asserts the locked list's commit apart and the hold | a guard hold (`Held` is the list), the files committed apart (`status`), `show --name-only HEAD`, and the origin ref | yes — the allowance is 51 and the test starts 49 |
| 20 | `AgentStepRunnerRunAsyncCheckTests.RunAsync_CheckWritesFiles_CommitsThemApartUnderTheCheck` | 23 | 23 | 18 | runs a check that writes files through real git and asserts the commit apart under it | the files committed apart, `show --name-only` of `HEAD^` and `HEAD`, and the head subject | yes |
| 21 | `AgentStepRunnerRunAsyncSessionTests.RunAsync_EachAttempt_WritesTheAttemptAndItsCauseInItsCommit` | 32 | 32 | 18 | replays two attempts against real git and asserts the commit that records each attempt and cause | the head `Attempt`, `Cause` and `Session` trailers | yes |
| 22 | `RunCoordinatorRetryAsyncTests.RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt` | 64 | 64 | 20 | retries a real run and asserts the guard still holds the earlier file it reads from git history and that the failed step's own file is gone from disk | a guard hold (the earlier file's concern, read from history) and the files on disk; the body makes no git call | yes |
| 23 | `RunCoordinatorRetryAsyncTests.RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime` | 42 | 42 | 20 | retries a real run whose commit fails and asserts the files git put back and its status and HEAD^ | `status` after the refused retry and `rev-parse HEAD^`; the put-back files are read on disk | yes |
| 24 | `RunCoordinatorRetryAsyncTests.RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack` | 42 | 42 | 20 | retries a real interrupted edit and asserts the commit git wrote before going back | subject and trailers of `HEAD` and `HEAD^` (`log`) | yes |
| 25 | `RunCoordinatorRetryAsyncTests.RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo` | 37 | 37 | 20 | retries a failed edit and asserts the tree git put back for attempt two | `rev-parse` of `HEAD`, `retry^` and the trees, and `merge-base --is-ancestor` | yes |
| 26 | `RunCoordinatorRetryAsyncTests.RetryAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsWhatItLeftWithoutThem` | 28 | 28 | 18 | retries a stopped second reviewer and asserts the commit git wrote without its partners words | subject of `HEAD^` and `show --name-status HEAD^` | yes |
| 27 | `PersonStepRunnerTests.AnswerAsync_AllowAndDropAtAJoinedPause_TheRealGuardHoldsNeitherFileAgain` | 36 | 36 | 16 | runs the person step against the real guard and asserts neither file git holds again | the real guard's holds (`diff`, `ls-tree`, `cat-file`): both before the answer, neither after | yes |
| 28 | `PersonStepRunnerTests.AnswerAsync_ACauseStopsTheAnswer_RefusesAndLeavesTheRunWaiting` | 27 | 27 | 16 | runs the person step against real git and asserts the tree it left unchanged and the run left waiting | commit count (`rev-list --count`) in two of three cases, and git's own refusals; "left waiting" is read on disk | **partly** — the reason says "the tree it left unchanged"; the body reads the commit count (`rev-list --count`) in two of three cases and git's own refusals, and "left waiting" is read on disk |
| 29 | `PersonStepRunnerTests.AnswerAsync_DropAfterAnAllowAndALaterChange_RestoresTheAllowedContent` | 26 | 26 | 16 | runs the person step against the real guard and asserts the content git restored | the file bytes the guard's `git restore` put back (read on disk) | yes |
| 30 | `PersonStepRunnerTests.AnswerAsync_DropAfterAReviewsCommitApart_PutsTheReviewsOwnVersionBack` | 24 | 24 | 16 | runs the person step against real git and asserts the review's version git put back | the restored bytes on disk, and `rev-parse apart^1` (the test's own arrangement) | yes |
| 31 | `PersonStepRunnerTests.AnswerAsync_AllowForOneHeldFileAndDropForAnother_RestoresOnlyTheDroppedOne` | 22 | 22 | 14 | runs the person step against the real guard and asserts the one dropped file git restored | the restored bytes on disk and `show --name-only HEAD` | yes |

Twenty-five rows are sound; five name an answer the body does not assert (rows 3, 7, 8, 9 and 28);
one names none (row 13). Three rows allow two launches more than the test starts (rows 15, 16 and
19: 52 against 50, 39 against 37, 51 against 49), which would let each test grow by two unseen.
Row 2's reason says "two reviewers" where one reviewer runs (the second) and the partner is seeded;
it still names git answers the body asserts, so it is sound and not a finding.

## What each whole-step test reads from git

The card's rule: no whole-step test asserts no git artifact yet starts real git. The 83 tests that
start git under `Runs.StepRunning` (72 tests, 1,544 launches), `Runs.Coordination` (10 tests, 254
launches) and `Runs.PullRequestText` (1 test, 15 launches) are **1,813 launches**, the card's 83. Every
body was read for what its assertions take from git: an answer git gave or an artifact it holds (a
commit, its subject, message or trailers, a ref at the origin, `status`, the merge state, the bytes
`git restore` wrote, the guard's hold read from git). A value the code computes itself, a sentence it
builds, a stand-in's refusal and a file the test wrote are not git's.

Verdicts: **reads git** (74), **weak** (3: git's answer is read, but only indirectly or by an assertion that
cannot tell a right result from a wrong one) and **none** (6: nothing asserted is git's, so the test
starts git for no answer it checks; each is a finding). The cells that carry a caution say so.

### `Runs.Coordination.ConflictJudgeTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_AHeldFileWhoseModeAloneChanged_SaysSoInsteadOfAnEmptyChange` | 10 | the judge's `hash-object` id equal to the allowed id, so it writes the mode-only sentence; no mode is changed (finding 15) | reads git, thin |
| `RunAsync_AHeldFilesChange_IsWrittenUnderItsOwnPath` | 11 | the judge's `hash-object` and `diff` text written into `held-files.json` | reads git |

### `Runs.Coordination.RunCoordinatorRetryAsyncTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt` | 64 | a guard hold (the earlier file's concern, read from history) and the files on disk; the body makes no git call | reads git |
| `RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo` | 37 | `rev-parse` of `HEAD`, `retry^` and the trees, and `merge-base --is-ancestor` | reads git |
| `RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack` | 42 | subject and trailers of `HEAD` and `HEAD^` (`log`) | reads git |
| `RetryAsync_LeftBehindCommitRefusedByGit_RefusesTheRetryAndKeepsWhatWasLeft` | 4 | `rev-parse HEAD` unmoved and `status` still shows the left-behind file | reads git |
| `RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime` | 42 | `status` after the refused retry and `rev-parse HEAD^`; the put-back files are read on disk | reads git |
| `RetryAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsWhatItLeftWithoutThem` | 28 | subject of `HEAD^` and `show --name-status HEAD^` | reads git |

### `Runs.Coordination.RunCoordinatorWordsAsyncTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `WordsAsync_AStepInsertedInFront_StillFindsTheFirstStepsWords` | 10 | the words read out of the step's commit (`show <commit>:<file>`) | reads git |
| `WordsAsync_WorkingCopyGone_ReturnsEmpty` | 6 | nothing: the coordinator returns early because the folder does not exist; no git program runs in the body or the code under test | **none** |

### `Runs.PullRequestText.PullRequestWordsTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `Body_AHeldLockedFile_IsNamedWhileUnansweredAndTheSectionGoesAfterAnAllow` | 15 | a guard hold: the body names the held file while unanswered and the section goes after an Allow | reads git |

### `Runs.StepRunning.AgentStepRunnerRecordCancelAsyncTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RecordCancelAsync_AgentLeftAChange_CommitsItCancelledAndAsksForAPush` | 17 | head trailers (Outcome, Step, Attempt, Cause, Agent; Session absent) and subject; `rev-parse HEAD` equals the returned commit; `status` clean; `show HEAD:` record page says cancelled | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncAskedAgainTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_AskedAgain_KeepsTheFirstRunsWordsAndDropsTheSecondsClosingWords` | 34 | the words file read out of the step's commit (`show <commit>:<path>`) | reads git |
| `RunAsync_CheckPressesOnTheSecondAsk_EndsWithItsAnswerAndSaysSo` | 18 | head `Session` trailer and subject | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncCheckTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_CheckAgentFailsAfterPressingFail_ReturnsNoVerdict` | 17 | `show HEAD:` the record page, which says the check failed | reads git |
| `RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt` | 49 | a guard hold (`Held` is the list), the files committed apart (`status`), `show --name-only HEAD`, and the origin ref | reads git |
| `RunAsync_CheckPressesBlocked_ReturnsBlockedAndTheSubjectSaysBlocked` | 17 | head subject | reads git |
| `RunAsync_CheckPressesFailWithNoFailure_StoresOneUnnamedFailureNumberedInItsWordsFile` | 17 | the words file read out of the check's commit | reads git |
| `RunAsync_CheckWordsFileCannotBeWritten_FailsAndReturnsNoCheckVerdict` | 18 | head subject and `Outcome` trailer | reads git |
| `RunAsync_CheckWritesFiles_CommitsThemApartUnderTheCheck` | 23 | the files committed apart, `show --name-only` of `HEAD^` and `HEAD`, and the head subject | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncCommitTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_ACheckThatGoesRound_RecordCarriesNoSentence` | 17 | `show HEAD:` the record page, with two negative assertions only; the result is discarded | weak |
| `RunAsync_APlanThatDoesNotEndTheRun_RecordCarriesNoSentence` | 16 | `show HEAD:` the record page (a negative assertion) | reads git |
| `RunAsync_AStepEnds_PushesTheBranch` | 31 | the origin ref (`rev-parse --verify` in the bare origin) | reads git |
| `RunAsync_CancelledAsTheAgentFinishes_StillCommitsTheStep` | 17 | `rev-parse HEAD` equals the result's commit; head `Outcome` trailer | reads git |
| `RunAsync_PushFails_SucceedsAndLogsWarning` | 15 | the push outcome: the warning `StepCommits` logs when the real `git push` fails | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncEditTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_AgentAnnouncesModelAndEffort_NamesItsFileByThem` | 16 | the file at the commit, read by `show` | reads git |
| `RunAsync_AgentSaysNothing_WritesThePlaceholderToItsFile` | 16 | the file at the commit, read by `show` | reads git |
| `RunAsync_EditChangesFiles_ReportsSize` | 17 | the size text (`diff --numstat`) in the sentence; `status` clean after the commit | reads git |
| `RunAsync_EditCommitCannotBeWritten_StillSucceeds` | 8 | nothing git wrote: `Succeeded` rests on the runner's `status` seeing the change, and `Commit` null comes from a stand-in that throws | weak |
| `RunAsync_EditOnlyTouchesRecord_FailsAsNoChange` | 14 | commit count (`rev-list --count`), head subject and `Outcome` trailer; the "no change" verdict is `status` with the bookkeeping pathspec | reads git |
| `RunAsync_WordsFileCannotBeWritten_SaysSoAndStillSucceeds` | 15 | only that `result.Commit` is not null (a commit was made); the sentence and `Succeeded` are not git's | weak |

### `Runs.StepRunning.AgentStepRunnerRunAsyncFixTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_CheckFailsWithTheLoopUnused_CommitsItsRecordAsFixRequested` | 17 | `show HEAD:` the record page says fix requested | reads git |
| `RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag` | 29 | nothing: `Flag` is null by the step's role and `Succeeded` by a non-empty reply; git only supplies seeded words | **none** |
| `RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix` | 28 | head `Outcome` trailer, `Commit` not null, and "Nothing to fix" from `status` | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncLimitsTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort` | 15 | nothing: its only assertion is `result.Succeeded` | **none** |
| `RunAsync_WorkAfterTheAgentRunsOutOfTime_FailsTheStep` | 8 | nothing: the held commit stand-in never reaches git, and the assertions are the clock's sentence and outcome | **none** |

### `Runs.StepRunning.AgentStepRunnerRunAsyncLockedFilesTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_AnEarlierStepsHeldListEdit_UnlocksNothingForALaterStep` | 29 | a guard hold, the allowed list's object id and its blob (`cat-file blob`) | reads git |
| `RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndPushes` | 21 | a guard hold, the head `Held` trailer (`log` with the trailer key), and the origin ref | reads git |
| `RunAsync_EditChangesOnlyFreeFiles_HoldsNothingAndPushes` | 20 | a guard hold (none) and the origin ref | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncPlanTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_PlanCommitCannotBeWritten_StillSucceeds` | 8 | nothing: `Succeeded` and `Commit` null come from the stand-in that throws, and the step's own `rev-parse` and `status` are not asserted | **none** |
| `RunAsync_PlanStepFinishes_CommitsTheRecordAndItsWordsFileOnly` | 15 | commit count (`rev-list --count`); the words file read out of the commit (`show`); `show --name-only HEAD` gives exactly the record page and the words file; the record page at `HEAD` (`show HEAD:`); the head subject and trailers | reads git |
| `RunAsync_PlanStepRenamed_CommitsUnderItsOwnName` | 16 | the head `Step` trailer | reads git |
| `RunAsync_PlanStepWritesFiles_LeavesThemUncommitted` | 16 | `status --porcelain` says something is uncommitted; it does not name the file or read `HEAD`'s tree | reads git, thin |

### `Runs.StepRunning.AgentStepRunnerRunAsyncResolveTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit` | 33 | no `MERGE_HEAD`; `rev-list --parents` shows one parent | reads git |
| `RunAsync_ResolveBaseNowMergesCleanlyButCannotCommit_FailsAndClosesTheMerge` | 13 | no `MERGE_HEAD` after a clean `--no-commit` merge, which leaves it open until closed | reads git |
| `RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent` | 23 | the merge git judged clean (the agent never ran); `rev-list --parents` shows two parents | reads git |
| `RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge` | 33 | no `MERGE_HEAD` (`rev-parse -q --verify`); `rev-list --parents` shows one parent; the marker is found on disk in the files git listed | reads git |
| `RunAsync_ResolveWhoseCommitCannotBeWritten_FailsAndClosesTheMerge` | 18 | no `MERGE_HEAD` (a real open merge was closed); the rest is the stand-in's refusal | reads git |
| `RunAsync_Resolve_HandsTheAgentTheConflictedFiles` | 29 | the conflicted file git left (`diff --diff-filter=U`) reaches the agent's prompt; `rev-list --parents -n 1 HEAD` shows two parents | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncReviewTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `CommitRoundApartAsync_FilesLeftByTheRound_CommitsAndPushesThemApartOnce` | 37 | the files left (`status`), the head message, the head `Outcome` trailer, and the origin ref; "once" is not counted | reads git |
| `RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndPushes` | 50 | a guard hold (`Held`), the files committed apart (`status`), `HEAD` equals the commit, the head `Held` trailer, and the origin ref | reads git |
| `RunAsync_ReviewChangesNothing_MakesOneCommit` | 19 | commit count one more than before (`rev-list --count`), the head message, and no files committed apart | reads git |
| `RunAsync_ReviewDoesNotFinish_CommitsItsFilesApartToo` | 22 | the files committed apart, the head message and the head `Outcome` trailer | reads git |
| `RunAsync_ReviewWordsFileCannotBeWritten_FailsAndCommitsAsFailed` | 20 | the head message and the head `Outcome` trailer; `Commit` not null | reads git |
| `RunAsync_ReviewWritesFiles_CommitsThemApartWithTheStepsTrailers` | 36 | the files committed apart, `HEAD`, the head message and trailers, `show --name-only` of `HEAD^` and of `HEAD` after a second step | reads git |

### `Runs.StepRunning.AgentStepRunnerRunAsyncSecondReviewerTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RecordCancelAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsNoRemovalOfThem` | 27 | `show --name-status` of the cancel commit lacks the partner's file; the put-back is read on disk | reads git |
| `RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndPutsItBack` | 89 | the partner's file at `HEAD` against the partner's own commit (`show`), no commit removes it (`log --diff-filter=D`), no "Files left by" subject (`log`), and `status` clean after a throw; the move aside and put back are read on disk | reads git |
| `RunReviewAsync_BothReviewersRunning_WritesNothingUntilItsDraftIsSealed` | 34 | `HEAD` unmoved and `status` clean before the seal, `HEAD` moved after it, and the record page in the sealed commit holds the first reviewer's ending; the check that the words file is in the commit cannot fail (`FileAsync` answers an empty string, never null, for a path that is not there) | reads git, one assertion vacuous |

### `Runs.StepRunning.AgentStepRunnerRunAsyncSessionTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_EachAttempt_WritesTheAttemptAndItsCauseInItsCommit` | 32 | the head `Attempt`, `Cause` and `Session` trailers | reads git |
| `RunAsync_NoSessionId_OmitsSessionTrailer` | 16 | the head trailers have no `Session` key (a negative assertion only) | reads git, negative only |
| `RunAsync_OutOfAllowance_CommitsAndRecordsItAsInterrupted` | 19 | the head message, the head `Outcome` trailer, and the record page at `HEAD` says interrupted | reads git |
| `RunAsync_WithAClock_StampsTheStepAndItsCostFromIt` | 16 | the record page at `HEAD` holds the stamped time, which the code wrote to disk before the commit; the cost row is read in memory | reads git, git returns the bytes it was given |

### `Runs.StepRunning.BaseMergeTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `AbortAsync_AbortRefusedWithMarkersLeft_PutsTheFilesBackAsHeadHasThem` | 15 | no `MERGE_HEAD`, and the files on disk as `HEAD` has them (`read-tree`) | reads git |
| `AbortAsync_AbortRefused_ForgetsTheMerge` | 14 | no `MERGE_HEAD` (`rev-parse -q --verify`) | reads git |
| `StartAsync_BaseChangedTheSameLine_LeavesTheMarkersInTheFile` | 11 | the merge result, the markers git wrote into the file, and `MERGE_HEAD` present | reads git |
| `StartAsync_MergeLeftOpen_ClosesItFirst` | 20 | the merge result of the second start and the markers git wrote, not the hand-resolved text | reads git |
| `TrialAsync_BaseChangedTheSameLine_NamesTheFileAndLeavesNoMergeOpen` | 13 | the merge result (the conflicted file), `HEAD` unchanged, no `MERGE_HEAD` | reads git |
| `TrialAsync_BaseMovedElsewhere_ReturnsNoConflictAndLeavesHeadUnchanged` | 12 | the merge result (no conflict), `rev-parse HEAD` unchanged, no `MERGE_HEAD` | reads git |

### `Runs.StepRunning.LandingStepTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RunAsync_BranchCarriesAMergeOfTheBase_MeasuresOnlyThisRunsChange` | 19 | the size text (`merge-base`, `diff --numstat`) in the detail and the body | reads git |
| `RunAsync_LockedFileDiffersFromAllowed_PublishesNothingAndNamesIt` | 9 | a guard hold (the detail names the file) and no branch on the origin | reads git |
| `RunAsync_PushFails_ReportsItAndPublishesNothing` | 5 | the push outcome: the real `git push` to a missing path fails and landing says so | reads git |
| `RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest` | 20 | the origin ref (the pushed branch) | reads git |
| `RunAsync_RunHasStepFiles_ClearsThemWithTheRecord` | 20 | `show --name-only HEAD` names the record and the steps' folder in the clearing commit | reads git |

### `Runs.StepRunning.PersonStepRunnerTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` | 14 | nothing: the assertions are the refusal sentence and the file on disk, and the guard is a stand-in or absent | **none** |
| `AnswerAsync_ACauseStopsTheAnswer_RefusesAndLeavesTheRunWaiting` | 27 | commit count (`rev-list --count`) in two of three cases, and git's own refusals; "left waiting" is read on disk | reads git |
| `AnswerAsync_AllowAndDropAtAJoinedPause_TheRealGuardHoldsNeitherFileAgain` | 36 | the real guard's holds (`diff`, `ls-tree`, `cat-file`): both before the answer, neither after | reads git |
| `AnswerAsync_AllowForOneHeldFileAndDropForAnother_RestoresOnlyTheDroppedOne` | 22 | the restored bytes on disk and `show --name-only HEAD` | reads git |
| `AnswerAsync_Always_WritesEveryTrailerButAgent` | 14 | the head's trailers (Agent and Session absent) | reads git |
| `AnswerAsync_DropAfterAReviewsCommitApart_PutsTheReviewsOwnVersionBack` | 24 | the restored bytes on disk, and `rev-parse apart^1` (the test's own arrangement) | reads git |
| `AnswerAsync_DropAfterAnAllowAndALaterChange_RestoresTheAllowedContent` | 26 | the file bytes the guard's `git restore` put back (read on disk) | reads git |
| `AnswerAsync_WaitingPersonStep_SealsTheWordsInTheStepFile` | 16 | the words read out of the commit, `show --name-only HEAD`, and the head message | reads git |
| `AnswerAsync_WorkingCopyAlreadyChanged_LeavesThoseFilesAlone` | 14 | `show --name-only HEAD` and `status` | reads git |

### `Runs.StepRunning.ReviewerIsolationTests`

| Test | Launches | What its assertions read from git | Verdict |
|---|---:|---|---|
| `RestoreAsync_ThePartnersFileAndThePageWereLeftChanged_PutsBothBackFromTheLastCommit` | 13 | both files restored from the last commit (read on disk) and `status --porcelain` empty | reads git |

## Setup verbs in a body

The card's two searches, run over every integration test file outside `Support/` (the `**/` in the
glob matters: without it `Support/Files/` is not skipped and about 73 fixture lines come back):

```text
rg -n '\["?(init|config|clone|remote|add|commit|checkout|branch|tag|update-ref|symbolic-ref|worktree|switch|reset|merge|fetch)"' src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests --glob '*.cs' --glob '!**/Support/**'
rg -n '"-c", "user\.name' src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests --glob '*.cs' --glob '!**/Support/**'
```

The first finds **53 lines in 13 files**, the second **one**, in `RunsDatabaseWipeTests`; both are the
card's figures. Each hit was sorted by hand. There is no `[InlineData]` hit.

| Sort | Lines | Where |
|---|---:|---|
| **Arranging in a body** (a finding) | 37 | the tests below |
| A fixture that lives in a test file, not a body | 6 | `WorkspaceProviderTests.TempWorkspace.NewAsync`, lines 478-491 (`init`, two `config`, `add`, `commit`, and a `worktree add` per folder); it has 13 call sites in `WorkspaceProviderTests`, each paying 5 launches and one more per worktree |
| The subject or an assertion read (fine) | 10 | `worktree list` and `branch --list` in 4 `WorkspaceProviderTests` sweep and release tests (7 lines), and `worktree list --porcelain` before and after the wipe, with `branch --list`, in `RunsDatabaseWipeTests` (3 lines) |

The 37 arranging lines of the first search, by test; each test's lines arrange real git before its act.
The second search's one line (558) sits in the `RunsDatabaseWipeTests` row:

| Test | Lines | Verbs |
|---|---|---|
| `WorkspaceProviderTests.CreateAsync_LeftoverFromACutOffClone_ClonesAfresh` | 123 | `init` |
| `WorkspaceProviderTests.SweepAsync_LockedWorktree_RemovesItAndKeepsItsBranch` | 225 | `worktree lock` |
| `WorkspaceProviderTests.ReleaseAsync_LockedWorktree_RemovesItAndDeletesItsUntouchedBranch` | 245 | `worktree lock` |
| `PersonalFileExclusionTests.EnsureAsync_AWorktree_AddsTheLineToTheWorktreesOwnExclude` | 40 | `worktree add` |
| `ListedProjectsTests.RepositoryAsync_HttpsOrigin_GivesOwnerAndName` | 18 | `remote add` |
| `RunsDatabaseWipeTests.WipeAsync_RealWorktree_LeavesNoStaleEntryInTheSharedClone` | 555, 564 (and 558 from the second search) | `init -b main`, `worktree add`, and a commit given its own `-c user.name`/`user.email` |
| `ConflictJudgeTests.RunAsync_AHeldFilesChange_IsWrittenUnderItsOwnPath` | 295, 296 | `add`, `commit` |
| `ConflictJudgeTests.RunAsync_AHeldFileWhoseModeAloneChanged_SaysSoInsteadOfAnEmptyChange` | 334, 335 | `add`, `commit` |
| `StepCommitsTests.MergeHistoryAsync_AMergeOpenOnAConflict_ReadsHeadAndMergeHeadAsTheRunAndBaseSides` | 422-435 (8 lines) | `checkout`, `add`, `commit`, `merge` |
| `LockedFilesGuardTests.RestoreAllowedAsync_AFileThatIsNotUtf8Text_ComesBackByteForByte` (through its helper `CommitAsync`) | 511, 512 | `add`, `commit` |
| `AgentStepRunnerRunAsyncCheckTests.RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt` | 383, 384 | `add`, `commit` |
| `AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndPushes` | 265, 266 | `add`, `commit` |
| `AgentStepRunnerRunAsyncClaudeTests.RunAsync_RealClaudeCode_PlansEditsAndCommits` (the opt-in real-agent test, one of the 10 skipped; it costs nothing in the count) | 43, 44 | `add`, `commit` |
| `BaseMergeTests.StartAsync_MergeLeftOpen_ClosesItFirst` | 118 | `add` |
| `LandingStepTests.RunAsync_PushFails_ReportsItAndPublishesNothing` | 60 | `remote set-url` |
| `PersonStepRunnerTests.AnswerAsync_AllowForOneHeldFileAndDropForAnother_RestoresOnlyTheDroppedOne` | 229, 230 | `add`, `commit` |
| `PersonStepRunnerTests.AnswerAsync_AllowAndDropAtAJoinedPause_TheRealGuardHoldsNeitherFileAgain` | 280, 281 | `add`, `commit` |
| `PersonStepRunnerTests.AnswerAsync_DropAfterAnAllowAndALaterChange_RestoresTheAllowedContent` | 343, 344 | `add`, `commit` |
| `PersonStepRunnerTests.AnswerAsync_DropAfterAReviewsCommitApart_PutsTheReviewsOwnVersionBack` | 434, 435 | `add`, `commit` |

Hits are in all the classes searched, not only the ones a card carded.

**The init/config cost that remains.** The by-test file's tests whose verbs include `init` or `config`:
**103 tests, 1,658 launches**, of which **424** are the `init` and `config` launches themselves
(the interim count had 130 tests and 2,935 launches). That cost is mostly the fixtures, not the bodies:
`TempRepository.NewAsync` is `init`, three `config`, `add`, `commit` (6 launches) for every test that uses it, and
the per-test table cannot tell a body from a fixture; the 53 lines above are the bodies.

## Every remaining real-git test

**185 tests, 2,620 launches** (all of the attributed launches), in 28 classes. *Verbs* are copied from
`launch-after-704.by-test.csv` (the count of each git verb the test started). *Floor* is what the
test starts once its setup is gone, in the card's sense, which here is the launches it starts today:
this audit may not remove any setup to find a lower number, and the findings name the tests whose
body still arranges through git. Where the test has an allowance row, the counter's own floor from
that row follows in brackets. *Fit it proves* is the real-part fit the test is there for, from the
Context part of its name, a comment in its body or its class summary, with the audit table that
carries it where one does (`#709`, `#710`, `#713`, `#714`, `#782`, `#794`, `#795`; `Contract` is
`StepCommitsContract`, the facts the real store and its stand-in both pass). The 31 tests
with an allowance row are the ones over 20 launches.

### `Runs.BranchRecord.LockedFilesGuardTests` (30 tests, 210 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `AllowedVersionAsync_ABaseGitCannotFind_ThrowsInsteadOfSayingTheFileIsAbsent` | 1 | ls-tree:1 | a base git cannot find throws, not "the file is absent" (name; #714) |
| `AllowedVersionAsync_AFileTheBaseLacks_IsAllowedToBeAbsent` | 1 | ls-tree:1 | a file the base lacks is allowed to be absent (name; #714) |
| `AllowedVersionAsync_ANewerBaseMadeTheFileExecutable_KeepsTheBasesModeInTheMergedVersion` | 15 | cat-file:5 hash-object:4 ls-tree:3 merge-base:2 merge-file:1 | the Allow changed only the bytes, so the mode merges as the base left it (comment; #714) |
| `AllowedVersionAsync_AfterAnAllow_IsTheContentAtTheAnswer` | 5 | ls-tree:3 cat-file:2 | after an Allow, the allowed version is the content at the answer commit (name; #714) |
| `AllowedVersionAsync_AllowedChangeDoesNotApply_IsTheNewerBaseAndSaysSo` | 14 | cat-file:5 hash-object:3 ls-tree:3 merge-base:2 merge-file:1 | an allowed change that does not apply gives the newer base and says so (name; #714) |
| `AllowedVersionAsync_AllowedFileWithAByteOrderMark_StaysAllowed` | 12 | ls-tree:8 cat-file:3 diff:1 | no newer base touched the file, so the Allow is its exact bytes; a merge would decode the mark away (comment; #714) |
| `AllowedVersionAsync_NewerBaseChangedElsewhere_KeepsTheAllowedChange` | 15 | cat-file:5 hash-object:4 ls-tree:3 merge-base:2 merge-file:1 | a newer base that changed another line keeps the allowed change, through a real fetch and merge (name; #714) |
| `AllowedVersionAsync_NoAllow_IsTheBasesVersion` | 2 | cat-file:1 ls-tree:1 | with no Allow, the allowed version is the base's blob (name; #714) |
| `HeldAsync_BaseMergeBringsLockedFilesInCleanly_HoldsNothing` | 4 | cat-file:1 diff:1 ls-tree:1 status:1 | what the base changed in a Resolve's merge is not the agent's change (comment; #714) |
| `HeldAsync_FileTheCardNames_KeepsIt` | 4 | cat-file:1 diff:1 ls-tree:1 status:1 | a file the card names is kept, not held (name; #714) |
| `HeldAsync_ListItselfChanged_HoldsIt` | 4 | cat-file:1 diff:1 ls-tree:1 status:1 | a run that edits the list cannot unlock a file in the same change (comment; #714) |
| `HeldAsync_LockedFileLeftInConflict_HoldsWhatTheAgentWrote` | 4 | cat-file:1 diff:1 ls-tree:1 status:1 | both sides changed the file, so the agent wrote it, and the base touching it grants nothing (comment; #714) |
| `HeldAsync_LockedFilesChangedAndAdded_HoldsThemAndNotTheRest` | 4 | cat-file:1 diff:1 ls-tree:1 status:1 | locked files changed and added are held, the rest are not (name; #714) |
| `HeldAsync_NoListInTheCommit_HoldsNothing` | 2 | ls-tree:1 status:1 | a commit with no list holds nothing (name; #714) |
| `HeldByAsync_CommitWithHeldTrailers_ReadsEachPath` | 5 | add:1 commit:1 interpret-trailers:1 log:1 rev-parse:1 | a commit with Held trailers gives each path back (name; #714) |
| `PutBackAsync_ChangedAndAddedFiles_MatchTheParentAndStageIt` | 2 | diff:1 restore:1 | changed and added files put back match the parent and are staged (name; #714) |
| `RestoreAllowedAsync_AChangeToTheModeAlone_PutsTheAllowedModeBack` | 3 | ls-files:1 ls-tree:1 restore:1 | a mode-only change has the allowed mode put back in the index (name; #714) |
| `RestoreAllowedAsync_AFileThatIsNotUtf8Text_ComesBackByteForByte` | 12 | ls-tree:5 cat-file:2 diff:2 add:1 commit:1 restore:1 | a decoder would mangle stray bytes and drop the mark; a drop gives back the very bytes (comment; #714) |
| `RestoreAllowedAsync_AMergedAllowedVersionWithTheAllowMode_IsWrittenAndStaged` | 32 (row floor 32) | cat-file:8 hash-object:8 ls-tree:6 merge-base:4 merge-file:2 checkout-index:1 diff:1 ls-files:1 update-index:1 | no commit holds a merged version, so its mode is the one the Allow's commit gave the file (comment; #714) |
| `RestoreAllowedAsync_FileAResolveLeftInConflict_KeepsTheBasesChange` | 3 | ls-tree:1 merge-base:1 restore:1 | the allowed version is the base as the Resolve last merged it, so its own change stays (comment; #714) |
| `RestoreAllowedAsync_MixedFiles_WritesOrRemovesThem` | 5 | ls-tree:2 diff:1 restore:1 rm:1 | a changed file is written back and an added one removed (name; #714) |
| `UnallowedAsync_ABaseGitCannotFind_ThrowsInsteadOfHoldingNothing` | 1 | diff:1 | a check that cannot run stops the run at Land rather than reading as nothing changed (comment; #714) |
| `UnallowedAsync_AChangeToALockedFilesModeAlone_IsHeld` | 5 | ls-tree:3 cat-file:1 diff:1 | a change to a locked file's mode alone is held (name; #714) |
| `UnallowedAsync_AFileThatDiffersOnlyWhereTextDecodingHidesIt_IsHeld` | 5 | ls-tree:3 cat-file:1 diff:1 | two files that decode to the same text but differ in bytes are still held (comment; #714) |
| `UnallowedAsync_AllowedFileLeftAsAllowed_IsNotHeldAndChangedAgainIs` | 16 | ls-tree:10 cat-file:4 diff:2 | an allowed file left as allowed is not held; changed again, it is (name; #714) |
| `UnallowedAsync_AnAllowWhoseCommitIsGone_NoLongerAppliesAndTheFileIsAskedAgain` | 9 | cat-file:4 ls-tree:4 diff:1 | a lost Allow commit no longer applies and the file is asked again (comment; #714) |
| `UnallowedAsync_AnAllowedChangeToTheModeAlone_IsNotHeldAgain` | 12 | ls-tree:8 cat-file:3 diff:1 | an allowed mode-only change is not held again (name; #714) |
| `UnallowedAsync_BaseMergeBroughtALockedFileIn_IsNotHeld` | 5 | merge-base:2 cat-file:1 diff:1 ls-tree:1 | a locked file the base merge brought in is not held, through a real fetch and merge (name; #714) |
| `UnallowedAsync_FileNamedByTheCard_IsNotHeld` | 3 | cat-file:1 diff:1 ls-tree:1 | a locked file the card names is not held (name; #714) |
| `UnallowedAsync_LockedFileChangedByAnyCommit_IsHeld` | 5 | ls-tree:3 cat-file:1 diff:1 | a locked file changed by any commit is held (name; #714) |

### `Runs.BranchRecord.StepCommitsTests` (47 tests, 336 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `AnythingChangedAsync_CleanThenUntrackedFile_FalseThenTrue` | 8 | config:3 status:2 add:1 commit:1 init:1 | a clean copy is unchanged and an untracked file changes it (name; Contract) |
| `AnythingChangedAsync_CommittedFileChanged_ReturnsTrue` | 7 | config:3 add:1 commit:1 init:1 status:1 | a changed committed file counts as a change (name; Contract) |
| `AnythingChangedAsync_LockedFilesChanged_ReturnsTrue` | 1 | status:1 | a change to the locked-files list is run work, though it sits beside the runs folder (comment; #709) |
| `AnythingChangedAsync_OnlyBookkeepingChanged_ReturnsFalse` | 7 | config:3 add:1 commit:1 init:1 status:1 | a change only to the run's bookkeeping is not a change (name; Contract) |
| `AnythingChangedAsync_ProfileChanged_ReturnsTrue` | 1 | status:1 | a profile is reviewed like code, so a change under profiles is not bookkeeping (comment; #709) |
| `AnythingChangedAsync_SettingsFileChanged_ReturnsTrue` | 1 | status:1 | a card's settings are run work though they sit beside its records (comment; #709) |
| `ChangedPathsAsync_CommittedFileChanged_NamesIt` | 10 | config:3 add:2 commit:2 init:1 rev-parse:1 status:1 | a changed committed file is named by the changed-paths read (name; Contract) |
| `ChangedPathsAsync_CommittedFileDeleted_NamesIt` | 8 | config:3 status:2 add:1 commit:1 init:1 | a deleted committed file is named by the changed-paths read (name; Contract) |
| `ChangedPathsAsync_RunRecordAndLockedList_LeavesOutOnlyTheRecord` | 7 | config:3 add:1 commit:1 init:1 status:1 | the changed paths leave out the run record only, not the locked list (name; Contract) |
| `ChangedPathsAsync_StagedRename_NamesBothSides` | 1 | status:1 | a staged rename names both sides, so the old path's deletion is committed with the new (comment; #709) |
| `ChangedPathsAsync_UnusualNamesNewFolderAndDeletion_NamesEachAsOnDiskAndStagesThem` | 8 | add:4 status:2 commit:1 rev-parse:1 | git quotes unusual names, so each is named as on disk or staging commits nothing (comment; #709) |
| `CommitChangeAsync_ACommitThatChangedAFile_ReturnsItsDiffAndNoBookkeeping` | 10 | config:3 add:2 commit:2 init:1 rev-parse:1 show:1 | a commit's change is its diff, without the run's bookkeeping (name; Contract) |
| `CommitChangeAsync_AMergeResolvedDifferentlyFromBothParents_ShowsOnlyTheResolution` | 4 | add:1 commit:1 rev-parse:1 show:1 | reviewers see what the resolution wrote, not the base commits the merge brought in (comment; #782) |
| `DiffAsync_CommittedChange_NamesTheFileAndWhatChanged` | 4 | add:1 commit:1 diff:1 rev-parse:1 | the diff text of a committed change (name; #709) |
| `DiffAsync_NothingChanged_ReturnsEmpty` | 1 | diff:1 | the diff of nothing changed is empty (name; #709) |
| `DiffAsync_OnlyBookkeepingCommitted_ReturnsEmpty` | 4 | add:1 commit:1 diff:1 rev-parse:1 | the run's record is bookkeeping, so a reviewer is not handed its churn (comment; #709) |
| `FileAsync_CommitNotInRepository_ReturnsEmpty` | 7 | config:3 add:1 commit:1 init:1 show:1 | a commit not in the repository reads as empty (name; Contract) |
| `FileAsync_CommittedFile_ReturnsItsText` | 10 | config:3 add:2 commit:2 init:1 rev-parse:1 show:1 | a committed file's text is what git shows for it (name; Contract) |
| `FileAsync_LaterCommitChangedTheFile_StillReturnsTheOlderText` | 17 | add:4 show:4 commit:3 config:3 rev-parse:2 init:1 | the real store reads a file as an older commit holds it, though a later commit changed it (name; Contract) |
| `FileAsync_NotARepository_ReturnsEmpty` | 7 | config:3 add:1 commit:1 init:1 show:1 | a folder that is not a repository reads as empty (name; Contract) |
| `FileAsync_PathNotInCommit_ReturnsEmpty` | 8 | config:3 add:1 commit:1 init:1 rev-parse:1 show:1 | a path not in the commit reads as empty (name; Contract) |
| `HeadAsync_NotARepository_Throws` | 7 | config:3 add:1 commit:1 init:1 rev-parse:1 | the head of a folder that is not a repository throws as not-a-repository (name; Contract) |
| `MeasureAsync_AddedFile_CountsFilesAndLines` | 4 | add:1 commit:1 diff:1 rev-parse:1 | the size numstat reports for an added file (name; #709) |
| `MeasureAsync_OnlyBookkeepingCommitted_MeasuresNothing` | 4 | add:1 commit:1 diff:1 rev-parse:1 | bookkeeping alone measures nothing, so landing does not open a pull request on it (comment; #709) |
| `MergeHistoryAsync_AMergeOpenOnAConflict_ReadsHeadAndMergeHeadAsTheRunAndBaseSides` | 11 | commit:3 add:2 checkout:2 log:1 merge:1 rev-list:1 stash:1 | a symmetric range needs no merge base: HEAD is the run's side and MERGE_HEAD the base's (comment; #782) |
| `MergeHistoryAsync_BothSidesTheSameCommit_ListsNothing` | 9 | config:3 add:1 commit:1 init:1 log:1 rev-list:1 rev-parse:1 | both sides on the same commit list nothing (name; Contract) |
| `MergeSideChangesAsync_ACommitWithOneParent_ReturnsThatParentsDiffOfTheNamedPaths` | 11 | config:3 add:2 commit:2 diff:1 init:1 rev-parse:1 show:1 | a one-parent commit returns that parent's diff of the named paths (name; Contract) |
| `MergeSideChangesAsync_AMergeResolvedByTakingTheRunSide_ShowsTheBaseSideItDropped` | 6 | diff:2 add:1 commit:1 rev-parse:1 show:1 | a resolution keeping one side whole leaves git's combined diff empty, so this read shows what it dropped (comment; #782) |
| `MergeSideChangesAsync_APathWithABracket_ReadsOnlyThatFile` | 14 | add:3 commit:3 config:3 rev-parse:2 diff:1 init:1 show:1 | a conflicted path is a name, not a pattern: a[1].md does not read a1.md (comment; Contract) |
| `PushAsync_NoRemote_ReportsFailure` | 8 | config:3 add:1 commit:1 init:1 push:1 receive-pack:1 | a push with no remote is reported as a failure (name; Contract) |
| `PushOrThrowAsync_NoRemote_Throws` | 8 | config:3 add:1 commit:1 init:1 push:1 receive-pack:1 | a push with no remote throws (name; Contract) |
| `RestoreAsync_ChangedAndAddedFiles_MatchesTheCommitAndLeavesHeadAlone` | 4 | clean:1 merge:1 read-tree:1 rev-parse:1 | a retry moves files only: HEAD stays, the branch keeps every attempt, ignored folders survive (comment; #709) |
| `RestoreAsync_MergeInProgress_LeavesNoMergeOpen` | 4 | clean:1 merge:1 read-tree:1 rev-parse:1 | a merge left open survives read-tree and would make the next commit a merge, so none is left open (comment; #709) |
| `RestoreFilesAsync_MissingAndChangedFiles_PutsBackOnlyThoseNamed` | 14 | checkout:3 config:3 rev-parse:3 add:2 commit:2 init:1 | a restore puts back only the missing and changed files it is named (name; Contract) |
| `WriteAsync_AlsoStageDeletedFolder_CommitsEveryFileInItsDeletion` | 4 | add:1 commit:1 rev-parse:1 status:1 | landing clears step words by naming their folder, so a folder stages everything under it (comment; #709) |
| `WriteAsync_AlsoStageNameWithBrackets_CommitsOnlyThatFile` | 4 | add:1 commit:1 rev-parse:1 show:1 | a path is a name on disk: a[1].md does not also match a1.md (comment; #709) |
| `WriteAsync_AlsoStagePathMissing_CommitsAndDoesNotHoldIt` | 11 | config:3 add:2 commit:2 rev-parse:2 init:1 show:1 | a staged path that does not exist still commits and is not held (name; Contract) |
| `WriteAsync_AlsoStagePathMissing_CommitsAndLogsWarning` | 4 | add:1 commit:1 rev-list:1 rev-parse:1 | git refuses a pathspec matching nothing, which would take the step's record down with it (comment; #709) |
| `WriteAsync_AlsoStageWithEverythingOff_CommitsOnlyThatPath` | 12 | config:3 show:3 add:2 commit:2 init:1 rev-parse:1 | with stage-everything off, only the named path is committed (name; Contract) |
| `WriteAsync_AlsoStagedPathDeleted_NextCommitDoesNotHoldIt` | 14 | add:3 commit:3 config:3 rev-parse:2 show:2 init:1 | a staged path deleted afterwards is not held by the next commit (name; Contract) |
| `WriteAsync_Always_WritesTrailersGitCanRead` | 4 | commit:1 interpret-trailers:1 log:1 rev-parse:1 | the trailers written are ones git can read back (name; #709) |
| `WriteAsync_MarkdownBody_KeepsItIntact` | 4 | commit:1 interpret-trailers:1 log:1 rev-parse:1 | git's default cleanup deletes lines starting with #, so markdown headings must survive (comment; #709) |
| `WriteAsync_MergeInProgress_WritesAMergeCommit` | 4 | add:1 commit:1 rev-list:1 rev-parse:1 | a Resolve commits while the merge is open and git concludes it as a two-parent merge (comment; #709) |
| `WriteAsync_NotARepository_Throws` | 7 | config:3 commit:2 add:1 init:1 | a write in a folder that is not a repository throws as not-a-repository (name; Contract) |
| `WriteAsync_NothingChanged_StillCommits` | 10 | config:3 rev-parse:3 commit:2 add:1 init:1 | a write with nothing changed still makes a commit (name; Contract) |
| `WriteAsync_StageEverythingOff_LeavesWorkingCopyAlone` | 11 | config:3 commit:2 show:2 add:1 init:1 rev-parse:1 status:1 | with stage-everything off, the rest of the working copy is left alone (name; Contract) |
| `WriteAsync_StageEverythingOn_CommitsWorkingCopy` | 12 | config:3 add:2 commit:2 show:2 init:1 rev-parse:1 status:1 | with stage-everything on, the whole working copy is committed (name; Contract) |

### `Runs.BranchRecord.StepSealTests` (2 tests, 27 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `CommitAsync_EveryOptionalTrailer_KeepsTheOrderGitReads` | 12 | config:3 add:2 commit:2 rev-parse:2 init:1 interpret-trailers:1 log:1 | repeated and optional trailers keep the order git reads (name; StepSealTests) |
| `CommitAsync_RecordAndWordsFile_AreBothInTheCommitGitReads` | 15 | add:3 config:3 commit:2 log:2 rev-parse:2 init:1 interpret-trailers:1 show:1 | the record and the words file are both in the commit git lists (name; StepSealTests) |

### `Runs.Coordination.ConflictJudgeTests` (2 tests, 21 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_AHeldFileWhoseModeAloneChanged_SaysSoInsteadOfAnEmptyChange` | 10 | config:3 add:2 commit:2 hash-object:1 init:1 rev-parse:1 | a held file whose mode alone changed says so instead of an empty change (name; #782) |
| `RunAsync_AHeldFilesChange_IsWrittenUnderItsOwnPath` | 11 | config:3 add:2 commit:2 diff:1 hash-object:1 init:1 rev-parse:1 | the judge reads a held file's change from its allowed version, named by the file's path (comment; #782) |

### `Runs.Coordination.RunCoordinatorRetryAsyncTests` (6 tests, 217 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt` | 64 (row floor 20) | ls-tree:16 merge-base:16 diff:9 show:7 cat-file:5 rev-parse:3 add:1 clean:1 commit:1 interpret-trailers:1 merge:1 push:1 read-tree:1 status:1 | the guard reads an earlier step's held file from history after a retry, and Land still holds it (name; #795) |
| `RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo` | 37 (row floor 20) | show:13 rev-parse:11 diff:4 add:1 clean:1 commit:1 interpret-trailers:1 merge:1 merge-base:1 push:1 read-tree:1 status:1 | the branch reads starting point, failed commit, retry commit, with nothing reset (comment) |
| `RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack` | 42 (row floor 20) | show:13 rev-parse:9 diff:4 log:4 add:2 commit:2 interpret-trailers:2 push:2 clean:1 merge:1 read-tree:1 status:1 | what an interrupted attempt left is committed under its own outcome and attempt before the retry goes back (comment) |
| `RetryAsync_LeftBehindCommitRefusedByGit_RefusesTheRetryAndKeepsWhatWasLeft` | 4 | rev-parse:2 status:2 | an unwritable left-behind commit stops the retry before the go-back resets the working copy (comment) |
| `RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime` | 42 (row floor 20) | show:13 rev-parse:9 diff:4 clean:3 merge:3 read-tree:3 status:3 add:1 commit:1 interpret-trailers:1 push:1 | a half-done go-back is not committed by the next retry as the ended attempt's leftovers (comment) |
| `RetryAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsWhatItLeftWithoutThem` | 28 (row floor 18) | rev-parse:6 show:5 add:2 checkout:2 commit:2 diff:2 interpret-trailers:2 push:2 clean:1 log:1 merge:1 read-tree:1 status:1 | a stopped second reviewer's leftovers are committed without its partner's moved words file and rebuilt page (comment) |

### `Runs.Coordination.RunCoordinatorWordsAsyncTests` (2 tests, 16 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `WordsAsync_AStepInsertedInFront_StillFindsTheFirstStepsWords` | 10 | config:3 add:2 commit:2 init:1 rev-parse:1 show:1 | words sealed at one position are still found after steps are inserted in front of it (comment; #374) |
| `WordsAsync_WorkingCopyGone_ReturnsEmpty` | 6 | config:3 add:1 commit:1 init:1 | a run whose working copy is gone has no words, not a failure (comment); no git is asked, see Findings |

### `Runs.PullRequestText.PullRequestWordsTests` (1 test, 15 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `Body_AHeldLockedFile_IsNamedWhileUnansweredAndTheSectionGoesAfterAnAllow` | 15 | ls-tree:8 cat-file:3 diff:2 show:2 | a pull request body names a held locked file while unanswered, where a real guard and a real working copy meet (class summary; #795) |

### `Runs.StepRunning.AgentStepRunnerRecordCancelAsyncTests` (1 test, 17 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RecordCancelAsync_AgentLeftAChange_CommitsItCancelledAndAsksForAPush` | 17 | add:3 config:3 rev-parse:3 commit:2 log:2 init:1 interpret-trailers:1 show:1 status:1 | what the agent left when ended is committed as a cancelled step and pushed, giving a retry a checkpoint (name) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncAskedAgainTests` (2 tests, 52 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_AskedAgain_KeepsTheFirstRunsWordsAndDropsTheSecondsClosingWords` | 34 (row floor 20) | add:6 config:6 commit:4 rev-parse:4 status:4 diff:2 init:2 interpret-trailers:2 push:2 show:2 | an asked-again Check or Review keeps the first run's words in its committed words file (name; #710) |
| `RunAsync_CheckPressesOnTheSecondAsk_EndsWithItsAnswerAndSaysSo` | 18 | add:3 config:3 commit:2 log:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 | a Check that presses its answer only on the second ask ends with it and says so, in a real commit (name; #710) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncCheckTests` (6 tests, 141 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_CheckAgentFailsAfterPressingFail_ReturnsNoVerdict` | 17 | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 | only an agent that finished has a verdict, and the record page in the commit says failed (comment; #710) |
| `RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt` | 49 (row floor 20) | add:5 rev-parse:5 commit:4 config:4 status:3 clone:2 diff:2 for-each-ref:2 interpret-trailers:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 unpack-objects:2 upload-pack:2 branch:1 cat-file:1 init:1 ls-tree:1 reset:1 show:1 symbolic-ref:1 worktree:1 | a Check's edit of the locked list is held and committed apart, so Allow keeps it and Drop restores it (comment) |
| `RunAsync_CheckPressesBlocked_ReturnsBlockedAndTheSubjectSaysBlocked` | 17 | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 | a Check the machine blocked is not a success, and its commit subject says blocked (comment; #710) |
| `RunAsync_CheckPressesFailWithNoFailure_StoresOneUnnamedFailureNumberedInItsWordsFile` | 17 | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 | an unnamed failure is stored as a press and numbered in the words file sealed by the commit (comment; #420) |
| `RunAsync_CheckWordsFileCannotBeWritten_FailsAndReturnsNoCheckVerdict` | 18 | add:3 config:3 commit:2 log:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 | a Check that lost its words has no verdict, so a FAIL does not send the loop round (comment; #710) |
| `RunAsync_CheckWritesFiles_CommitsThemApartUnderTheCheck` | 23 (row floor 18) | add:4 commit:3 config:3 rev-parse:3 interpret-trailers:2 show:2 status:2 diff:1 init:1 log:1 push:1 | a Check's own commit holds only its words and the record, and other files it wrote are committed apart (comment; ADR-013 §5) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncCommitTests` (5 tests, 96 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_ACheckThatGoesRound_RecordCarriesNoSentence` | 17 | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 | a Check sent round by the loop has not ended the run, so its commit's record has no sentence (comment) |
| `RunAsync_APlanThatDoesNotEndTheRun_RecordCarriesNoSentence` | 16 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 | a succeeded step's record in its own commit carries no sentence yet (comment) |
| `RunAsync_AStepEnds_PushesTheBranch` | 31 (row floor 20) | rev-parse:6 add:5 commit:2 diff:2 for-each-ref:2 interpret-trailers:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 status:2 unpack-objects:2 | a step's end, succeeded or failed, pushes the branch, so GitHub is never more than one step behind (comment; #794) |
| `RunAsync_CancelledAsTheAgentFinishes_StillCommitsTheStep` | 17 | add:3 config:3 rev-parse:3 commit:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 status:1 | a cancel arriving as the agent finishes does not stop the step's commit (comment) |
| `RunAsync_PushFails_SucceedsAndLogsWarning` | 15 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 status:1 | a push that cannot happen leaves the step's result unchanged and logs a warning (comment) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncEditTests` (6 tests, 86 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_AgentAnnouncesModelAndEffort_NamesItsFileByThem` | 16 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 | a step's words file is named by the model and effort the agent announced, matching a later reader's path (comment) |
| `RunAsync_AgentSaysNothing_WritesThePlaceholderToItsFile` | 16 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 | an empty reply is still words about the step: the committed file holds a placeholder (comment) |
| `RunAsync_EditChangesFiles_ReportsSize` | 17 | add:4 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 | an Edit that changes files reports the change's size in the step's sentence (name; inline comment) |
| `RunAsync_EditCommitCannotBeWritten_StillSucceeds` | 8 | config:3 add:1 commit:1 init:1 rev-parse:1 status:1 | an Edit's product is the working-copy change, so a lost commit leaves it counted (comment; #196) |
| `RunAsync_EditOnlyTouchesRecord_FailsAsNoChange` | 14 | add:3 log:2 rev-list:2 rev-parse:2 commit:1 diff:1 interpret-trailers:1 push:1 status:1 | nothing under the tool's own bookkeeping folder counts as work, so an Edit touching only the record fails (comment; #795) |
| `RunAsync_WordsFileCannotBeWritten_SaysSoAndStillSucceeds` | 15 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 status:1 | a words file that cannot be written is said in the step's sentence and the step still succeeds (comment) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncFixTests` (3 tests, 74 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_CheckFailsWithTheLoopUnused_CommitsItsRecordAsFixRequested` | 17 | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 | the record in a Check's own commit says "fix requested" when the loop sends it round (comment; #710) |
| `RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag` | 29 (row floor 20) | add:8 commit:6 rev-parse:6 config:3 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 | the role list inside RunAsync's result leaves a FixCheck out, so a flag-looking line pauses nothing (comment; no git is read, see Findings) |
| `RunAsync_FixChangesNoFiles_SucceedsWithNothingToFix` | 28 (row floor 20) | add:7 commit:5 rev-parse:5 config:3 show:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 status:1 | a fix whose review pressed no finding still makes a commit with Outcome succeeded (comment; #710) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncLimitsTests` (2 tests, 23 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort` | 15 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 status:1 | the after-step time limit starts when the agent ends, so a long agent run is not cut short (name; no git is read, see Findings) |
| `RunAsync_WorkAfterTheAgentRunsOutOfTime_FailsTheStep` | 8 | config:3 add:1 commit:1 init:1 rev-parse:1 status:1 | work after the agent that outruns the 30-minute limit fails the step with a timeout sentence (name; no git is read, see Findings) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncLockedFilesTests` (3 tests, 70 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_AnEarlierStepsHeldListEdit_UnlocksNothingForALaterStep` | 29 (row floor 20) | add:6 diff:4 rev-parse:4 status:4 cat-file:3 ls-tree:3 commit:2 interpret-trailers:2 show:1 | an earlier step's held edit of the locked list unlocks nothing for a later step (name; #794) |
| `RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndPushes` | 21 (row floor 20) | add:3 rev-parse:3 diff:2 status:2 cat-file:1 commit:1 for-each-ref:1 interpret-trailers:1 log:1 ls-tree:1 pack-objects:1 push:1 receive-pack:1 rev-list:1 unpack-objects:1 | a held change to a locked file reaches the run's branch with its Held trailer, pushed (comment; #794) |
| `RunAsync_EditChangesOnlyFreeFiles_HoldsNothingAndPushes` | 20 | add:3 rev-parse:3 diff:2 status:2 cat-file:1 commit:1 for-each-ref:1 interpret-trailers:1 ls-tree:1 pack-objects:1 push:1 receive-pack:1 rev-list:1 unpack-objects:1 | an Edit that changes only free files holds nothing and pushes the branch (name; #794) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncPlanTests` (4 tests, 55 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_PlanCommitCannotBeWritten_StillSucceeds` | 8 | config:3 add:1 commit:1 init:1 rev-parse:1 status:1 | a Plan whose commit cannot be written still succeeds, since only a Review's or Check's words are read later (name) |
| `RunAsync_PlanStepFinishes_CommitsTheRecordAndItsWordsFileOnly` | 15 | show:3 add:2 log:2 rev-parse:2 commit:1 diff:1 interpret-trailers:1 push:1 rev-list:1 status:1 | a plan commits no files of its own yet carries the run's record and its words file forward (name; comment) |
| `RunAsync_PlanStepRenamed_CommitsUnderItsOwnName` | 16 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 status:1 | a renamed plan step's commit carries the step's own name in its Step trailer (name) |
| `RunAsync_PlanStepWritesFiles_LeavesThemUncommitted` | 16 | add:3 config:3 commit:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 push:1 | a plan that writes files anyway has them left uncommitted, not swept into its commit (name) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncResolveTests` (6 tests, 149 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit` | 33 (row floor 33) | rev-parse:8 rev-list:4 add:3 diff:2 merge:2 pack-objects:2 unpack-objects:2 commit:1 fetch:1 for-each-ref:1 interpret-trailers:1 log:1 push:1 receive-pack:1 stash:1 status:1 upload-pack:1 | a Resolve whose agent failed leaves no merge open for the failed step's commit to sweep in (name) |
| `RunAsync_ResolveBaseNowMergesCleanlyButCannotCommit_FailsAndClosesTheMerge` | 13 | rev-parse:4 merge:2 diff:1 fetch:1 pack-objects:1 rev-list:1 stash:1 unpack-objects:1 upload-pack:1 | a clean merge whose commit git refuses says so and closes the merge, not hands a failed commit on (name) |
| `RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent` | 23 (row floor 23) | add:3 rev-list:3 rev-parse:3 pack-objects:2 unpack-objects:2 commit:1 diff:1 fetch:1 for-each-ref:1 interpret-trailers:1 merge:1 push:1 receive-pack:1 stash:1 upload-pack:1 | a Resolve whose base now merges cleanly commits the merge without launching the agent (name) |
| `RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge` | 33 (row floor 33) | rev-parse:8 rev-list:4 add:3 diff:2 merge:2 pack-objects:2 unpack-objects:2 commit:1 fetch:1 for-each-ref:1 interpret-trailers:1 log:1 push:1 receive-pack:1 stash:1 status:1 upload-pack:1 | a Resolve that leaves a conflict marker fails and has its merge undone, so no half-resolved merge is committed (name) |
| `RunAsync_ResolveWhoseCommitCannotBeWritten_FailsAndClosesTheMerge` | 18 | rev-parse:6 merge:2 rev-list:2 diff:1 fetch:1 log:1 pack-objects:1 stash:1 status:1 unpack-objects:1 upload-pack:1 | a Resolve whose commit git refuses leaves no merge open for the next step's commit to conclude (name) |
| `RunAsync_Resolve_HandsTheAgentTheConflictedFiles` | 29 (row floor 29) | rev-parse:5 rev-list:4 add:3 diff:2 pack-objects:2 unpack-objects:2 commit:1 fetch:1 for-each-ref:1 interpret-trailers:1 log:1 merge:1 push:1 receive-pack:1 stash:1 status:1 upload-pack:1 | a Resolve over a conflicting base merge hands the agent the conflicted files, and its commit concludes the merge (name) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncReviewTests` (6 tests, 184 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `CommitRoundApartAsync_FilesLeftByTheRound_CommitsAndPushesThemApartOnce` | 37 (row floor 20) | config:4 rev-parse:4 add:2 clone:2 commit:2 for-each-ref:2 log:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 unpack-objects:2 upload-pack:2 branch:1 init:1 interpret-trailers:1 reset:1 status:1 symbolic-ref:1 worktree:1 | the round's stray files become one commit of their own, made after both words files and pushed (name; #418) |
| `RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndPushes` | 50 (row floor 20) | rev-parse:6 add:5 commit:4 config:4 status:3 clone:2 diff:2 for-each-ref:2 interpret-trailers:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 unpack-objects:2 upload-pack:2 branch:1 cat-file:1 init:1 log:1 ls-tree:1 reset:1 symbolic-ref:1 worktree:1 | a review's stray change to a locked file is held and rides in the commit apart, which is pushed (name) |
| `RunAsync_ReviewChangesNothing_MakesOneCommit` | 19 | add:3 config:3 commit:2 rev-list:2 rev-parse:2 status:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 | a review that leaves nothing behind makes one commit, with no commit apart (name) |
| `RunAsync_ReviewDoesNotFinish_CommitsItsFilesApartToo` | 22 (row floor 14) | add:4 commit:3 config:3 rev-parse:3 interpret-trailers:2 log:2 status:2 diff:1 init:1 push:1 | a review that never gave a verdict still has its file committed apart under its own name (name) |
| `RunAsync_ReviewWordsFileCannotBeWritten_FailsAndCommitsAsFailed` | 20 | add:3 config:3 rev-parse:3 commit:2 diff:2 log:2 status:2 init:1 interpret-trailers:1 push:1 | a review whose words file cannot be written fails, and its commit is still written saying so (name) |
| `RunAsync_ReviewWritesFiles_CommitsThemApartWithTheStepsTrailers` | 36 (row floor 20) | add:6 rev-parse:6 commit:4 status:4 config:3 interpret-trailers:3 show:3 diff:2 log:2 push:2 init:1 | a reviewer's stray file is committed apart under the step's name, not absorbed by the next step's commit (name) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncSecondReviewerTests` (3 tests, 150 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RecordCancelAsync_SecondReviewerStoppedWithItsPartnersWordsMoved_CommitsNoRemovalOfThem` | 27 (row floor 24) | rev-parse:7 add:6 commit:5 config:3 checkout:2 init:1 interpret-trailers:1 push:1 show:1 | a cancel commit puts back a missing partner's words file and does not commit its removal (comment) |
| `RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndPutsItBack` | 89 (row floor 30) | rev-parse:19 add:16 commit:14 show:10 config:9 diff:5 status:5 log:4 init:3 interpret-trailers:2 push:2 | the second reviewer runs without its partner's words file in the working copy, which is put back after each ending (comment) |
| `RunReviewAsync_BothReviewersRunning_WritesNothingUntilItsDraftIsSealed` | 34 (row floor 18) | rev-parse:9 add:6 commit:5 show:4 config:3 diff:2 status:2 init:1 interpret-trailers:1 push:1 | a paired reviewer's read writes nothing; only sealing its draft writes its words and its commit (comment) |

### `Runs.StepRunning.AgentStepRunnerRunAsyncSessionTests` (4 tests, 83 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_EachAttempt_WritesTheAttemptAndItsCauseInItsCommit` | 32 (row floor 18) | add:6 config:6 commit:4 rev-parse:4 diff:2 init:2 interpret-trailers:2 log:2 push:2 status:2 | a step's commit carries its Attempt and Cause trailers and the agent's session (name) |
| `RunAsync_NoSessionId_OmitsSessionTrailer` | 16 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 log:1 push:1 status:1 | a step whose agent gave no session id writes no Session trailer (name) |
| `RunAsync_OutOfAllowance_CommitsAndRecordsItAsInterrupted` | 19 | add:4 config:3 commit:2 log:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 | a step that runs out of allowance commits and records itself as interrupted, in subject, trailer and page (name) |
| `RunAsync_WithAClock_StampsTheStepAndItsCostFromIt` | 16 | add:3 config:3 commit:2 rev-parse:2 diff:1 init:1 interpret-trailers:1 push:1 show:1 status:1 | the runner stamps the sealed record and the cost row from the one clock it was handed (name) |

### `Runs.StepRunning.BaseMergeTests` (6 tests, 85 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `AbortAsync_AbortRefusedWithMarkersLeft_PutsTheFilesBackAsHeadHasThem` | 15 | rev-parse:4 merge:3 diff:1 fetch:1 pack-objects:1 read-tree:1 rev-list:1 stash:1 unpack-objects:1 upload-pack:1 | after a refused abort the files go back as HEAD has them, with no markers or base-staged file left (comment; #713) |
| `AbortAsync_AbortRefused_ForgetsTheMerge` | 14 | merge:3 rev-parse:3 diff:1 fetch:1 pack-objects:1 read-tree:1 rev-list:1 stash:1 unpack-objects:1 upload-pack:1 | git refuses to abort after the agent edited a staged file, and the merge is forgotten anyway (comment; #713 row 15) |
| `StartAsync_BaseChangedTheSameLine_LeavesTheMarkersInTheFile` | 11 | rev-parse:3 diff:1 fetch:1 merge:1 pack-objects:1 rev-list:1 stash:1 unpack-objects:1 upload-pack:1 | a started merge names the conflicted file, git leaves its markers, and the merge stays open (name; #713) |
| `StartAsync_MergeLeftOpen_ClosesItFirst` | 20 | rev-parse:4 merge:3 diff:2 fetch:2 rev-list:2 stash:2 upload-pack:2 add:1 pack-objects:1 unpack-objects:1 | a resolved merge left open does not survive into the next Resolve: each start begins from a fresh merge (comment; #713) |
| `TrialAsync_BaseChangedTheSameLine_NamesTheFileAndLeavesNoMergeOpen` | 13 | rev-parse:4 merge:2 diff:1 fetch:1 pack-objects:1 rev-list:1 stash:1 unpack-objects:1 upload-pack:1 | git's trial merge names the conflicted file and leaves HEAD and no merge open (name; #713) |
| `TrialAsync_BaseMovedElsewhere_ReturnsNoConflictAndLeavesHeadUnchanged` | 12 | rev-parse:3 merge:2 diff:1 fetch:1 pack-objects:1 rev-list:1 stash:1 unpack-objects:1 upload-pack:1 | git's trial merge of a base that moved elsewhere reports no conflict and leaves HEAD and no merge open (name; #713) |

### `Runs.StepRunning.LandingStepTests` (5 tests, 73 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RunAsync_BranchCarriesAMergeOfTheBase_MeasuresOnlyThisRunsChange` | 19 | add:2 for-each-ref:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 unpack-objects:2 commit:1 diff:1 interpret-trailers:1 merge-base:1 rev-parse:1 | measuring from the merge base counts only the run's own work, not a base a Resolve merged in (comment; #794) |
| `RunAsync_LockedFileDiffersFromAllowed_PublishesNothingAndNamesIt` | 9 | ls-tree:3 merge-base:3 cat-file:1 diff:1 rev-parse:1 | landing meets the real locked-file guard over a real working copy and publishes nothing when a file differs (comment; #794) |
| `RunAsync_PushFails_ReportsItAndPublishesNothing` | 5 | diff:1 merge-base:1 push:1 receive-pack:1 remote:1 | a push git refuses fails landing with the stated sentence and opens no pull request (comment; #794) |
| `RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest` | 20 | add:2 for-each-ref:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 rev-parse:2 unpack-objects:2 commit:1 diff:1 interpret-trailers:1 merge-base:1 | a real push reaches the origin, and the title, head, base and closing line reach the pull request (comment; #794) |
| `RunAsync_RunHasStepFiles_ClearsThemWithTheRecord` | 20 | add:2 for-each-ref:2 pack-objects:2 push:2 receive-pack:2 rev-list:2 unpack-objects:2 commit:1 diff:1 interpret-trailers:1 merge-base:1 rev-parse:1 show:1 | the clearing commit takes the record and the steps' folder off the branch (comment; #794) |

### `Runs.StepRunning.PersonStepRunnerTests` (9 tests, 193 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` | 14 | config:6 add:2 commit:2 init:2 rev-parse:2 | a cause that stops a drop refuses the answer and keeps the held file (name; #710 says its row reads the file on disk) |
| `AnswerAsync_ACauseStopsTheAnswer_RefusesAndLeavesTheRunWaiting` | 27 (row floor 16) | config:9 add:5 commit:4 init:3 rev-parse:3 rev-list:2 interpret-trailers:1 | whichever git call fails, the answer is not taken and the run stays waiting with no commit (comment) |
| `AnswerAsync_AllowAndDropAtAJoinedPause_TheRealGuardHoldsNeitherFileAgain` | 36 (row floor 16) | ls-tree:11 add:5 commit:4 rev-parse:4 cat-file:3 config:3 diff:2 interpret-trailers:2 init:1 restore:1 | the real guard reads an Allow from the answer's commit and the recorded concern answers, and holds neither file afterwards (comment) |
| `AnswerAsync_AllowForOneHeldFileAndDropForAnother_RestoresOnlyTheDroppedOne` | 22 (row floor 14) | add:5 commit:4 rev-parse:4 config:3 interpret-trailers:2 init:1 ls-tree:1 restore:1 show:1 | with one held file allowed and another dropped, only the dropped one is restored (name; #710) |
| `AnswerAsync_Always_WritesEveryTrailerButAgent` | 14 | add:3 config:3 rev-parse:3 commit:2 init:1 interpret-trailers:1 log:1 | a person's step writes its own facts as trailers, and none for an agent or session (comment; #710) |
| `AnswerAsync_DropAfterAReviewsCommitApart_PutsTheReviewsOwnVersionBack` | 24 (row floor 16) | rev-parse:6 add:5 commit:5 config:3 interpret-trailers:2 init:1 ls-tree:1 restore:1 | a Drop undoes a Review's stray locked-file edit, so only what the run had at the review stays (comment; ADR-013 §5) |
| `AnswerAsync_DropAfterAnAllowAndALaterChange_RestoresTheAllowedContent` | 26 (row floor 16) | add:6 commit:5 rev-parse:5 config:3 ls-tree:3 cat-file:1 init:1 interpret-trailers:1 restore:1 | a Drop after an earlier Allow and a later change restores the allowed content (name; #710) |
| `AnswerAsync_WaitingPersonStep_SealsTheWordsInTheStepFile` | 16 | add:3 config:3 commit:2 log:2 rev-parse:2 show:2 init:1 interpret-trailers:1 | a person's answer is sealed as the step's own file in the commit that carries the record (name; #710) |
| `AnswerAsync_WorkingCopyAlreadyChanged_LeavesThoseFilesAlone` | 14 | add:3 config:3 commit:2 rev-parse:2 init:1 interpret-trailers:1 show:1 status:1 | the answer's commit leaves files already changed in the working copy out of it (comment; #710) |

### `Runs.StepRunning.ReviewerIsolationTests` (1 test, 13 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RestoreAsync_ThePartnersFileAndThePageWereLeftChanged_PutsBothBackFromTheLastCommit` | 13 | config:3 add:2 checkout:2 commit:2 rev-parse:2 init:1 status:1 | after a stop, the partner's words file and the run page are put back from the branch's last commit (class summary; #710) |

### `Runs.Storage.RunsDatabaseWipeTests` (1 test, 19 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `WipeAsync_RealWorktree_LeavesNoStaleEntryInTheSharedClone` | 19 | worktree:6 rev-parse:4 branch:3 symbolic-ref:2 commit:1 init:1 reset:1 status:1 | wiping a run's database leaves no stale worktree entry in the shared clone (name; comment) |

### `Settings.ListedProjectsTests` (2 tests, 15 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `RepositoryAsync_HttpsOrigin_GivesOwnerAndName` | 8 | config:3 remote:2 add:1 commit:1 init:1 | both origin forms are read by one rule, proved in the unit tests; this is the real git remote that reaches it (comment) |
| `RepositoryAsync_NoOrigin_GivesNullAndTheSentence` | 7 | config:3 add:1 commit:1 init:1 remote:1 | a checkout with no origin remote gives null and the sentence (name) |

### `Settings.PersonalFileExclusionTests` (6 tests, 42 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `EnsureAsync_ACheckout_AddsTheLineOnce` | 8 | config:3 rev-parse:2 add:1 commit:1 init:1 | a checkout gets the line once, written through real git (name; class summary) |
| `EnsureAsync_AWorktree_AddsTheLineToTheWorktreesOwnExclude` | 12 | config:3 rev-parse:2 add:1 branch:1 commit:1 init:1 reset:1 symbolic-ref:1 worktree:1 | the line goes in the worktree's own exclude, written through real git (name; class summary) |
| `EnsureAsync_AlreadyPresent_ChangesNothing` | 7 | config:3 add:1 commit:1 init:1 rev-parse:1 | a line already present changes nothing (name) |
| `EnsureAsync_ExcludeFileCannotBeWritten_LogsAndDoesNotThrow` | 7 | config:3 add:1 commit:1 init:1 rev-parse:1 | an exclude file that cannot be written logs and does not throw (name) |
| `EnsureAsync_NotACheckout_LogsAndDoesNotThrow` | 1 | rev-parse:1 | a folder that is not a checkout logs and does not throw (name) |
| `EnsureAsync_TheToolsOwnClone_AddsTheLine` | 7 | config:3 add:1 commit:1 init:1 rev-parse:1 | the tool's own clone gets the line (name) |

### `Workspaces.WorkspaceProviderTests` (14 tests, 158 launches)

| Test | Floor (launches) | Verbs | Fit it proves |
|---|---:|---|---|
| `CreateAsync_LeftoverFromACutOffClone_ClonesAfresh` | 9 | worktree:2 branch:1 clone:1 init:1 reset:1 rev-parse:1 symbolic-ref:1 upload-pack:1 | a clone cut off partway leaves a sibling with a .git in it, which the next run clears and clones again (comment) |
| `ReleaseAsync_LockNotHeld_ThrowsAndLeavesTheFolder` | 10 | config:2 add:1 branch:1 commit:1 init:1 reset:1 rev-parse:1 symbolic-ref:1 worktree:1 | NO FIT STATED: the name gives the circumstance (the data-folder lock is not held) and the refusal; the `rev-parse` is the arrangement, the assertion is the exception and a folder on disk |
| `ReleaseAsync_LockedWorktree_RemovesItAndDeletesItsUntouchedBranch` | 18 | worktree:6 branch:3 config:2 rev-parse:2 add:1 commit:1 init:1 reset:1 symbolic-ref:1 | a locked worktree is released and its untouched branch deleted (name) |
| `SweepAsync_FolderNamedOnlyByADamagedRow_KeepsIt` | 9 | config:2 add:1 branch:1 commit:1 init:1 reset:1 symbolic-ref:1 worktree:1 | a folder named only by a damaged stored row is kept (name) |
| `SweepAsync_FolderNamingAnotherCopysClone_DeletesItWithoutGit` | 9 | config:2 add:1 branch:1 commit:1 init:1 reset:1 symbolic-ref:1 worktree:1 | a copied data folder's working copies name another copy's clone, so git must not run there (comment; #538) |
| `SweepAsync_FolderWithNoGitFile_DeletesIt` | 5 | config:2 add:1 commit:1 init:1 | a folder with no .git file is deleted (name) |
| `SweepAsync_GitRefusesToRemove_DeletesTheFolderAndKeepsItsBranch` | 13 | worktree:4 branch:2 config:2 add:1 commit:1 init:1 reset:1 symbolic-ref:1 | with its record gone from the clone, git refuses to remove the folder, which is deleted while its branch is kept (name; comment) |
| `SweepAsync_LockNotHeld_LeavesEveryFolder` | 9 | config:2 add:1 branch:1 commit:1 init:1 reset:1 symbolic-ref:1 worktree:1 | NO FIT STATED: the name gives the circumstance (the data-folder lock is not held) and the outcome; the assertion is a folder on disk |
| `SweepAsync_LockedWorktree_RemovesItAndKeepsItsBranch` | 15 | worktree:6 branch:2 config:2 add:1 commit:1 init:1 reset:1 symbolic-ref:1 | a locked worktree is removed by the sweep and its branch kept (name) |
| `SweepAsync_OneFolderCannotBeRemoved_StillRemovesTheOthers` | 20 | worktree:6 branch:3 reset:3 symbolic-ref:3 config:2 add:1 commit:1 init:1 | NO FIT STATED: the name gives the circumstance, and the refusal is injected by a stand-in git runner |
| `SweepAsync_OneOwnedAndOneUnownedWorktree_RemovesOnlyTheUnowned` | 18 | worktree:6 branch:3 config:2 reset:2 symbolic-ref:2 add:1 commit:1 init:1 | of two real worktrees, only the unowned one is removed (name) |
| `SweepAsync_OwnedPathDiffersInCaseAndTrailingSeparator_KeepsTheFolder` | 9 | config:2 add:1 branch:1 commit:1 init:1 reset:1 symbolic-ref:1 worktree:1 | NO FIT STATED: the name gives a path-spelling case only |
| `SweepAsync_RunsFolderEmpty_DoesNothing` | 5 | config:2 add:1 commit:1 init:1 | NO FIT STATED: the name says only that the runs folder is empty |
| `SweepAsync_SecondCopyHoldsAnotherDataFolder_LeavesFirstCopysFolders` | 9 | config:2 add:1 branch:1 commit:1 init:1 reset:1 symbolic-ref:1 worktree:1 | a second copy with its own data folder leaves the first copy's working copies alone (comment; #538) |

Five tests state no fit at all (`WorkspaceProviderTests`: `ReleaseAsync_LockNotHeld_ThrowsAndLeavesTheFolder`,
`SweepAsync_LockNotHeld_LeavesEveryFolder`, `SweepAsync_OneFolderCannotBeRemoved_StillRemovesTheOthers`,
`SweepAsync_OwnedPathDiffersInCaseAndTrailingSeparator_KeepsTheFolder` and
`SweepAsync_RunsFolderEmpty_DoesNothing`): the name gives a circumstance, no comment gives the real
git part, and they are findings. The 26 contract facts in `StepCommitsTests` state their fit only
through the fact's name, and are one grouped finding.

## The Definition of done of #704, checked

One line each. *Met* means the two measured files and the code in the checkout bear it out;
nothing was rerun.

1. **The count is recorded.** Met. `launch-after-704.csv` and `launch-after-704.by-test.csv`, at
   `a363d17`, 2026-12-05, git 2.43.0.windows.1, CPU 3.2%, stamped quiet: 1,027 cases, 2,620 attributed
   and 446 unattributed launches, **3,066** in all.
2. **No test is over 20 without a row.** Met. 31 tests start more than 20 launches and
   `test-launch-exceptions.csv` has exactly those 31 rows. The reasons are another matter: six of
   them go to #778 (*The allowances*; findings 21 to 26, and 27 for the allowances above the count).
3. **No whole-step test asserts no git artifact yet starts real git.** **Not met.** Of the 83 tests
   under `Runs.StepRunning`, `Runs.Coordination` and `Runs.PullRequestText` (1,813 launches), 74 read
   git, 3 do so only weakly and **6 read none** (80 launches): the Fix flag-line test,
   `RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort`, `RunAsync_WorkAfterTheAgentRunsOutOfTime_FailsTheStep`,
   `RunAsync_PlanCommitCannotBeWritten_StillSucceeds`, `WordsAsync_WorkingCopyGone_ReturnsEmpty` and
   `AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` (findings 1 to 6; the weak ones are
   findings 7 to 13).
4. **No setup verb in a body.** **Not met** (finding 20). The card's first search finds 53 lines in 13 files: 37
   arrange real git in a body (19 tests), 6 are a fixture inside `WorkspaceProviderTests` and 10
   are reads; the second search finds one more arranging line. The init/config cost that remains is
   103 tests and 1,658 launches, 424 of them `init` and `config` (the interim count: 130 tests and
   2,935 launches).
5. **Every remaining real-git test names its fit, its verbs and its floor.** **Mostly met.** All 185
   have verbs and a floor. Five state no fit (all in `WorkspaceProviderTests`, finding 17), and the 26
   `StepCommitsContract` facts state theirs only through the fact's name.
6. **Full suites are green.** Met, as recorded for the count and not rerun here: integration **1,017
   passed, 10 skipped, 0 failed**; unit **2,873 passed**.
7. **#722 is closed.** Met as the card states it: closed since 2026-10-29. This audit ran no GitHub
   command, so it takes the date from the card.

The epic's *aim* is a separate line, and it is reported above and not gated: 3,066 against 4,700 to
4,950.

## Wall-clock

Three different clocks, each labelled; they are not comparable and none is gated (launches are the
measure, seconds are reported):

| What | Time | What it measures |
|---|---:|---|
| A normal `dotnet test src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests` at `a363d17`, quiet machine | **17 s** test time, **22 s** wall clock | the suite as it is run, classes in parallel, 0 failed |
| The counter's run (`count-git-launches.ps1`), classes one at a time, with git's trace on | **2 m 56 s** (1,017 passed, 10 skipped, 0 failed) | the same suite run serially under the counter, which is why it is the slow one |
| The sum of the per-class quiet seconds in `launch-after-704.csv` (`TOTAL` row) | 173.2 s | the same serial run read class by class; 2 m 56 s is 176 s, so the class rows sum to 2.8 s less than the run time the card records, and this audit does not explain the difference |

For the lock-in the same `TOTAL` row reads 1,100.9 s (`launch-after-656.csv`) and for the interim
213 s. The 17 s and 22 s are what a person waits for; the 2 m 56 s is what the count cost.

## Findings

Reported, not gated: nothing here changes a test, a count or a file in `src/tests` other than this
one. Each entry gives the test, what is wrong and the owner. **#704** is the owner unless the entry
says otherwise; **#778** (Simpler tests) owns the allowance reasons.

### Whole-step tests that assert nothing git answered (owner #704)

1. `AgentStepRunnerRunAsyncFixTests.RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag` (29 launches).
   It asserts `Succeeded` and a null `Flag`, and both follow from the step's role and a non-empty
   reply. Git only supplies the seeded words. The 29 launches buy no assertion. Its allowance reason
   is entry 21.
2. `AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort` (15). Its
   only assertion is `result.Succeeded`; the time limit is a clock, not git.
3. `AgentStepRunnerRunAsyncLimitsTests.RunAsync_WorkAfterTheAgentRunsOutOfTime_FailsTheStep` (8).
   `HoldingCommits` hangs and never reaches git; the assertions are the clock's sentence and the
   outcome.
4. `AgentStepRunnerRunAsyncPlanTests.RunAsync_PlanCommitCannotBeWritten_StillSucceeds` (8). The stand-in
   `CommitsThatCannotWrite` refuses and `Succeeded` follows from the reply, so no assertion reads git.
   `AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewCommitCannotBeWritten_Fails` runs the same stand-in over
   `SeededRepository` with 0 launches.
5. `RunCoordinatorWordsAsyncTests.WordsAsync_WorkingCopyGone_ReturnsEmpty` (6). The coordinator returns
   `[]` early when the folder does not exist, so no git program runs in the body or in the code
   under test; the 6 launches are the fixture's.
6. `PersonStepRunnerTests.AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` (14). It asserts the
   refusal sentence and the file on disk, and the guard is a stand-in or absent.

### Weak assertions on whole-step tests (owner #704)

7. `AgentStepRunnerRunAsyncEditTests.RunAsync_EditCommitCannotBeWritten_StillSucceeds` (8). `Succeeded`
   rests on the runner's own `status` seeing the change, and `Commit` null comes from the stand-in
   that throws; no assertion is git's. `AgentStepRunnerRunAsyncPlanTests.RunAsync_PlanCommitCannotBeWritten_StillSucceeds`
   (entry 4) is the same test without even that.
8. `AgentStepRunnerRunAsyncEditTests.RunAsync_WordsFileCannotBeWritten_SaysSoAndStillSucceeds` (15). The
   only git-sourced assertion is that `result.Commit` is not null; the sentence and `Succeeded` are not
   git's.
9. `AgentStepRunnerRunAsyncCommitTests.RunAsync_ACheckThatGoesRound_RecordCarriesNoSentence` (17). It
   reads the record page at `HEAD` and has two negative assertions only, with the result discarded, so
   an empty page passes it.
10. `AgentStepRunnerRunAsyncSecondReviewerTests.RunReviewAsync_BothReviewersRunning_WritesNothingUntilItsDraftIsSealed`.
    The check that the words file is in the sealed commit, `Commits.FileAsync(...).ShouldNotBeNull()`,
    cannot fail, because `StepCommits.FileAsync` answers an empty string, never null, for a path that
    is not there. The only real read of the committed content is the record page two lines later. The
    two `AnythingChangedAsync` checks (here, and in
    `RunAsync_SecondReviewer_RunsWithoutItsPartnersWordsFileAndPutsItBack`) leave `.kncode/runs` out
    of their `status`, where the words files and record pages live, so a clean answer cannot show that
    nothing was written there. Its allowance reason is entry 22.
11. `AgentStepRunnerRunAsyncSessionTests.RunAsync_NoSessionId_OmitsSessionTrailer` asserts only that a
    key is absent, with no `Succeeded` check, so a commit with no trailers passes it; and
    `AgentStepRunnerRunAsyncPlanTests.RunAsync_PlanStepWritesFiles_LeavesThemUncommitted` asserts only
    that `status` shows something uncommitted, not which file or what `HEAD` holds.
12. `AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewWordsFileCannotBeWritten_FailsAndCommitsAsFailed`
    (20 launches). Its `rev-parse` and `diff` feed `CutFrom` and the prompt's diff; no assertion
    reads either, so those launches buy nothing.
13. `AgentStepRunnerRunAsyncResolveTests.RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit`,
    `RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge` and `RunAsync_Resolve_HandsTheAgentTheConflictedFiles`
    each run the reads of the two sides' history (`rev-list --left-right --count`, `log`), and none of
    the three asserts what they gave. The reason in each row says it does (entries 23 to 25).

### A test that proves less than its name or comment says (owner #704)

14. `PersonStepRunnerTests.AnswerAsync_DropAfterAReviewsCommitApart_PutsTheReviewsOwnVersionBack`. Its
    comment says a drop restores from the commit apart's parent, the review's own commit.
    `LockedFilesGuard.RestoreAllowedAsync` restores the *allowed version* (the base's, or the Allow's),
    and here the base and the review's own commit both hold `rules`, so either reading passes. The
    closing `rev-parse apart^1` asserts the test's own arrangement, not anything the guard did.
15. `ConflictJudgeTests.RunAsync_AHeldFileWhoseModeAloneChanged_SaysSoInsteadOfAnEmptyChange` never
    changes a mode: the file is as committed, so the judge sees an equal blob id and writes the
    mode-only sentence. The name's claim rests on identical blob ids alone.
16. `StepCommitsTests` facts `FileAsync_NotARepository_ReturnsEmpty`, `HeadAsync_NotARepository_Throws` and
    `WriteAsync_NotARepository_Throws` (7 launches each). Each builds a real repository through
    `NewRepositoryAsync()` (6 launches) that it holds and never uses, then acts on a plain folder: 18
    launches for nothing the facts read.

### Outside the 83, no git answer asserted or no fit stated (owner #704)

17. `WorkspaceProviderTests.ReleaseAsync_LockNotHeld_ThrowsAndLeavesTheFolder`,
    `SweepAsync_LockNotHeld_LeavesEveryFolder`,
    `SweepAsync_OneFolderCannotBeRemoved_StillRemovesTheOthers`,
    `SweepAsync_OwnedPathDiffersInCaseAndTrailingSeparator_KeepsTheFolder` and
    `SweepAsync_RunsFolderEmpty_DoesNothing` state no fit. The two lock tests assert only a thrown
    `WorkspaceException` and a folder on disk (their `rev-parse` is arrangement), and the
    case-and-separator test asserts only `Directory.Exists`. `SweepAsync_FolderWithNoGitFile_DeletesIt` and
    `SweepAsync_FolderNamedOnlyByADamagedRow_KeepsIt` also assert disk only, though their names give the
    fit.
18. `PersonalFileExclusionTests`: `EnsureAsync_ACheckout_AddsTheLineOnce`, `EnsureAsync_AlreadyPresent_ChangesNothing`
    and `EnsureAsync_TheToolsOwnClone_AddsTheLine` read the exclude file at a fixed `.git/info/exclude`
    path, and `EnsureAsync_ExcludeFileCannotBeWritten_LogsAndDoesNotThrow` asserts a logged warning;
    none asks git where the file is. Only `EnsureAsync_AWorktree_AddsTheLineToTheWorktreesOwnExclude`
    reads git (`rev-parse --git-path`).
19. The 26 contract facts that `StepCommitsTests` runs from `StepCommitsContract` (every row tagged
    `Contract` in *Every remaining real-git test*) state their fit only through the fact's name.
    Owner #704, in one entry rather than 26.
20. **Setup verbs in a body.** The 19 tests in the table in *Setup verbs in a body* arrange real git
    with `add`, `commit`, `checkout`, `merge`, `init`, `worktree` or `remote` before their act, and
    `WorkspaceProviderTests.TempWorkspace.NewAsync` (13 call sites) builds a clone by hand inside a test
    file. They are reported, not fixed.

### Allowance reasons (owner #778)

21. `AgentStepRunnerRunAsyncFixTests.RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag`: the reason ("runs
    the fix against real git to assert a flag-looking line raises no review-loop flag") names no
    git answer the body asserts (entry 1).
22. `AgentStepRunnerRunAsyncSecondReviewerTests.RunReviewAsync_BothReviewersRunning_WritesNothingUntilItsDraftIsSealed`:
    the reason's "then its words file in the commit" is not asserted (entry 10).
23. `AgentStepRunnerRunAsyncResolveTests.RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit`: "and the
    Resolve prompt reads the two sides' history" is not asserted (entry 13).
24. `AgentStepRunnerRunAsyncResolveTests.RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge`: the same words, not
    asserted.
25. `AgentStepRunnerRunAsyncResolveTests.RunAsync_Resolve_HandsTheAgentTheConflictedFiles`: the same words, not
    asserted.
26. `PersonStepRunnerTests.AnswerAsync_ACauseStopsTheAnswer_RefusesAndLeavesTheRunWaiting`: the reason says "the
    tree it left unchanged"; the body reads the commit count (`rev-list --count`) in two of its three
    cases and git's own refusals, and reads "left waiting" on disk.
27. Allowances above the count, which let a test grow unseen: `AgentStepRunnerRunAsyncReviewTests.RunAsync_ReviewChangesALockedFile_HoldsItInTheCommitApartAndPushes`
    (52 against 50), `AgentStepRunnerRunAsyncReviewTests.CommitRoundApartAsync_FilesLeftByTheRound_CommitsAndPushesThemApartOnce`
    (39 against 37) and `AgentStepRunnerRunAsyncCheckTests.RunAsync_CheckChangesTheLockedList_CommitsItApartAndHoldsIt`
    (51 against 49).
