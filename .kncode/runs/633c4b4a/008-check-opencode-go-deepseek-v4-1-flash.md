Failures:
- `KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning.AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort` — TimeoutException at line 72 in the full suite; passes alone in 6 s (load-sensitive flake; person at pause 5 directed leaving it for a separate card).

Commands run:
- `dotnet build src/KnowledgeNetwork.sln` — passed (3 warnings, 0 errors)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests --no-build` — passed (1665)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests --no-build` — failed (1 flaky timeout; 1232 passed, 8 skipped)
- `dotnet test … --filter "FullyQualifiedName~AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort"` — passed (1, 6 s)
- `npm ci`, `npm run build`, `npm run lint`, `npm test` — passed (99 tests)
- `npm run test:browser` — passed (222)

Left out: the real-agent integration tests skipped unless `KN_RUN_AGENT_TESTS=1` (they spend real allowance); nothing else.

Verify: ran — failed: the integration suite hit the known flaky `AgentStepRunnerRunAsyncLimitsTests` timeout; the by-hand owner scenario (real GitHub branch deletion, board page, merge notice) was not run because it needs the running tool, a real GitHub account and a person.

<!-- kncode-findings
{"reports":[{"id":"C0-1","raisedAgain":true,"bucket":"MustFix","what":"In the full integration run this test fails with System.TimeoutException at line 72; run alone it passes in 6 s, so it is load-sensitive and flaky rather than a fault in this card\u0027s change. The person at pause 5 directed leaving such tests alone and putting them on a separate card, so it is reported unfixed here.","file":"src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/StepRunning/AgentStepRunnerRunAsyncLimitsTests.cs","line":72,"breaks":"The integration suite must fully pass; this test times out under full-suite load.","failure":"KnowledgeNetwork.Orchestration.IntegrationTests.Runs.StepRunning.AgentStepRunnerRunAsyncLimitsTests.RunAsync_AgentTakesLongerThanTheLimit_IsNotCutShort"}],"answers":[]}
-->
