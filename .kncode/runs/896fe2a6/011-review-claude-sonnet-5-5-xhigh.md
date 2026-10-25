I found no Must fix. R1-6 is fixed, and one new Optional and two earlier Nits remain. I read the code and did not build or run anything, so the earlier "both suites pass" reports are unchecked here.

## Must fix:
none

## Optional:
1. **The planted-store evidence is missing** (`UnitTests/Runs/BranchRecord/InMemoryStepCommitsTests.cs:7`).
   - The card's Done-when line says a planted difference in the store turns a contract fact red in the unit project, and that this is "shown in the pull request".
   - The deletion-gate step reported four planted bugs, all in prompt reading or the seal, none in `InMemoryStepCommits`.
   - Plant one, such as `FileAsync` returning untrimmed text or `WriteAsync` dropping the parent snapshot. Name the `InMemoryStepCommitsTests` fact that goes red, confirm `StepCommitsTests` stays green, then revert.

## Nit:
1. **R0-4, still open** (`TestSupport/Fakes/InMemoryStepCommits.cs:151`, `:227`, `:242`).
   - `WriteAsync` still declares an unused `var key`.
   - `Pushed.Add` in `PushAsync` and `PushOrThrowAsync` still runs outside the lock that guards the other state.
2. **R0-5, still open** (`CONTRIBUTING.md:92-93`, `:181`, `:196-199`).
   - The line wraps at "A test class whose tests are of" and "And `SqliteFiles`: a test" are still ragged.
   - The Builders bullet still reads "a workflow's steps, the step runner".

## Earlier findings
- **R1-6: fixed.** `PushAsync_NetworkTimeoutSet_PushesWithIt` has `[Fact]` again at `StepCommitsTests.cs:134`. It uses only an NSubstitute `IGitRunner`, so it runs without git.

## Checked against the card, fine
- **`InMemoryStepCommits`**
  - It implements all 11 members, with `Start`, `SealWordsAsync`, `Written`, `Pushed`, `PushSucceeds`, `SizeToReturn` and `DiffToReturn`.
  - It uses a lock, 40-hex counter ids and parent-plus-staged snapshots.
  - `RestoreAsync` throws `NotSupportedException`, and a folder never started throws `NotARepository`.
- **Contract:** `StepCommitsContract` covers the ten behaviours. The listed tests are gone from `StepCommitsTests`, and the git-only tests, `MeasureAsync_AddedFile_CountsFilesAndLines` and the log-warning test stay.
- **Both runs of the contract:** `StepCommitsTests` and `InMemoryStepCommitsTests` both derive from it, and `TestRules` has the contract exemption and handles both `Builders/` layouts.
- **Moved files:** `AgentStepRunnerBuilder`, `ScriptedAgent`, `PretendStepCosts`, `PretendLockedFiles` and `PretendBaseMerge` are in `TestSupport`, and none is left in the integration `Support/`.
- **Converted tests:** `RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan` and `RunAsync_FirstRoundFix_SendsNoThread` are unit tests on `TempFolder` and `InMemoryStepCommits`, and the originals are removed from the integration thread class.
- **Tests that stay on real git:** `RunAsync_SecondReview_SendsTheEarlierReviewsFile` and `StepSealTests.CommitAsync_RecordAndWordsFile_AreBothInTheCommitGitReads` are still there.
- **Evidence and scope:** the deletion-gate table and planted prompt bugs are in the previous step's reply, and launch counts are stated as not counted, which the card allows. No production code or `IStepCommits` change and no new `InternalsVisibleTo`.
- **Docs:** the `TestSupport.csproj` comment, the `CONTRIBUTING.md` Builders bullet and the `StepCommitsContract` exception are updated.

## Noticed outside this card's scope
None.

Assumptions: I read "all three projects" as the two test projects in this checkout, and "ten facts" as the ten numbered behaviours. I took the planted-store evidence to belong in the pull request description, so I raised it as Optional, not Must fix.

<!-- kncode-findings
{"reports":[{"id":"R0-4","raisedAgain":true,"bucket":"Nit","what":"Still open: unused \u0060var key = Key(request.Directory);\u0060 in WriteAsync, and Pushed.Add in PushAsync/PushOrThrowAsync runs outside the lock that guards the rest of the state.","file":"src/tests/KnowledgeNetwork.Orchestration.TestSupport/Fakes/InMemoryStepCommits.cs","line":151,"breaks":"Housekeeping; card says \u0022Guard the state with a lock\u0022.","failure":null},{"id":"R0-5","raisedAgain":true,"bucket":"Nit","what":"Still open: ragged line wraps in the CONTRIBUTING.md edits (lines 92-93, 196-199) and the Builders bullet wording at line 181 (\u0022a workflow\u0027s steps, the step runner; and, in the integration project, the coordinator\u0022).","file":"CONTRIBUTING.md","line":196,"breaks":"Wording and layout only.","failure":null},{"id":"R2-7","raisedAgain":false,"bucket":"Optional","what":"The card\u0027s Done-when line about a planted difference in the store is not shown in any step\u0027s report. The deletion-gate step listed four planted prompt/seal bugs, but none planted in InMemoryStepCommits. Plant one (FileAsync untrimmed, or WriteAsync dropping the parent snapshot), name the InMemoryStepCommitsTests fact that went red and confirm StepCommitsTests stayed green, then revert.","file":"src/tests/KnowledgeNetwork.Orchestration.UnitTests/Runs/BranchRecord/InMemoryStepCommitsTests.cs","line":7,"breaks":"Card, Done when: \u0022A planted difference in the store (for example FileAsync untrimmed, or WriteAsync that drops the parent\u0027s files) turns a contract fact red in the unit project, shown in the pull request.\u0022","failure":null}],"answers":[{"id":"R1-6","answer":"Fixed","because":"StepCommitsTests.cs:134 now carries [Fact] again; the test uses only an NSubstitute IGitRunner, so it runs without git as before.","duplicateOf":null},{"id":"R0-4","answer":"StillOpen","because":"InMemoryStepCommits.cs:151 still declares an unused \u0060var key\u0060, and Pushed.Add at :227 and :242 still runs outside the lock the card asks to guard state with. A nit only.","duplicateOf":null},{"id":"R0-5","answer":"StillOpen","because":"CONTRIBUTING.md:92-93 and :196-199 still have ragged short wraps (\u0022A test class whose tests are of\u0022, \u0022And \u0060SqliteFiles\u0060: a test\u0022), and the Builders bullet at :181 still reads \u0022a workflow\u0027s steps, the step runner\u0022. A nit only.","duplicateOf":null}]}
-->
