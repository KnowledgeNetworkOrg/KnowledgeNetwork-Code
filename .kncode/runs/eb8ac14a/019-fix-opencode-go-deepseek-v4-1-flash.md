1. **R3-17** — fixed. Restored `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons` on `SeededRepository` (`AgentStepRunnerRunAsyncFixTests.cs:278-318`); it drives the unowned `FixReview` arm through the runner (review words in the prompt, `ButtonsAddress` null). The audit now names that test and `RunAsync_FixAnswers_HandsThemBack` as the two real-parts drivers and records only `RunAsync_FixAnsweringAReview_OffersAnswerFinding` as sent back to #658 (`src/tests/launch-after-710.audit.md:105-117`), and the counts are re-derived for the extra case (74 cases, 43 without real git, Fix 8 cases).
2. **R4-18** — fixed. `AgentStepRunnerRunAsyncSecondReviewerTests.cs:147` now says the partner's own commit carries no record page, rather than a timing the fixture cannot create.
3. **R4-19** — fixed. `src/tests/launch-after-710.audit.md:66` reads "under-20".
4. **R4-20** — fixed. `src/tests/launch-after-710.audit.md:52-59` names `AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile` as also starting no git, notes the 14 launches it would save, and keeps the Person miss because the class would still be 9 over.

Person's answer ("lets run it") — fixed: the planted-bug exercise remains run and recorded in `src/tests/launch-after-710.audit.md`; this step only restored a test, corrected the audit and reworded two comments.

Narrow run: `dotnet test ... --filter FullyQualifiedName~RunAsync_EditAfterAPlanReview_OffersNoFindingButtons` — 1 passed, 127 ms, no git started.

## Noticed outside this card's scope

- `AgentStepRunnerRunAsyncResolveTests.RunAsync_LandFixAfterACheck_RunsAsAFixWithoutOpeningTheBaseMerge` still shares the now-seeded `BeforeTheCheckFixAsync`, so its `test-launch-exceptions.csv` row is stale (it still passes `-Check`).

Assumptions: the restored test is recorded as 0 launches by construction (its store is `InMemoryStepCommits`); the counted CSVs predate it and the audit says so, so 661 is unchanged. I answered the three Nits although only "Must fix" and "Optional" were required, because each was a one-line correction on a line this change had already touched.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R3-17","answer":"Fixed","because":"Restored RunAsync_EditAfterAPlanReview_OffersNoFindingButtons on the seeded store in AgentStepRunnerRunAsyncFixTests.cs (its plan and review are seeded, so it starts no git). It drives the unowned FixReview arm through the runner: the review\u0027s words reach the prompt and ButtonsAddress is null. The audit paragraph at src/tests/launch-after-710.audit.md:105-117 now names it and RunAsync_FixAnswers_HandsThemBack as the two real-parts drivers, corrects the PlanEdit claim to Change =\u003E null, and records only RunAsync_FixAnsweringAReview_OffersAnswerFinding as sent back to #658.","duplicateOf":null},{"id":"R4-18","answer":"Fixed","because":"src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/StepRunning/AgentStepRunnerRunAsyncSecondReviewerTests.cs:147 now says the partner\u0027s own commit carries no record page, not that the partner had no ending.","duplicateOf":null},{"id":"R4-19","answer":"Fixed","because":"src/tests/launch-after-710.audit.md:66 now reads \u0027under-20 real tests\u0027.","duplicateOf":null},{"id":"R4-20","answer":"Fixed","because":"src/tests/launch-after-710.audit.md:52-59 now names AnswerAsync_ACauseStopsADrop_RefusesAndKeepsTheHeldFile as a second test that starts no git, records the 14 launches moving it would save, and says the class would still be 9 over its 170 aim, so the miss stands.","duplicateOf":null}]}
-->
