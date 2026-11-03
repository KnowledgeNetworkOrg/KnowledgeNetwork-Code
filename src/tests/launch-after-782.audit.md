# The level audit for #782

Measured on 2026-11-02 with `count-git-launches.ps1`, in one run filtered to the five classes this
card touches: `AgentStepRunnerRunAsyncAgentTests`, `StepCommitsTests`,
`RunCoordinatorStartAsyncCompactionTests`, `ConflictJudgeTests` and
`RunCoordinatorStartAsyncProfileTests`. The class rows are in `launch-after-782.csv` and the
per-test rows in `launch-after-782.by-test.csv`. Both files record `# commit: 9873d75b`, the plan
commit: the count ran on the working tree before this change was committed, so it is not a count
taken at the change commit. The run was quiet (5.2% CPU), took 26.9 s, and passed all 128 cases. It
was also the `-Check` run: it printed **"Every counted test is within its allowance"** and the 46
exception rows the file held at the time of the run were not run under the filter.

From here the counter runs with the filter and nothing else, writing no file:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 -Filter "FullyQualifiedName~Runs.StepRunning.AgentStepRunnerRunAsyncAgentTests"
```

`-Csv` and `-PerTest` created the recorded pair and are not used again; if a file is wanted, it goes
outside the repository, never under `src/tests`.

The before figures are the card's own, which were taken from `test-launch-exceptions.csv` and the
2026-11-01 tree. No before count was taken in this change, so rows 1 to 3 keep the card's measured
figures and rows 7 and 8's before figures are derived from the code, as those rows and the note
below say.

## One row per test touched

`Level` is where the test ran before this change and where it runs now. `Launch` is the counted
git launches, the before figure from the card and the after figure from the recorded run.

| # | Test | Level | The git artifact asserted | Launch | Verdict |
|---|---|---|---|---:|---|
| 1 | `AgentStepRunnerRunAsyncAgentTests.RunAsync_StepCompactAt_ReachesTheRequest` | real git (`TempRepository`, `NeedsGitFactTheory`) → seeded store (`SeededRepository`, `Theory`) | **none**: the request's `CompactAt` | 45 → **0** | moved; all 3 rows kept |
| 2 | `AgentStepRunnerRunAsyncAgentTests.RunAsync_RunAndStepChooseAnAgent_SendsTheChosenOneThePrompt` | real git → seeded store | **none**: which stand-in agent was handed the prompt | 45 → **0** | moved; all 3 rows kept |
| 3 | `AgentStepRunnerRunAsyncAgentTests.RunAsync_StepChoice_ReachesTheRequestAndTheRecord` | real git → seeded store | **none**: the request's model and effort, and `result.RanWith` | 75 → **0** | moved; all 5 rows kept |
| 4 | `RunCoordinatorStartAsyncCompactionTests.StartAsync_PointOutsideTheRange_IsRefusedBeforeARunIsStored` | coordinator over a fresh store, no git | none | 0 → **0** | 5 rows → 3, one per role |
| 5 | `RunCoordinatorStartAsyncProfileTests.StartAsync_ATeamProfileWithAnOverride_StoresTheProfileAndEachSource` | coordinator over a fresh store, no git | none | 0 → **0** | kept whole |
| 6 | `ConflictJudgeTests.RunAsync_ABlockRun_HandsTheJudgeTheReturnsToTheTestsInBothFiles` | judge over a fresh store, no git | none | 0 → **0** | kept; comment restyled |
| 7 | `StepCommitsTests.CommitChangeAsync_AMergeResolvedDifferentlyFromBothParents_ShowsOnlyTheResolution` | real git, now from `MergeLeftTheReadmeInConflict` | the merge commit's combined diff, where the resolution differs from both parents | 9 → **4** (before figure derived) | moved onto the shared shape |
| 8 | `StepCommitsTests.MergeSideChangesAsync_AMergeResolvedByTakingTheRunSide_ShowsTheBaseSideItDropped` | real git, now from `MergeLeftTheReadmeInConflict` | each side's diff of the conflicted path | 11 → **6** (before figure derived) | moved onto the shared shape |
| 9 | `StepCommitsTests.MergeHistoryAsync_AMergeOpenOnAConflict_ReadsHeadAndMergeHeadAsTheRunAndBaseSides` | real git, its own setup | the commits each side contributed, read by git | 11 → **11** | kept as it is |

Rows 1 to 3 are 15 launches a case before, 0 after, and the 11 cases still run. Their rows named a
record commit none of them read: the bodies assert a request field, which agent was handed the
prompt, and `result.RanWith`. `result.RanWith` is the step's own record of what it ran with, kept
on the result rather than in a commit, so `RunAsync_StepChoice_ReachesTheRequestAndTheRecord` keeps
its name: its "record" is that value, and it is one of the two things its rows assert.
`AgentStepRunnerRunAsyncSessionTests.RunAsync_AgentCannotStart_StillRecordsProgram` reads the same
field on the seeded store.

Rows 7 and 8's before figures are the after row plus the five arranging verbs the shape took over
(two `checkout`s, two `commit`s and one `merge`); each is one program in the counted verbs. The
card estimated 12 to 16 for each, which counted them differently. Neither reaches the 20-launch
default either way, so neither needs a row.

## The allowance file

`src/tests/test-launch-exceptions.csv` lost its three rows for rows 1 to 3 (75, 45 and 45): each
test now starts no git at all, and `-Update` never deletes a row, so they were deleted by hand.
No other class this card touches had a row, so no other row's reason was at stake; each of the
three deleted rows said its test asserted a "record commit", which none of the bodies did.

## The shared merge shape

`TemplateRepository.Shape.MergeLeftTheReadmeInConflict` prepares `README.md` as `base` on the
branch named `side` and as `run` on `main`, then merges `side` with `--no-commit --no-ff` and
leaves it open. The "the two branches were expected to conflict" guard moved into that build, so a
shape that stopped conflicting fails every test that starts from it instead of passing quietly.
The build runs uncounted like every other shape, so its programs are reported as unattributed
(37 in the recorded run: the shapes built here and the `git --version` probes), not charged to a
test.

`MergeHistoryAsync_AMergeOpenOnAConflict_...` keeps its own setup: its two commits on the side
branch are the history its assertion counts, and it is not a conflict of one file resolved two
ways.

## What was kept, and why

- **The compaction theory keeps three rows, one per role.** `HarnessOptions.IsUsablePoint` decides
  the range and `ToolSettingsTests.WhyRefused_CompactionPointOutOfRange_Refuses` holds the 50,000
  and 1,000,001 refusals; `-1` survives in the writer row because no unit test refuses it. The two
  dropped rows repeated a role and a bound already covered.
- **`StartAsync_ATeamProfileWithAnOverride_StoresTheProfileAndEachSource` keeps both label
  assertions.** `RunValuesTests.Role/Level/Limit_EachSourceThatSetsIt_WinsInOrder` decides which
  source wins for a value built by hand; only this test shows the coordinator storing both labels
  on the run it wrote, beside the profile's name, repository and commit. Its slots are the routing
  it exists to prove, and no cheaper test has them.
- **`RunAsync_ABlockRun_HandsTheJudgeTheReturnsToTheTestsInBothFiles` keeps its three assertions.**
  The counting is `FindingsLedger`'s and `BlockReturns`' and is decided in their unit tests; this
  proves the judge asks them at a moment outside a round and writes the answers into both its
  files, which is the style the sibling `RunAsync_ARound_...` already uses.
- **`AgentStepRunnerRunAsyncAskedAgainTests.RunAsync_ReviewAskedAgain_SendsTheSamePointOnBothLaunches`
  stays.** It is the only test proving both launches carry the same point; it starts no git and
  was not merged into anything.

## The counted classes

| Class | Cases | Launches | Per case |
|---|---:|---:|---:|
| `StepCommitsTests` | 48 | 336 | 7.00 |
| `ConflictJudgeTests` | 61 | 21 | 0.34 |
| `RunCoordinatorStartAsyncCompactionTests` | 5 | 0 | 0.00 |
| `RunCoordinatorStartAsyncProfileTests` | 3 | 0 | 0.00 |
| `AgentStepRunnerRunAsyncAgentTests` | 11 | 0 | 0.00 |
| **TOTAL** | **128** | **357** | **2.79** |

No test in these classes is over the 20-launch default, so none needs an exception row.
