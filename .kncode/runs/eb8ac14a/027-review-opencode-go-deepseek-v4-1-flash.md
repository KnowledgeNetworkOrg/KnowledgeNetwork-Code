**Must fix:**

none.

I checked the card against the change, not only the thread:

- **The six classes exist and are as the card says.** 74 cases; 43 read no real git (36 methods on `SeededRepository` plus 2 with no repository, carrying 41 and 2 cases), 26 methods / 31 cases stayed real, each row naming what it reads — the one exception, `RunAsync_FixAfterCheckWritesAFlagLine_RaisesNoFlag`, is kept real for the review-loop flag and the audit says so (`launch-after-710.audit.md:31-34`).
- **How 2 is met.** No `BeforeTheFixAsync` call in Fix or Asked-again; the three Fix replays and the asked-again replay use `BeforeTheFixSeededAsync`. The helper survives only at `AgentStepRunnerTestsBase.cs:175`, called from `AgentStepRunnerRunAsyncThreadTests.cs:94`, which the audit records.
- **How 3's real artifacts are still real** (fix commit trailer, review-loop flag, check commit/failures, second reviewer's partner file and cancel, session trailers, person's seal, held-file restores).
- **Planted bugs.** All six production sites are in their correct form (`WatchedAgent.cs:52`, `AgentStepRunner.cs:252`, `:606`, `:691/:759`, `ReviewerIsolation.cs:150`, `PersonStepRunner.cs:174`); the final diff carries no production change, and each named test exists.
- **Counts and allowances.** 661 launches / 915 s / 73 counted cases, 75→74 cases, 42 of 73 cases without real git, 248 from 13 floors, 213 from 13 under-20 real tests, 461 floor — all re-derived and consistent with `launch-after-710.csv`, `.by-test.csv` and `test-launch-exceptions.csv`. Every test over 20 has a row at its measurement, above its floor.
- **The four reported nits and R6-27 hold:** `PersonStepRunnerTests.cs:16-19`, `launch-after-710.audit.md:93`, `:18-20`, `:155`, and the post-restore Fix run in `launch-after-710.fix.csv` / `.fix.by-test.csv` (8 cases, 74 launches, 9.9 s, quiet, no `# failed tests` line; the restored test has its own 0-launch row).

**Optional:**

none.

**Nit:**

none.

Assumptions: #706's verb table and #708's per-test table are not in this checkout, so I judged levels, artifacts and verbs from the six files, the audit, `launch-after-710*.csv`, `launch-after-656.csv` and `test-launch-exceptions.csv`. I treated an in-memory commit read as the seeded level, and took "green" from the recorded counted run plus the post-restore Fix run (neither CSV carries a `# failed tests` line) rather than re-running the suites. I recorded R6-25 and R6-26 as FIXED; R6-27, R6-28 and R6-29 were raised by the second reviewer, so the tool refused my presses for those — they are fixed as cited above, and that reviewer will need to close them.

Noticed outside this card's scope: `src/tests/test-launch-exceptions.csv:34` still gives `AgentStepRunnerRunAsyncResolveTests.RunAsync_LandFixAfterACheck_RunsAsAFixWithoutOpeningTheBaseMerge` an allowance of 61 and a floor of 20 although its earlier steps are now seeded through the shared `BeforeTheCheckFixAsync`; it still passes `-Check`, the class is not one of the six, and the row is now loose rather than failing.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R6-25","answer":"Fixed","because":"PersonStepRunnerTests.cs:16-19 now sends a test to real git only for what ends up in the commit, its trailers or a held file, and names the clock test as reading the record file it wrote on the seeded store; the working-copy phrase is gone.","duplicateOf":null},{"id":"R6-26","answer":"Fixed","because":"launch-after-710.audit.md:93 (was 85) now reads \u0027runs plan and edit; the fix\u0027s earlier steps seeded\u0027, which matches the test running its Plan and Edit at AgentStepRunnerRunAsyncAskedAgainTests.cs:292-298 and seeding only the fix\u0027s earlier steps.","duplicateOf":null}]}
-->
