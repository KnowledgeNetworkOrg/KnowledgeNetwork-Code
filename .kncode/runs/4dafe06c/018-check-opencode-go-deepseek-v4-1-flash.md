Failures: none

Commands ran (all passed):
- `dotnet build src/KnowledgeNetwork.sln` — build succeeded
- `dotnet build code-analysis/KnowledgeNetwork.AnalysisTester` — build succeeded (parked analysers, no tests)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests` — 1774 passed
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests` — 1268 passed, 8 skipped, 9m39s
- `npm ci`
- `npm run build` (frontend)
- `npm test` (frontend) — 108 passed
- `npm run test:browser` — 238 passed
- seeded `%TEMP%\kn-tests\kn-verify-old-657` and `%TEMP%\kn-merge-verify-657` (2 days old)
- `powershell -NoProfile -ExecutionPolicy Bypass -File clean-test-folders.ps1` — dry run

The integration run printed "Test folder left behind ... kn-judge-... (runs.db in use)" diagnostics during the run; all those kn-judge folders are gone now, and no test failed. As the gate asks, they are listed here rather than treated as a Must fix.

Left out: the 8 integration tests that launch a real agent, which need `KN_RUN_AGENT_TESTS=1` and spend real allowance; the parked analysers have no tests (deleted 2026-09-06).

Verify: ran — passed. The build and both suites passed; the dry-run script listed the seeded folder (`kn-tests\kn-verify-old-657`, 1 B) in its 38,000-folder/459 MB report, did not list the `kn-merge-` folder, deleted nothing, and both seeded folders still exist. The plan's end-to-end check needed no browser, person or service.