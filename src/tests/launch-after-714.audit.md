# `LockedFilesGuardTests` after #714

Measured on 2026-10-31 with `count-git-launches.ps1`, filtered to the class. The class rows are in
`launch-after-714.csv`, the per-test rows in `launch-after-714.by-test.csv`, and the counter's before
run is in `launch-before-714.csv` and `launch-before-714.by-test.csv`. The before run was taken on
the untouched tree; the counter stamps HEAD when it writes, and no commit of this change was made
between the two, so all four files carry `8a1b006d`, based on `f7bcd181`. Both runs used git
2.43.0.windows.1. The before run was quiet (5.4% CPU); the after run was **not quiet** (24.6%), so
its seconds mean little. A third run, the closing `-Check`, was quiet (6.8% CPU) and printed the
same 210 launches.

**30 cases passed in both runs. 962 launches before, 210 after, in 49.9 s → 29.8 s on the
counter's clock.** The thirty tests' own floor is **210**, and the 23 shapes' once-per-process
builds are **325** more, reported apart below, for **535 counting the builds**. The card's aim was
around 750 and its stretch 700; both are beaten, and the note the card asked for holds: the six
origin tests are **557 → 84** and the twenty-four plain tests are **405 → 126**.

The card's 962 is the 2026-10-27 figure; the re-count at the starting commit is the same 962, so
the shared test setup changes since (#743, #746) did not move this class.

## What changed

- **All 30 bodies start from a prepared shape.** `RepositoryWithListAsync`, `RunAtAsync`,
  `HeadAsync`, `ExecutableAsync`, the arranging `CommitAsync` calls and every `rev-parse HEAD` are
  gone from the bodies. `AdvanceBaseAsync`, `fetch`, `merge`, `checkout` and `mv` are gone too.
- **The six `HeldAsync` tests no longer pass `BaseBranch = "main"`.** They took their run from
  `RunAtAsync`, which set it, and they now pass the same `BaseCommit` with no base branch; each
  shape's `HEAD` is that commit, so the `rev-parse HEAD` read is the same value. Each of
  the six starts from a plain repository with no `origin` remote, so the guard's
  `merge-base <rev> origin/main` could only fail and fall back to `BaseCommit`, which is the commit
  the test passes anyway; no assertion reads the branch, and the launch arranged nothing. That is
  where the six `merge-base:1` launches in the before rows went. The path that succeeds still runs
  in the origin tests (#12, #13, #16, #19, #28, #29), whose rows keep `merge-base`. The arm left
  uncovered is "base branch set, `merge-base` fails": it returns the same `BaseCommit` as no branch
  at all, so the guard's answer is the same either way.
- **Fourteen new shapes on `TemplateRepository`** for the twenty-four plain tests: `Listed`, the two
  open-merge shapes, the four step-commit shapes, `Allowed`, `AllowedWithAByteOrderMark`,
  `ChangedAfterAnAllow`, `ModeChangedAlone`, the two non-text shapes and
  `AListThatNamesOnlyAFileAndAStepChangedIt`. Each is copied from the shape it extends, so `Listed`
  is built once and every shape on it copies that build.
- **Seven new shapes on `PreparedOriginRepository`** for the six origin tests: one shared start
  (`ListAndClaudeMarkedOneTwoThree`) and six tails, each of which does its own real `fetch` and
  `merge` inside the build because the guard reads a finished merge. A tail copies the shared start's
  working copy rather than cloning again; only its remote is pointed at the copy's own origin.
- **Both fixtures build through `RealGitRunnerBuilder.BuildUncounted()`**, with small overloads on
  `TempRepository.PrepareAsync` and `Wrap` for the runner. Each test's own copy, and every read a
  body makes, still runs through the counting runner.
- `LockedFilesList.Text` holds the list the guard tests start from, so the two fixtures share one
  copy of it.
- No test was deleted, folded into another or moved; no production file changed.

## The starts, built once per process

The counter reports every program a shape build starts as **unattributed**, because the build runs
without the counting wrapper; it is one measured figure, not one per shape. The recorded run shows
**327 unattributed launches**: the **325** build programs plus the toolchain's two `git --version`
probes.

| Fixture | Shapes built once per process |
|---|---:|
| `TemplateRepository`: its `Base` and the 14 new shapes (its other 4 shapes belong to `StepCommitsTests` and were not built here) | 15 |
| `PreparedOriginRepository`: its `Base` and the 7 new shapes (its other 3 belong to the Resolve and base-merge tests and were not built here) | 8 |
| **Both fixtures** | **23** |

Their **325** launches are one figure, not a per-shape split: the counter reports every program a
build starts as unattributed, without naming the shape that started it.

**Why the builds are not in a test's row.** The counting wrapper charges a program to whichever
test is running (`LaunchCountingProcessRunner`), so a build of a few to about 45 launches would land
on an arbitrary test and could push it over its allowance by accident of test order. The fixtures build
uncounted, so `-Check` judges each test on its own subject, and the builds are counted here instead.
A test's copy is a recursive file copy (`TemplateRepository.Copy`) and starts no git program; only a
remote line in `work/.git/config` is rewritten.

## The 30 cases

`Launches` is the recorded after run; `before` is the counter run on the untouched tree. `Floor` is
the measured floor, the counted number. Verbs are the after run's, from git's own trace; a program
git starts for itself is named under its own verb.

| # | Test | Level | Start | The git answer it reads | before → after | Floor | Verbs | Verdict |
|---|---|---|---|---|---:|---:|---|---|
| 1 | `HeldAsync_LockedFilesChangedAndAdded_HoldsThemAndNotTheRest` | real | `Listed` | the changed and added paths `status` names, and the list at the base | 14 → 4 | 4 | ls-tree, status, cat-file, diff | wiring — slim |
| 2 | `HeldAsync_NoListInTheCommit_HoldsNothing` | real | `Base` | the base has no list, so `status` decides nothing | 10 → 2 | 2 | ls-tree, status | wiring — slim |
| 3 | `HeldAsync_ListItselfChanged_HoldsIt` | real | `Listed` | the working copy's list against the base's | 14 → 4 | 4 | ls-tree, status, cat-file, diff | wiring — slim |
| 4 | `HeldAsync_FileTheCardNames_KeepsIt` | real | `Listed` | the card's own name, read by the list | 14 → 4 | 4 | ls-tree, status, cat-file, diff | wiring — slim |
| 5 | `HeldAsync_BaseMergeBringsLockedFilesInCleanly_HoldsNothing` | real | `MergeBroughtTheLockedFilesInCleanly` | `status` against `HEAD...MERGE_HEAD` | 26 → 4 | 4 | ls-tree, status, cat-file, diff | wiring — slim |
| 6 | `HeldAsync_LockedFileLeftInConflict_HoldsWhatTheAgentWrote` | real | `MergeLeftTheLockedFileInConflict` | the unmerged pair git reports | 23 → 4 | 4 | ls-tree, status, cat-file, diff | wiring — slim |
| 7 | `HeldByAsync_CommitWithHeldTrailers_ReadsEachPath` | real | `Listed` (the body keeps its trailer commit, which is the point) | the trailer block git wrote | 13 → 5 | 5 | add, commit, interpret-trailers, log, rev-parse | wiring — slim |
| 8 | `PutBackAsync_ChangedAndAddedFiles_MatchTheParentAndStageIt` | real | `StepChangedTheLockedFileAndAddedADR014New` | the parent's bytes and the index it staged | 13 → 2 | 2 | restore, diff | wiring — slim |
| 9 | `AllowedVersionAsync_NoAllow_IsTheBasesVersion` | real | `Listed` | the base's blob | 11 → 2 | 2 | ls-tree, cat-file | wiring — slim |
| 10 | `AllowedVersionAsync_AfterAnAllow_IsTheContentAtTheAnswer` | real | `Allowed` | the Allow's blob and revision | 17 → 5 | 5 | ls-tree, cat-file | wiring — slim |
| 11 | `AllowedVersionAsync_AllowedFileWithAByteOrderMark_StaysAllowed` | real | `AllowedWithAByteOrderMark` | the Allow's exact bytes, mark included | 24 → 12 | 12 | ls-tree, cat-file, diff | wiring — slim |
| 12 | `AllowedVersionAsync_NewerBaseChangedElsewhere_KeepsTheAllowedChange` | real | origin `AllowedThenTheBaseChangedAnotherLine` | the three-way merge of the Allow and a newer base | 93 → 15 | 15 | cat-file, hash-object, ls-tree, merge-base, merge-file | wiring — slim |
| 13 | `AllowedVersionAsync_AllowedChangeDoesNotApply_IsTheNewerBaseAndSaysSo` | real | origin `AllowedThenTheBaseChangedTheSameLine` | `merge-file` refusing, so the base wins | 94 → 14 | 14 | cat-file, hash-object, ls-tree, merge-base, merge-file | wiring — slim |
| 14 | `UnallowedAsync_LockedFileChangedByAnyCommit_IsHeld` | real | `StepChangedTheLockedFileAndAFreeFile` | the base-to-`HEAD` diff, by object id | 16 → 5 | 5 | ls-tree, cat-file, diff | wiring — slim |
| 15 | `UnallowedAsync_AllowedFileLeftAsAllowed_IsNotHeldAndChangedAgainIs` | real | `Allowed`, then `ChangedAfterAnAllow` | the allowed blob against `HEAD`, at each phase | 30 → 16 | 16 | ls-tree, cat-file, diff | wiring — slim |
| 16 | `UnallowedAsync_BaseMergeBroughtALockedFileIn_IsNotHeld` | real | origin `TheBaseBroughtALockedFileInCleanly` | the tree the merge brought in | 79 → 5 | 5 | merge-base, ls-tree, cat-file, diff | wiring — slim |
| 17 | `UnallowedAsync_FileNamedByTheCard_IsNotHeld` | real | `AListThatNamesOnlyAFileAndAStepChangedIt` | the card's own name, read by the list | 14 → 3 | 3 | ls-tree, cat-file, diff | wiring — slim |
| 18 | `RestoreAllowedAsync_MixedFiles_WritesOrRemovesThem` | real | `StepChangedTheLockedFileAndAddedADR014` | the base's bytes, and a file it lacks | 16 → 5 | 5 | ls-tree, restore, rm, diff | wiring — slim |
| 19 | `RestoreAllowedAsync_FileAResolveLeftInConflict_KeepsTheBasesChange` | real | origin `ResolvedTheRunsChangeIntoTheBase` | the base as the Resolve last merged it | 83 → 3 | 3 | merge-base, ls-tree, restore | wiring — slim |
| 20 | `RestoreAllowedAsync_AFileThatIsNotUtf8Text_ComesBackByteForByte` | real | `RulesThatAreNotText` (the body keeps its drop commit) | the base's exact bytes, then the diff after the drop | 25 → 12 | 12 | ls-tree, cat-file, diff, restore, add, commit | wiring — slim |
| 21 | `UnallowedAsync_AFileThatDiffersOnlyWhereTextDecodingHidesIt_IsHeld` | real | `RulesThatDifferOnlyWhereTextDecodingHidesIt` | the two object ids, which text would hide | 18 → 5 | 5 | ls-tree, cat-file, diff | wiring — slim |
| 22 | `UnallowedAsync_ABaseGitCannotFind_ThrowsInsteadOfHoldingNothing` | real | `StepChangedTheLockedFile` | git's failure over a base it cannot read | 11 → 1 | 1 | diff | wiring — slim |
| 23 | `AllowedVersionAsync_ABaseGitCannotFind_ThrowsInsteadOfSayingTheFileIsAbsent` | real | `Listed` | git's failure over a base it cannot read | 9 → 1 | 1 | ls-tree | wiring — slim |
| 24 | `AllowedVersionAsync_AFileTheBaseLacks_IsAllowedToBeAbsent` | real | `Listed` | an empty tree listing | 10 → 1 | 1 | ls-tree | wiring — slim |
| 25 | `UnallowedAsync_AChangeToALockedFilesModeAlone_IsHeld` | real | `ModeChangedAlone` | the mode beside the object id | 17 → 5 | 5 | ls-tree, cat-file, diff | wiring — slim |
| 26 | `UnallowedAsync_AnAllowedChangeToTheModeAlone_IsNotHeldAgain` | real | `ModeChangedAlone` | the Allow's mode | 25 → 12 | 12 | ls-tree, cat-file, diff | wiring — slim |
| 27 | `RestoreAllowedAsync_AChangeToTheModeAlone_PutsTheAllowedModeBack` | real | `ModeChangedAlone` | the index's mode | 15 → 3 | 3 | ls-tree, restore, ls-files | wiring — slim |
| 28 | `RestoreAllowedAsync_AMergedAllowedVersionWithTheAllowMode_IsWrittenAndStaged` | real | origin `AllowedWithTheModeAndALaterStep` | a merged blob no commit holds, its mode, and the index | 114 → 32 | 32 | cat-file, hash-object, ls-tree, merge-base, merge-file, update-index, checkout-index, diff, ls-files | wiring — slim |
| 29 | `AllowedVersionAsync_ANewerBaseMadeTheFileExecutable_KeepsTheBasesModeInTheMergedVersion` | real | origin `AllowedThenTheBaseMadeItExecutable` | the merged blob and the base's mode | 94 → 15 | 15 | cat-file, hash-object, ls-tree, merge-base, merge-file | wiring — slim |
| 30 | `UnallowedAsync_AnAllowWhoseCommitIsGone_NoLongerAppliesAndTheFileIsAskedAgain` | real | `StepChangedTheLockedFile` | `cat-file -e` over a commit git has lost | 20 → 9 | 9 | cat-file, ls-tree, diff | wiring — slim |

Every verb left in a body is the guard's own or a read the assertion names. The only body verbs
besides the guard's are #7's `add`, `commit`, `interpret-trailers` and `log`, which write and read
back the commit the test is about, and #20's `add` and `commit`, which record the drop whose effect
the last assertion reads.

## Floors and the allowance file

| Figure | Launches |
|---|---:|
| The thirty tests' subjects (measured floor) | 210 |
| The 23 shapes, once per process | 325 |
| **Counted class total, with the builds** | **535** |
| Attributed total in `launch-after-714.csv` | 210 |

`src/tests/test-launch-exceptions.csv` had a row for each of the 12 tests over 20 (floors 14 to 18).
`-Check -Update` lowered each to the counted number and the rows that fell to 20
or fewer were deleted, because the 20-launch default covers them. **One row remains**, for #28 at an
allowance and floor of **32**; its seeded floor of 18 was replaced by hand with the counted number,
so the file and the table agree. A later `-Check` with no file written said **"Every counted test is
within its allowance"**, named no below-floor row, and printed the same 210 launches.

The other 29 tests are at or under the default, so their counted number in the table is their floor.

## Planted bugs

Each was a temporary edit to `LockedFilesGuard.cs` in the working copy, made, run against the test
that should catch it, and put back byte for byte before anything was staged. No commit of this
change holds a change to that file.

| Bug | Where | Red |
|---|---|---|
| hold the wrong path: `HeldAsync` names a file's bare name | `HeldAsync`'s `Select` (`LockedFilesGuard.cs:153`) | `HeldAsync_LockedFilesChangedAndAdded_HoldsThemAndNotTheRest` — `["CLAUDE.md"]` instead of `["CLAUDE.md", "docs/ADR-014-new.md"]`; the bare name no longer matches `docs/ADR-*.md` |
| lose the executable mode: `UnallowedAsync` compares object ids only | the mode comparison (`LockedFilesGuard.cs:287-288`) | `UnallowedAsync_AChangeToALockedFilesModeAlone_IsHeld` — `[]` instead of `["CLAUDE.md"]` |
| restore the wrong allowed version: `RestoreAllowedAsync` restores from `HEAD` | `--source=` (`LockedFilesGuard.cs:315`) | `RestoreAllowedAsync_MixedFiles_WritesOrRemovesThem` — `"rules, rewritten\n"` instead of `"rules\n"` |

After the last revert the class ran green again (the `-Check` run below), and the three lines are
back to their committed text. No commit of the run holds a change to `LockedFilesGuard.cs`.

## Isolation

Every test works in its own `kn-copy-` folder, and every shape is read-only once built. The class
passed in the recorded after run and again in the `-Check` run after the plants were put back. It
also passed beside its neighbour that shares `TemplateRepository`: one process filtered to
`Runs.BranchRecord`, **78 cases, 0 failed**, with both fixtures built in it (19
`TemplateRepository` shapes, the 15 above plus the 4 `StepCommitsTests` uses, and 8
`PreparedOriginRepository` shapes).

**Every origin copy points at its own origin.** `PointAtItsOwnOrigin` rewrites the copy's remote to
`<copy>/origin.git`, and the shape build leaves the placeholder `__origin__` in the template, so no
test fetches from or pushes to a shared origin. A copy that still named the template's origin would
have written into a repository shared across tests; the two runs above would have failed on it.

The runs left no `kn-copy-*` or `kn-template-*` folder behind: the copies are disposed with the test
and the templates at process exit through `TemplateRepository.KeepUntilProcessEnds`.

## Findings

- **The aim was beaten by a wide margin.** 962 → 210 (535 with the builds) against an aim of about
  750 and a stretch of 700. The six origin tests carry most of it: 557 → 84, because the shared start
  is built once and each tail only arranges what its test reads.
- **The plain tests gained less than the origin ones** (405 → 126). Each is now a copy of a shape
  plus the one to sixteen launches the guard itself runs, so most sit far under the 20 default; what
  is left is the guard reading real git, which is the subject.
- **No test proved a rule a cheaper test already proves, and no two made the same deciding check.**
  Twenty-five and twenty-six name the same mode-change shape, but one asserts the guard holds it and
  the other asserts the Allow clears it; twenty-four reads only an empty tree listing.
- **Two tests sit above their old floor.** #28 is 32 against its seeded 18 because it reads a merged
  allowed version (three `cat-file` blobs, `merge-file`, `hash-object -w`), restores it through the
  index (`update-index`, `checkout-index`) and reads the index back; it keeps the only allowance
  row. #15 is 16 against its seeded 14 because it has two phases, an Allow left alone and a later
  change, so it reads the guard over two prepared starts. Every other row is below its old floor.
