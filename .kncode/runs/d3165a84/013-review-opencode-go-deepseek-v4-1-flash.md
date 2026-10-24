Must fix:
none

Optional:
none

Nit:
1. `docs/ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md:18` — the "In short" bullet still says "the second on a different model" with no mark; the addendum's same-model allowance is recorded only under §4, so the summary remains unqualified.

Verified: `RefuseSameReviewers` and `AnotherModelCanRun` are gone, `StartAsync` stores the second pick as named, the rewritten picks tests pass, and `AgentStepRunnerTests.RunAsyncSecondReviewerSharingItsPartnersAgentAndModel_IsStillAskedWithTheSecondReviewPrompt` shows a same-model Second-role step still gets the second-review prompt. Targeted backend tests (6 + 6) and the frontend suite (89) pass. R0-3 and R0-4 are present in the code as answered.

Assumptions: I treated the two `RetryAsync` full-suite timeouts as the flaky causes the person told us to move on from, and verified the implementation with targeted suites plus the frontend suite instead of rerunning the full backend suite.

<!-- kncode-findings
{"reports":[{"id":"R2-5","raisedAgain":false,"bucket":"Nit","what":"The ADR\u0027s \u0022In short\u0022 summary still says \u0022the second on a different model\u0022 and carries no mark. The addendum\u0027s narrowing \u2014 that a person may choose the same agent and model, told apart by role \u2014 is recorded only under \u00A74, so a reader of the summary alone still gets the old absolute rule.","file":"docs/ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md","line":18,"breaks":"Card \u0022Decision record\u0022 records the same-model allowance in ADR-013; the summary bullet remains unqualified. Wording only.","failure":null}],"answers":[]}
-->
