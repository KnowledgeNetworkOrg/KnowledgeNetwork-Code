# `StepCommitsTests` after #709

Measured on 2026-10-30 with `count-git-launches.ps1`, filtered to
`Runs.BranchRecord.StepCommitsTests`. The full table is in `launch-after-709.by-test.csv` and the
class row in `launch-after-709.csv`. The machine averaged 2.8% CPU, so the run is stamped
**quiet**. The git version was 2.43.0.windows.1.

**41 cases passed, 297 launches from 412 before this change, 20.0 s.** The card's aim is around
320, so the class is 23 under it. The 18 real methods' own floor is **61 launches**; the other 210
are the 22 inherited `StepCommitsContract` facts, which stay on `TempRepository` and are outside
this card. The 26 launches above the class floor are the five prepared templates, each built once
for the process.

## The start, built once per process

`TemplateRepository` builds a base repository lazily under one static lock and keeps it for the
process. Each test gets a `TempFolder` of its own and a recursive copy of the shape it asked for,
so the copy starts no git program. The diagnostic line the fixture sends names each build and the
process's running count; the counted run printed:

```
TemplateRepository Base built once per process (#1), HEAD a0d26a9.
TemplateRepository MergeInProgress built once per process (#2), HEAD 46f0d07.
TemplateRepository StepsWords built once per process (#3), HEAD 863bb9b.
TemplateRepository RestorePoint built once per process (#4), HEAD 805e3c3.
TemplateRepository StagedRename built once per process (#5), HEAD a0d26a9.
```

A shape is built from a copy of the base, so only the base runs `init` and `config`; the variants
run only the verbs that arrange them. The copy keeps the template's local `user.name`,
`user.email` and `core.autocrlf=false`, which a `git clone --local` would drop while adding an
`origin` that the inherited `PushAsync_NoRemote_ReportsFailure` must not see.

**Copy route.** The copy itself starts no git program: the 18 copies add nothing to the 297, which
are the subjects and the one-off builds in the table. A measured `git clone --local` run, counted
with the same script on the same day (CPU average 3.6%, stamped quiet), started **311 launches in
21.1 s, and 13 of the 41 cases failed**: a clone carries only commits, so it drops the template's
local `user.name`/`user.email` (a commit then fails with "Author identity unknown"), its
`core.autocrlf=false`, and the uncommitted state the shapes need — the staged rename, the
in-progress merge and the ignored folder. Each clone cost two programs, not one: the per-test
table showed `clone:1 upload-pack:1` on all 18 copies, so a green clone run would be 333
(297 + 36), and the measured 311 is below that only because the 13 failing cases stopped before
their later verbs. The clone's wall-clock is not like-for-like for the same reason, and no clone
run can be green while the shapes keep uncommitted state. The launches alone decide it: 0 per copy
against 2. The recursive copy is the route kept, and the 20.0 s class run is its wall-clock.

## The 18 real methods

The counted row for a method can include the one-off build of a shape, on the test that first
asked for it. The table separates that from the method's own floor.

| Test | Shape | Counted launches | Build in the row | Subject verbs (floor) | What the assertion reads |
|---|---|---:|---:|---|---|
| `AnythingChangedAsync_SettingsFileChanged_ReturnsTrue` | Base | 8 | 7 | status:1 | `.kncode/settings.json` is a change |
| `AnythingChangedAsync_ProfileChanged_ReturnsTrue` | Base | 1 | 0 | status:1 | a profile is a change |
| `AnythingChangedAsync_LockedFilesChanged_ReturnsTrue` | Base | 1 | 0 | status:1 | the locked list is a change |
| `WriteAsync_Always_WritesTrailersGitCanRead` | Base | 4 | 0 | interpret-trailers:1 commit:1 rev-parse:1 log:1 | the trailer block git parses |
| `WriteAsync_MarkdownBody_KeepsItIntact` | Base | 4 | 0 | interpret-trailers:1 commit:1 rev-parse:1 log:1 | the markdown lines in the message |
| `MeasureAsync_AddedFile_CountsFilesAndLines` | Base | 4 | 0 | add:1 commit:1 rev-parse:1 diff:1 | the size numstat reports |
| `MeasureAsync_OnlyBookkeepingCommitted_MeasuresNothing` | Base | 4 | 0 | add:1 commit:1 rev-parse:1 diff:1 | the empty numstat |
| `DiffAsync_CommittedChange_NamesTheFileAndWhatChanged` | Base | 4 | 0 | add:1 commit:1 rev-parse:1 diff:1 | the diff text |
| `DiffAsync_NothingChanged_ReturnsEmpty` | Base | 1 | 0 | diff:1 | the empty diff |
| `DiffAsync_OnlyBookkeepingCommitted_ReturnsEmpty` | Base | 4 | 0 | add:1 commit:1 rev-parse:1 diff:1 | the empty diff |
| `WriteAsync_AlsoStagePathMissing_CommitsAndLogsWarning` | Base | 4 | 0 | add:1 commit:1 rev-parse:1 rev-list:1 | the commit count and the warning |
| `WriteAsync_AlsoStageNameWithBrackets_CommitsOnlyThatFile` | Base | 4 | 0 | add:1 commit:1 rev-parse:1 show:1 | the one name in the commit |
| `WriteAsync_AlsoStageDeletedFolder_CommitsEveryFileInItsDeletion` | StepsWords | 7 | 3 | add:1 commit:1 rev-parse:1 status:1 | the clean status |
| `RestoreAsync_ChangedAndAddedFiles_MatchesTheCommitAndLeavesHeadAlone` | RestorePoint | 10 | 6 | read-tree:1 clean:1 merge:1 rev-parse:1 | the restored bytes, the missing files, HEAD and the ignored folder |
| `RestoreAsync_MergeInProgress_LeavesNoMergeOpen` | MergeInProgress | 13 | 9 | read-tree:1 clean:1 merge:1 rev-parse:1 | no `MERGE_HEAD` |
| `WriteAsync_MergeInProgress_WritesAMergeCommit` | MergeInProgress | 4 | 0 | add:1 commit:1 rev-parse:1 rev-list:1 | the two parents `rev-list` reports |
| `ChangedPathsAsync_UnusualNamesNewFolderAndDeletion_NamesEachAsOnDiskAndStagesThem` | Base | 8 | 0 | status:1 add:4 commit:1 rev-parse:1 status:1 | the four names, then the clean status |
| `ChangedPathsAsync_StagedRename_NamesBothSides` | StagedRename | 2 | 1 | status:1 | both sides of the rename |

Every remaining verb in a body is the subject the test names: `status` for "anything changed" and
"changed paths", `diff`/`numstat` for the size and the diff, `interpret-trailers` and `log` for the
trailer block, `rev-list` for the parent count and commit count, and `show` for the name list. The
three writes that are the subject (`add`, `commit`, `rev-parse`) are the store's own commit, which
is what a real `IStepCommits` test exists to prove.

The arranging verbs are gone from the bodies:

| Shape | Arranging verbs now in the template |
|---|---|
| `StepsWords` | the two step files, `add`, `commit`, `rev-parse` |
| `RestorePoint` | `.gitignore`, `keep.txt`, `change.txt`, `add`, `commit`, `rev-parse` twice, `ignored/keep.bin`, `added.txt`, `change.txt=after` |
| `MergeInProgress` | `checkout -b side`, `side.txt`, `add`, `commit`, `checkout main`, `main.txt`, `add`, `commit`, `rev-parse`, `merge --no-commit --no-ff side` |
| `StagedRename` | `mv README.md GUIDE.md` |

`MergeInProgress` spends nine programs, not eight: `merge --no-commit` starts a `stash create`
of its own, as git's trace shows, so the build is the eight commands above plus that one. The
`stash:1` in the counted row is that build command; neither the fixture nor
`StepCommits.RestoreAsync` runs `stash`, and the counted run was repeated with the same figures.

No test body in the 18 arranges with `init`, `config`, an `add` or a first `commit`. The `add` and
`commit` that remain are the subject's own `WriteAsync`, which the test exists to read back. The
writes and deletes that cost no launch (the bracketed names, the unusual names, the deleted folder,
the untracked file) stay in the bodies as the inputs the assertion is about.

## Floors and the inherited facts

| Figure | Launches |
|---|---:|
| The 18 real methods' subjects | 61 |
| The five templates, once per process | 26 |
| The 22 inherited contract facts, unchanged on `TempRepository` | 210 |
| **Counted class total** | **297** |
| Class floor, excluding the one-off templates | 271 |

The inherited facts are the 22 `StepCommitsContract` cases the class runs; the card leaves them
where they are. Each still starts its own `TempRepository`, which spends six launches on the start:
`init`, the three `config`s, `add` and the first `commit` its contract fixture needs. They are the
reason the class floor is 271 rather than 61.

## Isolation

Every test writes only in the `TempFolder` copy it was given; the template folder is read only
after it is built. The counted run was one process with the five shapes built once each, and all 41
cases passed. The class then ran again in a second process, all 41 green: the twice-in-a-row check,
with the template rebuilt once per shape. A third process ran
`FullyQualifiedName~Runs.BranchRecord` (73 cases, `StepCommitsTests` beside `LockedFilesGuardTests`
and `StepSealTests`), and all 73 passed. Every process printed the five build lines once, and the
runs with the process-exit cleanup left no `kn-template-*` folder behind. The integration
`TestRulesTests` also ran green (13 cases), so the new helper keeps the file, folder and real-git
rules.

## Planted bug

The `interpret-trailers` block was removed from `StepCommits.WriteAsync`, so no trailer reached
the message. The class ran red: 1 failed, 40 passed. The failing row was
`WriteAsync_Always_WritesTrailersGitCanRead`, with
`KeyNotFoundException: The given key 'Run-Id' was not present in the dictionary.` The block was put
back byte for byte, and the class ran green again: 41 passed. The final diff has no change to
`StepCommits`.
