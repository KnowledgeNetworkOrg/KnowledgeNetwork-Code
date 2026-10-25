Failures:
- `KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning.AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort` — timeout at `AgentStepRunnerRunAsyncLimitsTests.cs:72` in both full-suite runs; passes alone (662 ms) and in its whole `StepRunning` namespace (298 tests passed), so it is load/timing-sensitive.

Commands run:
- `dotnet build src/KnowledgeNetwork.sln` — succeeded (3 warnings, 0 errors)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests` — passed, 1665/1665
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests` — failed, 1232 passed, 8 skipped, 1 failed (the test above); re-run gave the same single failure
- `dotnet test … --filter "FullyQualifiedName~AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort"` — passed
- `dotnet test … --filter "FullyQualifiedName~IntegrationTests.Runs.StepRunning"` — passed, 297 passed, 1 skipped
- `npm ci` (frontend) — succeeded, lockfile unchanged
- `npm run build` — passed
- `npm run lint` — passed
- `npm test` — passed, 99/99
- `npm run test:browser` — passed, 222/222 (Chromium and Firefox)

Left out: the real-agent integration tests (8), which need `KN_RUN_AGENT_TESTS=1` and spend allowance; the `code-analysis/` projects, which the README says are parked, outside the solution, and have no tests; and the manual owner steps in "Done when" (a real GitHub board/branch), which need the owner's computer and live GitHub.

Verify: ran — failed: the integration suite's `RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort` timed out in the full-suite run (all other commands on the Verify list passed).

<!-- kncode-findings
{"reports":[{"id":"C0-1","raisedAgain":false,"bucket":"MustFix","what":"The full integration suite fails this test with System.TimeoutException at AgentStepRunnerRunAsyncLimitsTests.cs:72 (the 10-second WaitAsync is exceeded). It failed on both full-suite runs (20 s and 26 s) while passing when run alone (662 ms) and when its whole StepRunning namespace was run (298 tests passed), so it looks timing/load-sensitive rather than caused by this card\u0027s edit.","file":"src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/StepRunning/AgentStepRunnerRunAsyncLimitsTests.cs","line":72,"breaks":null,"failure":"KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning.AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort"}],"answers":[]}
-->
