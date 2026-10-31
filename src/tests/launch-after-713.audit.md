# `AgentStepRunnerRunAsyncResolveTests` and `BaseMergeTests` after #713

Measured on 2026-10-30 with `count-git-launches.ps1`, filtered to the two classes. The class rows
are in `launch-after-713.csv`, the per-test rows in `launch-after-713.by-test.csv`, and the same
counter's before run is in `launch-before-713.csv` and `launch-before-713.by-test.csv`. The
counter stamps HEAD when it writes, so all four files carry `89c702da`, which is based on
`90ddf50`; the before numbers measure the two test files as they stood at `90ddf50`, whose old
bodies the rows' `config`, `init`, `clone` and `worktree` verbs still name, restored into the
working tree for that run while HEAD stayed at the change. Both runs used git 2.43.0.windows.1.
The before run was quiet (7.8% CPU); the after run was quiet (3.2% CPU).

**20 cases passed in both runs. 776 launches before, 230 after (Resolve 441 → 145, BaseMerge
335 → 85), in 48.6 s → 21.5 s on the counter's own clock.** The twelve real tests' own floor is
**230**, and the four shapes' once-per-process builds are **83** more, reported apart below, for
**313** counting the builds. The card's aim was around 700 and its stretch 650; both are beaten by
a wide margin, and the arithmetic the card warned about is why: the four moves alone take 776 to
713, so 230 says the shapes worked, not the moves.

The card's 808 (473 + 335) is the 2026-10-27 figure. Re-counted at the starting commit, Resolve is
441, not 473: the shared test setup changed since (#738, #746) as the card's note said it might.
BaseMerge is 335, as recorded.

## What changed

- **Four Resolve tests moved to `SeededRepository`**: `RunAsync_LandFixAfterACheck_...`,
  `RunAsync_ResolveAgentThrows_...`, `RunAsync_ResolveRunsOutOfTimeAfterTheAgent_...` and
  `RunAsync_ResolveAfterAReviewWritesAFlagLine_...`. They were 29, 8, 9 and 17 launches; all four
  now start no git program. Only the first had an allowance row, deleted by hand.
- **A prepared origin with named shapes**, `Support/Files/PreparedOriginRepository.cs`. The twelve
  real tests now start from a copy of a shape instead of building a repository, a branch and a base
  move in the body. `CommitAsync` and `AdvanceBaseAsync` are gone from both test files, as are the
  two unread closing `merge.AbortAsync` calls and the `status --porcelain` read.
- The shapes and their callers are listed in the table below.

## The start, built once per process

The reported builds of the recorded run:

```
PreparedOriginRepository Base built once per process (#1), HEAD ca5adb9.
PreparedOriginRepository BaseChangedDifferentFiles built once per process (#2), HEAD e252183.
PreparedOriginRepository BaseChangedTheSameLine built once per process (#3), HEAD df77cf8.
PreparedOriginRepository BaseChangedTheSameLineAndAddedAFile built once per process (#4), HEAD 5ac3f38.
```

Each build is a bare origin, a plain clone of it as the working copy on the run branch, one commit
of the run's own (`Change #31`), and the base's own commits pushed to the origin but not fetched —
so the test's own `fetch` is what brings real objects. No shape holds an open merge.

| Build | Launches | What it runs |
|---|---:|---|
| Base | 15 | `init --bare`, `clone`, `config` twice, `add`, `commit`, `push`, `rev-parse`, and the seven programs git starts under the clone and push |
| BaseChangedDifferentFiles | 22 | a copy of the base: `clone`, `remote set-url`, `config` twice, `checkout -b`, `add`, `commit`, then the base move (`clone`, `config` twice, `add`, `commit`, `push`) and `rev-parse`, with git's own eight |
| BaseChangedTheSameLine | 22 | as above, with `README.md` on both sides |
| BaseChangedTheSameLineAndAddedAFile | 24 | as above, and a second base commit adding `their-file.txt` |
| **Four builds, once per process** | **83** | counted in the class totals, kept out of every test's row |

**Why the builds are not in a test's row.** The counting wrapper charges a program to whichever
test is running (`LaunchCountingProcessRunner`), so a build of 15 to 24 launches would land on an
arbitrary test and could push it over its allowance by accident of test order. The fixture builds
through `RealGitRunnerBuilder.BuildUncounted()`, so the build programs are reported as
**unattributed**: the recorded run shows 85 unattributed launches, which is these 83 plus the
toolchain's two `git --version` probes. `-Check` therefore judges each test on its own subject, and
the builds are counted here instead. The fixture's remarks say the same.

**Why a clone per test is not charged.** The copy is a recursive file copy (`TemplateRepository.Copy`)
and starts no git program; only the remote line in `work/.git/config` is rewritten, which is a file
write. A `worktree add` per test would have cost a launch and a worktree's `.git` file names an
absolute path in a shared clone, which the copy would break. The remote is written as
`<copy>/origin.git` in git's own form (forward slashes), so every copy points at its own origin.

## The 20 cases

`Launches` is the recorded after run (the test's own subject); `before` is the same counter before
this change. `Floor` is the measured floor, the counted number; the allowance file records it where
a row remains. Verbs are the after run's, git's trace; a program git starts for itself is named
separately.

### Resolve: 145 launches

| # | Test | Level | The git answer it reads | before → after | Floor | Verbs | Verdict |
|---|---|---|---|---:|---:|---|---|
| 1 | `RunAsync_Resolve_HandsTheAgentTheConflictedFiles` | real, shape A | the merge commit has two parents; the list the merge found reaches the prompt | 67 → 28 | 28 | merge, fetch, rev-list, rev-parse; the step's add, commit, interpret-trailers and diff/status change check; push (not the subject); git's stash, upload-pack, pack-objects, unpack-objects, and the push's receive-pack, for-each-ref, gc | wiring — none |
| 2 | `RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge` | real, shape A | no `MERGE_HEAD`; the commit has one parent | 71 → 32 | 32 | merge ×2 (start, abort), fetch, rev-list, rev-parse; the step's add, commit, interpret-trailers and diff/status change check; push; git's own as in #1 | wiring — none |
| 3 | `RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent` | real, shape B | the clean-merge commit has two parents; no agent ran | 62 → 24 | 24 | merge, fetch, rev-list, rev-parse; the step's add, commit, interpret-trailers and one diff change check (no status); push; git's own as in #1 | wiring — none |
| 4 | `RunAsync_LandFixAfterACheck_RunsAsAFixWithoutOpeningTheBaseMerge` | seeded | none: result, Fix-after-Check prompt, `merge.Starts` is 0 | 29 → 0 | 0 | — | wiring — none |
| 5 | `RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit` | real, shape A | no `MERGE_HEAD`; the commit has one parent | 71 → 32 | 32 | merge ×2 (start, abort), fetch, rev-list, rev-parse; the step's add, commit, interpret-trailers and diff/status change check; push; git's own as in #1 | wiring — none |
| 6 | `RunAsync_ResolveWhoseCommitCannotBeWritten_FailsAndClosesTheMerge` | real, shape A | no `MERGE_HEAD` | 55 → 16 | 16 | merge ×2 (start, abort), fetch, rev-list, rev-parse; the step's diff/status change check; git's stash, upload-pack, pack-objects, unpack-objects | wiring — none |
| 7 | `RunAsync_ResolveBaseNowMergesCleanlyButCannotCommit_FailsAndClosesTheMerge` | real, shape B | no `MERGE_HEAD` | 52 → 13 | 13 | merge ×2 (start, abort), fetch, rev-list, rev-parse; the step's diff change check; git's own as in #6 | wiring — none |
| 8 | `RunAsync_ResolveAgentThrows_ClosesTheMergeAndRethrows` | seeded | none: `IBaseMerge.CloseAnyAsync` is called once | 8 → 0 | 0 | — | rule — reported to #658's gate, test kept |
| 9 | `RunAsync_ResolveRunsOutOfTimeAfterTheAgent_ClosesTheMerge` | seeded | none: the close follows the time limit | 9 → 0 | 0 | — | rule — reported to #658's gate, test kept |
| 10 | `RunAsync_ResolveAfterAReviewWritesAFlagLine_RaisesNoFlag` | seeded | none: a Resolve's reply is not read for a flag | 17 → 0 | 0 | — | rule — reported to #658's gate, test kept |

### BaseMerge: 85 launches

| # | Test (cases) | Level | The git answer it reads | before → after | Floor | Verbs | Verdict |
|---|---|---|---|---:|---:|---|---|
| 11 | `TrialAsync_BaseMovedElsewhere_ReturnsNoConflictAndLeavesHeadUnchanged` | real, shape B | `HEAD` unchanged, no merge open, no conflict | 51 → 12 | 12 | fetch, merge, merge --abort, rev-parse; git's own diff, rev-list, stash, upload-pack, pack-objects, unpack-objects | wiring — none |
| 12 | `TrialAsync_BaseChangedTheSameLine_NamesTheFileAndLeavesNoMergeOpen` | real, shape A | the conflicted-file list, `HEAD` unchanged, no merge open | 52 → 13 | 13 | as above | wiring — none |
| 13 | `StartAsync_BaseChangedTheSameLine_LeavesTheMarkersInTheFile` | real, shape A | the markers in the file, a merge open | 51 → 11 | 11 | fetch, merge, rev-parse; git's own diff, rev-list, stash, upload-pack, pack-objects, unpack-objects | wiring — none |
| 14 | `StartAsync_MergeLeftOpen_ClosesItFirst` | real, shape A | the file holds fresh markers, not the hand-resolved text | 60 → 20 | 20 | fetch ×2, merge ×3 (start, abort, start), rev-parse; `add` (the test stages its hand resolution); git's own | wiring — none |
| 15 | `AbortAsync_AbortRefused_ForgetsTheMerge` | real, shape B | no merge open after a refused abort | 53 → 14 | 14 | fetch, merge ×3, read-tree, rev-parse; git's own | duplicate — its one check is made again by #16, which also reads the files; reported to #658's gate, test kept |
| 16 | `AbortAsync_AbortRefusedWithMarkersLeft_PutsTheFilesBackAsHeadHasThem` | real, shape C | the files as `HEAD` has them; no merge open (`status --porcelain` dropped, below) | 68 → 15 | 15 | fetch, merge ×3, read-tree, rev-parse; git's own | wiring — none |
| 17 | `TrialAsync_NetworkTimeoutSet_FetchesWithIt` | no git | none: the fetch is given the network time limit | 0 → 0 | 0 | — | rule — the timeout is decided in one place; reported to #658's gate, test kept |
| 18 | `MarkersIn_FileContent_NamesOnlyAConflictMarker` (3 cases) | no git | none: a temp file's lines | 0 → 0 | 0 | — | rule — a pure function over a file; reported to #658's gate, test kept |

Every remaining verb is one the assertion names or one the part under test runs to reach it:
`fetch`, `merge` (and `--abort`/`--quit`), `read-tree`, `rev-parse` on `MERGE_HEAD`/`HEAD` and
`rev-list --parents` are the merge and its close; `add`, `commit` and `interpret-trailers` are the
Resolve step's own commit; the `add` in #14 is the test staging the hand-resolved text it is about;
`status` and `diff` are the step runner's own change check, which is how it decides the step
changed anything. `push`, and the `receive-pack`, `for-each-ref`, `gc` and pack programs under it,
are **not** the subject: no test in these two classes reads the push, which
`AgentStepRunnerRunAsyncCommitTests` owns. It is left in place because the aim was beaten by so far
that the lever was not needed; `CommitsThatRecordPushes` is the change if it is ever wanted.
`stash` is git's own, started by `merge --no-commit`; `upload-pack`, `pack-objects` and
`unpack-objects` are the far end of `fetch`/`push`; `diff` and `rev-list` also appear under git's
own merge and fetch.

**The dropped `status --porcelain` read.** `AbortAsync_AbortRefusedWithMarkersLeft` used to read a
clean `status --porcelain` after the abort, and does not now. That read is not the subject: the
test already reads `README.md`'s bytes and checks that `their-file.txt` is gone, which is the
fallback it is about. A fallback that only ran `merge --quit` would leave the markers in the README
and the base's file on disk, so the surviving reads fail it; the clean status was a second way to
see the same answer, not the answer.

No test body runs `init`, `config`, `clone`, or a verb its assertion does not name. The only verbs
in a body are `rev-list --parents` (#1, #2, #3, #5), `rev-parse -q --verify MERGE_HEAD` (#2, #5,
#6, #7, #11, #12, #13, #14, #15, #16), and `add` (#14).

## Floors and the allowance file

| Figure | Launches |
|---|---:|
| The twelve real tests' subjects (measured floor) | 230 |
| The four shapes, once per process | 83 |
| The four moved tests | 0 |
| The two no-git tests | 0 |
| **Counted class total, with the builds** | **313** |
| Attributed total in `launch-after-713.csv` | 230 |

The card's per-test table seeded the allowance file with a floor of **20 for each of the six real
Resolve tests** and **16 for each of the six real BaseMerge tests**, **216 together**. The twelve
now need **230** — **313** with the 83 once-per-process builds — and five sit above their seeded
floor:

| Test | Seeded floor | Counted | Why |
|---|---|---:|---|
| `RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit` | 20 | 32 | the Resolve step's own add, commit, interpret-trailers and diff/status change check, plus the push |
| `RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge` | 20 | 32 | as above |
| `RunAsync_Resolve_HandsTheAgentTheConflictedFiles` | 20 | 28 | as above |
| `RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent` | 20 | 24 | as above, with one change-check `diff` and no `status` |
| `StartAsync_MergeLeftOpen_ClosesItFirst` | 16 | 20 | its case is the second start, so it fetches twice and starts the merge three times (start, abort, start) |

The other seven sit below their seeded floor — the two Resolve tests at 16 and 13, and five
BaseMerge tests at 15, 14, 13, 12 and 11 — so the twelve total 230 against the seeded 216, 14 more.

`src/tests/test-launch-exceptions.csv` was updated as the card asks: the moved test's row
(`RunAsync_LandFixAfterACheck_...`, 61) was deleted by hand; `-Check -Update` lowered the other
twelve Resolve/BaseMerge rows to the counted numbers; and the eight rows that fell to 20 or fewer
were then deleted, because the 20-launch default covers them (`RunAsync_ResolveWhoseCommitCannotBeWritten_...`
16, `...ResolveBaseNowMergesCleanlyButCannotCommit_...` 13, and all six BaseMerge rows at 20, 15,
14, 13, 12 and 11). Four Resolve rows remain, at 32, 32, 28 and 24. `-Update` only lowers a floor
and never raises one, so their seeded 20 was replaced by hand with the counted number; the file's
floor and the table's Floor now agree.

A later `-Check` with no file written said **"Every counted test is within its allowance"**, named
no below-floor row, and printed the same 230 launches, so the allowance file and the recorded run
agree in a second process.

The remaining eight tests at or under the 20-launch default have no row, so the default is their
allowance and the counted number in the table is their floor. The builds are the only launches
outside the twelve, and they are counted above rather than in a row.

## Isolation

Every test works in its own `kn-copy-` folder and every shape is read-only after it is built. The
two classes passed twice in a row (the recorded run and the `-Check` run, and the run before them),
then beside `Runs.BranchRecord`: one process, **93 cases, 0 failed**, with both fixtures built in it
(`TemplateRepository`'s five shapes and this one's four).

**A push reaches its own copy's origin and nothing else.** The kept counted run's traces show every
push a test made going to a distinct `kn-copy-*` origin of its own (four Resolve tests push, into
four different origins), and no test's push reaching a template origin. Only the fixture's own
builds push into a template origin, before any test runs, and those are unattributed by design. A
copy whose remote still held the template's path would have failed the second push of the same
branch name with a non-fast-forward, and would have written into a repository shared across tests;
neither happened.

The runs left no `kn-copy-*` folder and no `kn-template-*` folder holding an `origin.git` behind:
the copies are disposed with the test and the templates at process exit through the shared folder
list `TemplateRepository.KeepUntilProcessEnds` keeps.

## Planted bugs

Each was made in production code, run against the test that should catch it, and put back byte for
byte.

| Bug | Where | Red |
|---|---|---|
| the merge is left open after a failure | `ResolveStep.CloseUnlessResolvedAsync` never closes (`ResolveStep.cs:141-147`) | 6 Resolve tests: `RunAsync_ResolveAgentFails_ClosesTheMergeBeforeItsCommit`, `RunAsync_ResolveLeavesAMarker_FailsAndUndoesTheMerge`, `RunAsync_ResolveWhoseCommitCannotBeWritten_FailsAndClosesTheMerge`, `RunAsync_ResolveBaseNowMergesCleanlyButCannotCommit_FailsAndClosesTheMerge`, `RunAsync_ResolveAgentThrows_ClosesTheMergeAndRethrows`, `RunAsync_ResolveRunsOutOfTimeAfterTheAgent_ClosesTheMerge` |
| the conflicted files are not handed to the agent | `ResolveStep.RunAsync` passes `[]` to `runOrdinary` (`ResolveStep.cs:108`) | `RunAsync_Resolve_HandsTheAgentTheConflictedFiles`, on the prompt's `should contain` |
| a base that now merges cleanly still runs the agent | the clean branch is skipped (`ResolveStep.cs:54-62`) | `RunAsync_ResolveBaseNowMergesCleanly_CommitsWithoutTheAgent`, and `RunAsync_ResolveBaseNowMergesCleanlyButCannotCommit_FailsAndClosesTheMerge` |
| the trial leaves its merge open | `BaseMerge.TrialAsync` skips its closing `merge --abort` (`BaseMerge.cs:99`) | both Trial tests, `TrialAsync_BaseMovedElsewhere_...` and `TrialAsync_BaseChangedTheSameLine_...` |

After the last revert the two classes and the integration `TestRulesTests` ran green in one process:
33 cases, 0 failed. The final diff has no change to `ResolveStep.cs` or `BaseMerge.cs`.

## Findings

- **The aim was in the wrong place.** The card's note was right: 808 → about 713 is what the four
  moves give, so "around 700" could not show whether the shapes worked. 776 → 230 (313 with the
  builds) is what they did.
- **`#15` repeats `#16`'s deciding check.** The card bars deleting or merging a test, so it stays
  and goes to #658's gate.
- **The three seeded Resolve rules and the two no-git BaseMerge tests now start nothing real.**
  They are cheap at 0 launches, but by `CONTRIBUTING.md` each proves one decision that a unit test
  could prove; they are named as `rule` above for #658's gate rather than moved here.
- **The Resolve step's push is still real** in four Resolve tests. Marked not the subject; the
  stand-in that would take it off already exists.
