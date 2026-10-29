**Must fix:** Nothing to fix.

**Optional**

- **R6-27** — fixed: the whole `AgentStepRunnerRunAsyncFixTests` class was run with the launch counter and `-Check` at `8d3b61e5` on a quiet machine (4.8% CPU) — 8 cases passed, 74 launches, 9.9 s, every counted test within its allowance. `src/tests/launch-after-710.audit.md:28-33` records the run and cites `src/tests/launch-after-710.fix.csv` and `src/tests/launch-after-710.fix.by-test.csv`; the restored `RunAsync_EditAfterAPlanReview_OffersNoFindingButtons` has its own 0-launch row at `launch-after-710.fix.by-test.csv:16`, so the 661 total stands.

**From the person's answer**

- **R6-27** — fixed: as above; the run they asked for is recorded with its measured launches, and the 661 launches / 915 s whole-suite figures were not re-measured.
- **R6-25** — fixed: `PersonStepRunnerTests.cs:16-19` now sends a test to real git only for the commit, its trailers or a held file, and says the clock test reads the record file it wrote on the seeded store.
- **R6-26** — fixed: `launch-after-710.audit.md:93` now reads “runs plan and edit; the fix's earlier steps seeded”.
- **R6-28** — fixed: `launch-after-710.audit.md:18-20` states that the Cases after column counts the restored test while the launch and seconds columns come from the 73-case counted run.
- **R6-29** — fixed: `launch-after-710.audit.md:155` uses the em dash for the empty floor.

**Noticed outside this card's scope**

- `src/tests/test-launch-exceptions.csv:34` still gives `AgentStepRunnerRunAsyncResolveTests.RunAsync_LandFixAfterACheck_RunsAsAFixWithoutOpeningTheBaseMerge` an allowance of 61 and a floor of 20 although its earlier steps are now seeded through the shared `BeforeTheCheckFixAsync`; it still passes `-Check`, and that class is not one of the six.

Assumptions: the new `launch-after-710.fix.csv` / `.by-test.csv` pair is the durable record of the post-restore Fix run, since the counter never writes over a measured file; its “Fix 74 matches the 73-case run” claim comes from both files. The other five classes’ green and their launch figures remain those of the recorded `b5b2c02b` run, as the person asked. The comment-only edit to `PersonStepRunnerTests.cs` was compiled by that same counted build; the audit edits that followed it changed Markdown only.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R6-25","answer":"Fixed","because":"PersonStepRunnerTests.cs:16-19 now limits real git to the commit, its trailers or a held file, and says the clock test reads the record file it wrote on the seeded store.","duplicateOf":null},{"id":"R6-26","answer":"Fixed","because":"launch-after-710.audit.md:93 now reads \u0027runs plan and edit; the fix\u0027s earlier steps seeded\u0027, matching AgentStepRunnerRunAsyncAskedAgainTests.cs:292-313.","duplicateOf":null},{"id":"R6-27","answer":"Fixed","because":"Ran the whole Fix class with the counter and -Check at 8d3b61e5 on a quiet machine: 8 passed, 74 launches, 9.9 s; launch-after-710.audit.md:28-33 records it, and the restored RunAsync_EditAfterAPlanReview_OffersNoFindingButtons has 0 launches in launch-after-710.fix.by-test.csv:16.","duplicateOf":null},{"id":"R6-28","answer":"Fixed","because":"launch-after-710.audit.md:18-20 now says Cases after counts the restored test while the launch and seconds columns come from the 73-case counted run.","duplicateOf":null},{"id":"R6-29","answer":"Fixed","because":"launch-after-710.audit.md:155 now uses the em dash for the seeded second-reviewer row\u0027s empty floor.","duplicateOf":null}]}
-->
