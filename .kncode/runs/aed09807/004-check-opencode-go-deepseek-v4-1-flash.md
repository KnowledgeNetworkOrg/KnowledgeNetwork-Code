Failures:
- `KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_CancelledDecision_WaitsForAnAnswerAgain` — timed out in the full parallel suite (`WaitUntil`, "The run never settled."), passed alone.
- `KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo` — same full-suite timeout, passed alone.
- `KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt` — same full-suite timeout in two runs, passed alone three times and with all 541 `RunCoordinatorTests`.

Commands:
- `dotnet build src/KnowledgeNetwork.sln` — succeeded (0 errors, 4 pre-existing-looking warnings)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests` — ran three times; each full run had 1, 2, then 1 retry-test timeouts (2655–2656 passed, 8 skipped)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests --filter "FullyQualifiedName~…RetryAsync…"` — each failing test passed on its own
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests --filter "FullyQualifiedName~…RunCoordinatorTests"` — 541/541 passed
- `npm ci` (from `src/frontend`) — passed
- `npm run build` — passed
- `npm run lint` — passed
- `npm test` — 88/88 passed
- `npm run test:browser` — 212/212 passed

Left out: the 8 tests the suite itself skips because they need a real Claude/opencode CLI (opt-in); all suites otherwise ran.

Verify: ran — failed: the whole C# suite is not reliably green (three full-suite runs each timed out in `RunCoordinatorTests.WaitUntil`), while build, frontend build/lint/unit/browser, and the failing tests alone and as the whole 541-test `RunCoordinatorTests` class pass. The manual "run the built app" walk-through was not run — it needs a person and a running app, which this step may not start.

<!-- kncode-findings
{"reports":[{"id":"C0-1","raisedAgain":false,"bucket":"MustFix","what":"Times out in the full parallel suite with System.TimeoutException \u0022The run never settled.\u0022 from RunCoordinatorTests.WaitUntil; the same test passes on its own and all 541 RunCoordinatorTests pass together, so the failure is a timing flake under load rather than a deterministic assertion failure.","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.cs","line":456,"breaks":"Done when: dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests passes.","failure":"KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_CancelledDecision_WaitsForAnAnswerAgain"},{"id":"C0-2","raisedAgain":false,"bucket":"MustFix","what":"Times out in the full parallel suite with System.TimeoutException \u0022The run never settled.\u0022 from RunCoordinatorTests.WaitUntil; the same test passes on its own and all 541 RunCoordinatorTests pass together, so the failure is a timing flake under load rather than a deterministic assertion failure.","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.cs","line":456,"breaks":"Done when: dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests passes.","failure":"KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_FailedEdit_GoesBackToItsStartingPointAsAttemptTwo"},{"id":"C0-3","raisedAgain":false,"bucket":"MustFix","what":"Times out in the full parallel suite with System.TimeoutException \u0022The run never settled.\u0022 from RunCoordinatorTests.WaitUntil; the same test passes on its own three times in a row and all 541 RunCoordinatorTests pass together, so the failure is a timing flake under load rather than a deterministic assertion failure.","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.cs","line":456,"breaks":"Done when: dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests passes.","failure":"KnowledgeNetwork.Orchestration.Tests.Runs.Coordination.RunCoordinatorTests.RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt"}],"answers":[]}
-->
