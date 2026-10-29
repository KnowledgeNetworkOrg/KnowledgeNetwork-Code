**Must fix**

- None (the review lists none).

**Optional**

- **R2-8** — fixed: `src/tests/launch-after-710.audit.md:24-32` now reconciles the card's 42 in both units — 42 of the 73 cases run without real git, 37 methods (35 seeded: 14 asked-again, 4 Fix, 9 Check, 1 second reviewer, 6 Session, 1 Person, plus 2 with no repository), and the 35 seeded methods carry 40 cases. It records that the card's per-class column (48) is not that total and mixes methods with cases, and names the 26 methods (31 cases) that stayed real, per class, each with its artifact in its row.

**Nit**

- **R2-9** — fixed: `src/tests/launch-after-710.audit.md:18-22` separates the two counts: 493 against the card's 477 is the whole 16-launch difference, and 73-vs-75 cases is a separate sentence caused by the two Fix mapping methods sent back to #658.
- **R2-10** — fixed: `src/tests/launch-after-710.audit.md:178-181` records that Fix and Asked-again no longer call `BeforeTheFixAsync`, that the helper survives at `AgentStepRunnerTestsBase.cs:175`, and that its one remaining call is `AgentStepRunnerRunAsyncThreadTests.cs:94`, outside the six and outside How 2's scope.

**From the person's answer ("lets run it")**

- The planted-bug exercise was run and recorded already: `src/tests/launch-after-710.audit.md:160-176` has the six bugs with their named tests and red messages, plus the green run after the last revert; the final tree carries no production edit.

Assumptions: only a Markdown audit changed, so there was no build or test to run for it; the launch figures and green claims stay those measured and recorded in the audit and CSVs.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R2-8","answer":"Fixed","because":"src/tests/launch-after-710.audit.md:24-32 now reconciles the 42 in both units: 42 of the 73 cases run without real git, 37 methods (35 seeded: 14\u002B4\u002B9\u002B1\u002B6\u002B1, plus 2 with no repository), the 35 seeded methods carrying 40 cases; it says the card\u0027s per-class column (48) is not that total and mixes methods and cases, and names the 26 methods (31 cases) kept real per class, each with its artifact named in its row.","duplicateOf":null},{"id":"R2-9","answer":"Fixed","because":"src/tests/launch-after-710.audit.md:18-22 now separates the two: 493 against the card\u0027s 477 is the whole 16-launch difference, and the 73-vs-75 case count is its own sentence, caused by the two Fix mapping methods sent back to #658.","duplicateOf":null},{"id":"R2-10","answer":"Fixed","because":"src/tests/launch-after-710.audit.md:178-181 records that Fix and Asked-again no longer call BeforeTheFixAsync, that the helper survives at AgentStepRunnerTestsBase.cs:175, and that its one call is AgentStepRunnerRunAsyncThreadTests.cs:94, outside the six, so the Done-when line is answered for the two classes How 2 scopes it to.","duplicateOf":null}]}
-->
