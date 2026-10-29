## Must fix:

none.

## Optional:

1. **`src/tests/launch-after-710.audit.md:24` (and the class table at lines 8–16).** The counted green run (commit `b5b2c02b`: 73 cases, 661 launches, 915.0 s) predates the restored `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons`; no run of that test or of the Fix class after its restore is recorded. The audit's "it runs on the seeded store, so it starts no git program and adds nothing to the 661" is true of the fixture but is not evidence that the test passes, so the card's "All six green" is not evidenced for the final 74-case tree. Record a green run of the Fix class (or of that test), which would also settle its 0-launch row.

## Nit:

1. **`src/tests/launch-after-710.audit.md:8–16`.** The "Cases after" column is the current tree (Fix 8, total 74), while "Launches after" and "Seconds after" in the same rows come from the 73-case measured run (Fix 7, total 73). The caption should say so; today only the paragraph at lines 24–25 reconciles the two.
2. **`src/tests/launch-after-710.audit.md:147`.** The empty floor is written `-`; every other empty floor in the tables is `—`.

## Noticed outside this card's scope

`src/tests/test-launch-exceptions.csv:34` still gives `AgentStepRunnerRunAsyncResolveTests.RunAsync_LandFixAfterACheck_RunsAsAFixWithoutOpeningTheBaseMerge` an allowance of 61 and a floor of 20, but the shared `BeforeTheCheckFixAsync` now seeds its earlier steps, so that row is looser than the test needs. It still passes `-Check`, and that class is not one of the six.

## Findings answered

- **R5-24** — FIXED. `AgentStepRunnerRunAsyncSecondReviewerTests.cs:150` now names the test `RunAsync_SecondReviewer_SeesItsPartnerEndedAndTheCommitShowsBoth`, which matches the seeded partner recorded succeeded at lines 49–52 and the page asserted at lines 179–181; the audit row at `launch-after-710.audit.md:147` uses the new name, and lines 150–153 explain that the counted CSV keeps the former name and that the rename starts no git. I found no other source reference to the old name.

Assumptions: the `-Check`/six-class run results are taken from the audit and CSV, since I could not build or run tests in this step. I treated the restored `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons` as logically sound (seeded plan review in `PlanReview` leaves `StepAssignment.OwnedByReviewLoop` false, so `ButtonsFor` is null) but its pass is the evidence the Optional asks to record.

<!-- kncode-findings
{"reports":[{"id":"R6-27","raisedAgain":false,"bucket":"Optional","what":"The six-class measurement (launch-after-710.csv: commit b5b2c02b, 73 cases, 661 launches, 915.0 s) predates the restored \u0060RunAsync_EditAfterAPlanReview_OffersNoFindingButtons\u0060, and nothing records a green run of that test or of the Fix class since. The audit asserts the restored test \u0022runs on the seeded store, so it starts no git program and adds nothing to the 661\u0022, but that is an inference from its fixture, not a run; the only post-restore run the steps record is the renamed second-reviewer test. So the card\u0027s \u0022All six green\u0022 is not evidenced for the final 74-case tree, and if the restored test does not pass the audit\u0027s green claim and its 0-launch row are both wrong.","file":"src/tests/launch-after-710.audit.md","line":24,"breaks":"Card, Done when: \u0022All six green, with launches, seconds and the floor recorded\u0022; the restored Fix test is outside the recorded green run and its pass is unrecorded.","failure":null},{"id":"R6-28","raisedAgain":false,"bucket":"Nit","what":"The class table\u0027s \u0022Cases after\u0022 column is the current tree (Fix 8, total 74) while the \u0022Launches after\u0022 and \u0022Seconds after\u0022 columns in the same rows come from the 73-case counted run; the caption should say the cases column counts the restored test and the rest do not. Today only the note two paragraphs down reconciles the 74 with the CSV\u0027s 73.","file":"src/tests/launch-after-710.audit.md","line":8,"breaks":"Doc accuracy: the measured CSV and the summary table give different case counts in the same rows.","failure":null},{"id":"R6-29","raisedAgain":false,"bucket":"Nit","what":"The seeded second-reviewer row\u0027s empty floor is written \u0060-\u0060 while every other empty floor in the tables is \u0060\u2014\u0060.","file":"src/tests/launch-after-710.audit.md","line":147,"breaks":"Layout only; no assertion or number changes.","failure":null}],"answers":[{"id":"R5-24","answer":"Fixed","because":"The test is renamed to RunAsync_SecondReviewer_SeesItsPartnerEndedAndTheCommitShowsBoth at src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/StepRunning/AgentStepRunnerRunAsyncSecondReviewerTests.cs:150, matching the seeded partner that is recorded succeeded (lines 49-52) and the page the test reads (lines 179-181). Its audit row at launch-after-710.audit.md:147 carries the new name, and lines 150-153 say the counted by-test CSV still holds the former name and that the rename starts no git, so the counted 0 stands. No other source reference to the old name remains.","duplicateOf":null}]}
-->
