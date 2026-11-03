# Origin tests after #794

Measured on 2026-11-02 with `count-git-launches.ps1`, filtered to the four classes
(`LandingStepTests`, `AgentStepRunnerRunAsyncCommitTests`, `AgentStepRunnerRunAsyncLockedFilesTests`,
`WorkspaceProviderTests`), git 2.43.0.windows.1. All three runs were quiet:

| Run | Tree | Files | CPU |
|---|---|---|---:|
| before | the untouched `d619fe52` | `launch-before-704o.csv`, `.by-test.csv` | 5.0% |
| `receive.autogc` alone | `d619fe52` with only this card's `GitSettingsOff.cs` | `launch-after-704o.autogc.csv`, `.by-test.csv` | 1.6% |
| after | the run branch at `54dc9c9d` | `launch-after-704o.csv`, `.by-test.csv` | 1.4% |

The run's own Check had written an after count with `-NotQuiet` at about 29% CPU. It was measured
again quietly by hand and the two files replaced; the launch counts are the same, only the seconds
and the stamp changed.

**37 cases passed in every run. The ten tests: 542 launches before, 516 with `receive.autogc` alone,
183 after.** The card's aim was about 200. The four classes go 784 → 425 launches and 36.1 s → 24.7 s
on the counter's clock. The once-per-process shape builds are **101** more launches, reported apart
(the counter's "unattributed" line reads 103; 2 of those are present in every run, the before run
included, and are not the shapes'), for **284 counting the builds**.

By class (the four classes whole, not only the ten tests):

| Class | Tests | Launches before → after | Seconds before → after |
|---|---:|---:|---:|
| `AgentStepRunnerRunAsyncCommitTests` | 7 | 172 → 124 | 7.9 → 5.7 |
| `AgentStepRunnerRunAsyncLockedFilesTests` | 3 | 162 → 70 | 7.5 → 5.4 |
| `LandingStepTests` | 5 | 269 → 73 | 12.3 → 5.3 |
| `WorkspaceProviderTests` | 22 | 181 → 158 | 8.4 → 8.3 |
| **Total** | **37** | **784 → 425** | **36.1 → 24.7** |

`AgentStepRunnerRunAsyncCommitTests` still holds #795's `TwoCheckSteps` (28 launches here), which
that card moves.

## `receive.autogc`

After each push it receives, git's `receive-pack` starts `git gc --auto`, and `gc.auto=0` does not
stop it. The setting that does, `receive.autogc=false`, has to be in the file `GIT_CONFIG_GLOBAL`
names, because the program that receives a local push is not handed the `GIT_CONFIG_*` settings.

| | `gc` launches | `receive-pack` launches | the ten tests |
|---|---:|---:|---:|
| before | 26 | 27 | 542 |
| `receive.autogc` alone | **0** | 27 | 516 |
| after | 0 | 11 | 183 |

Saving: **26 launches, one per successful push**, exactly the card's expectation for these classes.
The trace of `RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest` (after) reads
`push:2 receive-pack:2` and no `gc`.

## Planted bugs

Each was planted in the run branch's tree, the named test run alone, and the file put back with
`git checkout`; `git diff` was empty after each.

| # | Bug | Where | Test that went red |
|---|---|---|---|
| 1 | Landing pushes to the wrong ref (`branch + "-wrong"`) | `LandingStep.cs`, the `PushOrThrowAsync` call | `RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest` |
| 2 | The step commit drops the `Held` trailer (the `held` loop iterates nothing) | `StepTrailers.cs`, `For` | `RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndPushes` |
| 3 | Landing measures from the stored base commit (`from = baseCommit`) | `LandingStep.cs`, before `MeasureAsync` | `RunAsync_BranchCarriesAMergeOfTheBase_MeasuresOnlyThisRunsChange` |
| 4 | The clearing commit leaves out the steps' folder | `LandingStep.cs`, the `cleared` list | `RunAsync_RunHasStepFiles_ClearsThemWithTheRecord` |
| 5 | The leftover `.cloning` folder is not removed (`DeleteDirectory(staging)` commented out) | `WorkspaceProvider.cs` | `CreateAsync_LeftoverFromACutOffClone_ClonesAfresh` |

All five went red as a failing assertion (not a build error).

## Allowance file

`-Check -Update`, filtered to the four classes, lowered the ten rows to the counts above. The seven
tests now at 20 or fewer lost their rows: they fall under the 20-launch default. Three rows stay
(`AStepEnds` 31, `AnEarlierStepsHeldListEdit` 29, `EditChangesALockedFile` 21), each with a reason
that names what its body asserts. `-Update` writes the rows it changes without the quotes around the
reason; the quotes were put back by hand so every row reads the same.

## The ten tests

Levels: *real* runs real git. Verdicts follow `CONTRIBUTING.md`: *wiring* proves our code against
git's real answer.

| # | Test | Level | Start | The git answer it reads | before → after | Floor (card's sense) | Five most-used verbs (after) | Verdict |
|---|---|---|---|---|---:|---:|---|---|
| 1 | `LandingStepTests.RunAsync_BranchCarriesAMergeOfTheBase_MeasuresOnlyThisRunsChange` | real | `TheRunMergedTheBase` | the size text: git's merge-base and numstat | 67 → 19 | 19 | add ×2, for-each-ref ×2, pack-objects ×2, push ×2, receive-pack ×2 | wiring — row deleted |
| 2 | `LandingStepTests.RunAsync_LockedFileDiffersFromAllowed_PublishesNothingAndNamesIt` | real | `TheRunChangedTheLockedFile` | `Detail`; the origin has no branch | 67 → 9 | 9 | ls-tree ×3, merge-base ×3, cat-file ×1, diff ×1, rev-parse ×1 | wiring — row deleted |
| 3 | `LandingStepTests.RunAsync_RunHasStepFiles_ClearsThemWithTheRecord` | real | `TheRunKeptItsRecordAndPlanWords` | the clearing commit's paths; the files gone from disk | 54 → 20 | 20 | add ×2, for-each-ref ×2, pack-objects ×2, push ×2, receive-pack ×2 | wiring — row deleted |
| 4 | `LandingStepTests.RunAsync_RunChangedFiles_PushesAndOpensLinkedPullRequest` | real | `TheRunChangedAFile` | the pushed ref on the origin | 50 → 20 | 20 | add ×2, for-each-ref ×2, pack-objects ×2, push ×2, receive-pack ×2 | wiring — row deleted |
| 5 | `LandingStepTests.RunAsync_PushFails_ReportsItAndPublishesNothing` | real | `TheRunChangedAFile` | the failed push's report | 31 → 5 | 5 | diff ×1, merge-base ×1, push ×1, receive-pack ×1, remote ×1 | wiring — row deleted |
| 6 | `AgentStepRunnerRunAsyncCommitTests.RunAsync_AStepEnds_PushesTheBranch` (2 cases) | real | `BaseOnTheRunBranch` | the pushed ref on the origin | 79 → 31 | 31 | rev-parse ×6, add ×5, commit ×2, diff ×2, for-each-ref ×2 | wiring — row kept at 31 |
| 7 | `AgentStepRunnerRunAsyncLockedFilesTests.RunAsync_AnEarlierStepsHeldListEdit_UnlocksNothingForALaterStep` | real | `TemplateRepository.Listed` | the allowed list's blob; nothing on origin | 69 → 29 | 29 | add ×6, diff ×4, rev-parse ×4, status ×4, cat-file ×3 | wiring — row kept at 29 |
| 8 | `AgentStepRunnerRunAsyncLockedFilesTests.RunAsync_EditChangesALockedFile_HoldsItInTheCommitAndPushes` | real | `ListAndClaudeMarkedOneTwoThree` | the `Held` trailer and the pushed ref | 47 → 21 | 21 | add ×3, rev-parse ×3, diff ×2, status ×2, cat-file ×1 | wiring — row kept at 21 |
| 9 | `AgentStepRunnerRunAsyncLockedFilesTests.RunAsync_EditChangesOnlyFreeFiles_HoldsNothingAndPushes` | real | `ListAndClaudeMarkedOneTwoThree` | no hold, and the pushed ref | 46 → 20 | 20 | add ×3, rev-parse ×3, diff ×2, status ×2, cat-file ×1 | wiring — row deleted |
| 10 | `WorkspaceProviderTests.CreateAsync_LeftoverFromACutOffClone_ClonesAfresh` | real | `BaseOnTheRunBranch`'s `Origin` | folders on disk after a fresh clone | 32 → 9 | 9 | worktree ×2, branch ×1, clone ×1, init ×1, reset ×1 | wiring — row deleted |
| | **Total** | | | | **542 → 183** | | | |

*Floor* here is the card's sense: what the test still starts once its setup is gone, which is
its after count. The allowance file's fourth column is the counter's own floor, which `-Update`
only ever lowers; for the three rows that stay it still reads 20, below each test's count, so
`-Check` reports nothing for them.

Against the card's estimated floors: the three publishing Landing tests at 19–20 (estimate near 20),
`PushFails` 5 (near 8), `LockedFileDiffers` 9 (near 9), the LockedFiles tests 29, 21 and 20
(near 26, 22, 18), the WorkspaceProvider test 9 (near 9) and `AStepEnds` 31 (near 32).

## Isolation

The four classes, with `BaseMergeTests`, `LockedFilesGuardTests` and
`AgentStepRunnerRunAsyncResolveTests` (the other users of `PreparedOriginRepository`), passed twice
in a row: 87 of 87 each time.

## The whole suite

`-Check src/tests/test-launch-exceptions.csv` over the whole integration suite, quiet (2.6% CPU):
1,020 passed, 10 skipped, 0 failed; every counted test is within its allowance. It reported four
tests below their floor by one launch each, all in `AgentStepRunnerRunAsyncResolveTests`: each pushes
once, and `receive.autogc` took that push's `gc` away. Their allowances and floors were lowered with
`-Update` in this pull request (34 → 33, 34 → 33, 30 → 29, 24 → 23).
