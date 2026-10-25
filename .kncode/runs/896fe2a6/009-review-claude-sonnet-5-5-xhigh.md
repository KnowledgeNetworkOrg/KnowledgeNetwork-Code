I found no Must fix findings and one new Optional finding. The three earlier Must fix and Optional findings are resolved, and the two Nits are still open. I read the changed files and did not build or run any tests; git is denied to me, so I read the original `[Fact]` from another checkout on disk.

## Must fix:
none

## Optional:
1. **A mock-only test now needs git** (new; `StepCommitsTests.cs:134`). `PushAsync_NetworkTimeoutSet_PushesWithIt` was `[Fact]` and now carries `[NeedsGitFact]`.
   - The diff drops the `[Fact]` and keeps the `[NeedsGitFact]` left over from the deleted `PushOrThrowAsync_NoRemote_Throws`. The 647 checkout still has `[Fact]` on it.
   - The test uses only an NSubstitute `IGitRunner` and never starts git, so it used to run on a machine with no git. It is now skipped there.
   - The card says tests that are not in the contract "stay in `StepCommitsTests` as it is". Putting `[Fact]` back fixes it.

## Nit:
1. **R0-4, still open** (`InMemoryStepCommits.cs:151`). `WriteAsync` still declares an unused `var key`, and `Pushed.Add` in `PushAsync` and `PushOrThrowAsync` still runs outside the lock that guards the other state.
2. **R0-5, still open** (`CONTRIBUTING.md:196-198`). The wraps at "And `SqliteFiles`: a test" and "A test class whose tests are of" are still ragged. The Builders bullet at line 181 still reads "a workflow's steps, the step runner".

## Earlier findings
- **R0-1: fixed.** `MeasureAsync_AddedFile_CountsFilesAndLines` at `StepCommitsTests.cs:112` has the original 1 / 3 / 0 checks, and the contract fact keeps only the `FileAsync` check.
- **R0-2: fixed.**
  - The `StageEverything` on and off facts now check `AnythingChangedAsync`.
  - The off fact also checks the stray file is still on disk.
  - `ChangedPathsAsync_CommittedFileChanged_NamesIt` is added.
  - Fact 2's later commit uses `StageEverything = false` with `AlsoStage`, so `README.md` can only come from the parent snapshot.
- **R0-3: fixed.** `TestRules.cs:251` adds `BuilderFolders`, and `HandMade` (line 257) exempts both builder folders. The failure messages at lines 233 and 241 no longer name `Support/Builders/` alone.

## Checked against the card and fine
- `InMemoryStepCommits` implements all 11 members plus `Start`, `SealWordsAsync`, `Written`, `Pushed`, `PushSucceeds`, `SizeToReturn` and `DiffToReturn`, with a lock and 40-hex counter ids.
- The not-a-repository cases throw with `GitFailure.NotARepository`, and `RestoreAsync` throws `NotSupportedException`.
- `StepCommitsContract` covers the ten behaviours. The moved tests are gone from `StepCommitsTests`; the git-only tests and the log-warning test stay.
- `StepCommitsTests` and `InMemoryStepCommitsTests` both derive from the contract. `TestRules` has the `IsContractTest` exemption.
- The five builder and fake files are in `TestSupport`, none is left in the integration `Support/`, and no new `InternalsVisibleTo` was added.
- The two converted unit tests match the originals' expected prompts. The tests the card names as staying on real git, `RunAsync_SecondReview_SendsTheEarlierReviewsFile` and `StepSealTests.CommitAsync_RecordAndWordsFile_AreBothInTheCommitGitReads`, both still exist.
- `CONTRIBUTING.md` has the Builders bullet update and `StepCommitsContract` as the other exception beside `DelegatingStepCommits`.

Assumptions: I read "all three projects" as the two test projects in this checkout. The pull-request evidence (deletion-gate table, planted bugs, git-launch counts) is not in the code, so I did not review it.

<!-- kncode-findings
{"reports":[{"id":"R1-6","raisedAgain":false,"bucket":"Optional","what":"PushAsync_NetworkTimeoutSet_PushesWithIt changed from [Fact] to [NeedsGitFact]. It uses only an NSubstitute IGitRunner and never starts git, so it used to run on a machine with no git. Now it is skipped there. The attribute change is outside the card. The diff shows the original [Fact] dropped and the [NeedsGitFact] left over from the deleted PushOrThrowAsync_NoRemote_Throws test. Fix: put [Fact] back on it.","file":"src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/BranchRecord/StepCommitsTests.cs","line":134,"breaks":"Card: tests that are not part of the contract \u0022stay in StepCommitsTests as it is\u0022. A pure-mock test that ran without git (the same test is [Fact] in the 647 checkout) is now skipped without git.","failure":null},{"id":"R0-4","raisedAgain":true,"bucket":"Nit","what":"Still open: unused \u0060var key = Key(request.Directory);\u0060 in InMemoryStepCommits.WriteAsync, and Pushed.Add in PushAsync and PushOrThrowAsync outside the lock that guards the other state.","file":"src/tests/KnowledgeNetwork.Orchestration.TestSupport/Fakes/InMemoryStepCommits.cs","line":151,"breaks":"Housekeeping; the card says \u0022Guard the state with a lock\u0022.","failure":null},{"id":"R0-5","raisedAgain":true,"bucket":"Nit","what":"Still open: ragged wraps at CONTRIBUTING.md:196-198 (\u0022And \u0060SqliteFiles\u0060: a test\u0022 on a short line) and at the intro line before \u0022A test class whose tests are of\u0022. The Builders bullet at line 181 lists \u0022the step runner\u0022 awkwardly after \u0022a workflow\u0027s steps\u0022.","file":"CONTRIBUTING.md","line":198,"breaks":"Wording and layout only.","failure":null}],"answers":[{"id":"R0-1","answer":"Fixed","because":"StepCommitsTests.cs:112 now has MeasureAsync_AddedFile_CountsFilesAndLines, a git-only test with the original 1 / 3 / 0 assertions (Files, Added, Removed); the contract fact keeps the FileAsync check.","duplicateOf":null},{"id":"R0-2","answer":"Fixed","because":"StepCommitsContract.cs now checks AnythingChangedAsync false after StageEverything on, and true plus the stray file still on disk after StageEverything off. ChangedPathsAsync_CommittedFileChanged_NamesIt is added. Fact 2\u0027s later commit uses StageEverything=false with AlsoStage, so README.md can only come from the parent snapshot.","duplicateOf":null},{"id":"R0-3","answer":"Fixed","because":"TestRules.cs:251 adds BuilderFolders = [\u0022Support/Builders/\u0022, \u0022Builders/\u0022] and HandMade (line 257) exempts both, so the shared project\u0027s Builders/ is recognised. The failure messages at lines 233 and 241 no longer name only Support/Builders/.","duplicateOf":null},{"id":"R0-4","answer":"StillOpen","because":"Nit, unchanged: InMemoryStepCommits.WriteAsync still declares an unused \u0060var key\u0060, and Pushed.Add in PushAsync/PushOrThrowAsync still runs outside the lock that guards the other state.","duplicateOf":null},{"id":"R0-5","answer":"StillOpen","because":"Nit, unchanged: CONTRIBUTING.md:196-198 still wraps raggedly (\u0022And \u0060SqliteFiles\u0060: a test\u0022 ends a short line), and the Builders bullet at line 181 still reads \u0022a workflow\u0027s steps, the step runner\u0022.","duplicateOf":null}]}
-->
