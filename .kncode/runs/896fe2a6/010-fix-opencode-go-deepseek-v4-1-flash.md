**Findings**

- Must fix: none.
- Optional 1 (R1-6): **fixed** — restored `[Fact]` on `PushAsync_NetworkTimeoutSet_PushesWithIt` (`StepCommitsTests.cs:134`); the test is mock-only and passes (`1 passed`, no git started).
- R0-4: **not fixed** — a Nit the review allows leaving; no person answer named it (`InMemoryStepCommits.cs:151`, `:227`, `:242`).
- R0-5: **not fixed** — a Nit, and `CONTRIBUTING.md` is locked with only the card's edits allowed (`CONTRIBUTING.md:181`, `:196-198`).

**Person's answer (deletion gate): fixed.** Evidence:

| Test | What it proves | Kind | Action | Now proven by |
| --- | --- | --- | --- | --- |
| `AgentStepRunnerRunAsyncThreadTests.RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan` | an Edit's prompt carries the plan and the person's latest answer beside it | rule | move to a unit test | `AgentStepRunnerTests.RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan` |
| `AgentStepRunnerRunAsyncThreadTests.RunAsync_FirstRoundFix_SendsNoThread` | a first-round Fix after a review is sent no thread | rule | move to a unit test | `AgentStepRunnerTests.RunAsync_FirstRoundFix_SendsNoThread` |
| `AgentStepRunnerRunAsyncThreadTests.RunAsync_SecondReview_SendsTheEarlierReviewsFile` | a sealed words file is read back into a later prompt through real git | wiring | keep | — |

Planted bugs, each shown red then put back (files restored byte-for-byte):
- the answered step dropped from the thread's exclusions → red in `AgentStepRunnerTests.RunAsync_FirstRoundFix_SendsNoThread`.
- the Change prompt handed no person answer → red in `AgentStepRunnerTests.RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan`.
- `WordsBefore` reading the step just before rather than the answered one → red in `AgentStepRunnerTests.RunAsync_EditAfterApprove_SendsThePersonsAnswerBesideThePlan`.
- `StepSeal` no longer staging the words file → red in `StepSealTests.CommitAsync_RecordAndWordsFile_AreBothInTheCommitGitReads` and `AgentStepRunnerRunAsyncThreadTests.RunAsync_SecondReview_SendsTheEarlierReviewsFile`.

Git launches: #647's counter is not in this checkout, so not counted. Both converted tests now start no git process; the two remaining tests above still start git (they ran green after the reverts: `2 passed`).

Assumptions: "all three projects" read as the two test projects in this checkout; "ten facts" read as the ten numbered behaviours.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R1-6","answer":"Fixed","because":"Restored [Fact] on PushAsync_NetworkTimeoutSet_PushesWithIt (src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/BranchRecord/StepCommitsTests.cs:134); it is mock-only and passes with no git started.","duplicateOf":null},{"id":"R0-4","answer":"NotFixed","because":"Nit left alone, as the review allows; no person\u0027s answer asked for it. The unused var and the unlocked Pushed.Add remain at src/tests/KnowledgeNetwork.Orchestration.TestSupport/Fakes/InMemoryStepCommits.cs:151 and :227/:242.","duplicateOf":null},{"id":"R0-5","answer":"NotFixed","because":"Nit left alone; CONTRIBUTING.md is locked and the person allowed only the card\u0027s requested edits, so the ragged wraps and the Builders bullet wording stay as they are (CONTRIBUTING.md:181, :196-198).","duplicateOf":null}]}
-->
