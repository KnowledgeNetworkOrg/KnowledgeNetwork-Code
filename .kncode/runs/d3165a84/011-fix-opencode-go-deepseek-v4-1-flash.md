1. R0-3: fixed — added `RunAsync_SecondReviewerSharingItsPartnersAgentAndModel_IsStillAskedWithTheSecondReviewPrompt` in `src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/StepRunning/AgentStepRunnerTests.RunAsyncSecondReviewer.cs:282`; both reviewers share `claude`/`sonnet` and the prompt is asserted to be the second-review one.
2. R0-4: fixed — the mark at `docs/ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md:293` now reads "Narrowed".
3. Person's answer — flaky `RetryAsync` timeouts: not fixed on purpose, left alone as instructed; nothing in this card needed changing for them.
4. Person's answer — "allow these edits": fixed — the ADR-013 addendum remains, now with the corrected mark.

Assumptions: placed the new prompt test with the other second-reviewer step-runner tests; used "Narrowed" as the mark since the addendum narrows §4's sentence.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R0-3","answer":"Fixed","because":"Added RunAsync_SecondReviewerSharingItsPartnersAgentAndModel_IsStillAskedWithTheSecondReviewPrompt in AgentStepRunnerTests.RunAsyncSecondReviewer.cs: it gives the journey review (step 3) and the Second-role review (step 4) the same agent and model, then asserts the prompt carries the second-review text and lacks the journey review\u0027s thread sentence. It passes.","duplicateOf":null},{"id":"R0-4","answer":"Fixed","because":"Changed the mark at docs/ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md:293 from \u0022Added\u0022 to \u0022Narrowed\u0022, the house word for narrowing the bullet\u0027s sentence; the original bullet is untouched.","duplicateOf":null}]}
-->
