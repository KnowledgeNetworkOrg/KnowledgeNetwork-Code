Failures:
- KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_RunWithAPullRequest_ReopensIt
- KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_FailedFixTheReviewLoopAdded_KeepsItsOriginAndRound

Commands:
- `dotnet build src/KnowledgeNetwork.sln` — succeeded
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests` — first attempt timed out (15 min), incomplete
- `npm ci` (src/frontend) — succeeded (lockfile unchanged)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests --no-build` — completed: 2695 passed, 8 skipped, 2 failed
- `dotnet test ... --filter "FullyQualifiedName~RetryAsync_RunWithAPullRequest_ReopensIt"` — passed alone
- `dotnet test ... --filter "FullyQualifiedName~RetryAsync_FailedFixTheReviewLoopAdded_KeepsItsOriginAndRound"` — passed alone
- `dotnet test ... --filter "FullyQualifiedName~BothReviewers|FullyQualifiedName~SecondReviewer"` — 94 passed
- `npm test` (src/frontend) — 89 passed
- `npm run build` (src/frontend) — succeeded

Left out: the real-agent tests, which need `KN_RUN_AGENT_TESTS=1` and spend allowance (8 skipped); and `npm run test:browser`, which needs Chromium/Firefox installed and runs a preview server outside the plan's commands.

Verify: ran — failed: the full backend suite had two RetryAsync timeouts ("The run never settled."), both passing when rerun alone; the reviewer-pick/second-reviewer behaviour tests and frontend tests passed.

<!-- kncode-findings
{"reports":[{"id":"C0-1","raisedAgain":false,"bucket":"MustFix","what":"Full backend suite failed: RetryAsync_RunWithAPullRequest_ReopensIt timed out in WaitForEnd with System.TimeoutException \u0022The run never settled.\u0022 (14 s). It passed when rerun alone (5 s).","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.RetryAsync.cs","line":720,"breaks":null,"failure":"KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_RunWithAPullRequest_ReopensIt"},{"id":"C0-2","raisedAgain":false,"bucket":"MustFix","what":"Full backend suite failed: RetryAsync_FailedFixTheReviewLoopAdded_KeepsItsOriginAndRound timed out in WaitForEnd with System.TimeoutException \u0022The run never settled.\u0022 (9 s). It passed when rerun alone (5 s).","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.RetryAsync.cs","line":426,"breaks":null,"failure":"KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_FailedFixTheReviewLoopAdded_KeepsItsOriginAndRound"}],"answers":[]}
-->
