Failures:
- MUST_FIX — `src/tests/KnowledgeNetwork.Orchestration.TestSupport/Files/TempFolder.cs:53`: the full suites left two new folders in `%TEMP%\kn-tests` that were not there before — `kn-record-h3s1d2fj.kbg` (unit suite) and `kn-coordinator-bzq4lj0a.0q1` (integration suite). Both were reported as `runs.db` still in use after the five retries. Count: 86 before (64 `kn-pretend-`, 22 `kn-record-`) → 88 after.

Commands:
- `dotnet build src/KnowledgeNetwork.sln` — succeeded (3 existing warnings, 0 errors)
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests` — 1774 passed
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests` — 1268 passed, 8 skipped
- `npm run build` (in `src/frontend`) — passed
- `npm test` (in `src/frontend`) — 108 passed
- `npm run test:browser` (in `src/frontend`) — 238 passed (Chromium and Firefox)
- `powershell -NoProfile -ExecutionPolicy Bypass -File clean-test-folders.ps1` — dry run

Left out: the real-agent integration facts (8 skipped), because they need the opt-in `KN_RUN_AGENT_TESTS=1` and spend real allowance; the parked `code-analysis/` projects have no test suite. No lockfile changed.

The script dry run reported `37999 folder(s), 459.0 MB in total, older than 2026-10-24 15:45`, then `Dry run: nothing deleted. Pass -Delete to remove them.` It listed no `kn-merge-`, `kn-step-`, `kn-pr-` or `kn-aside-` item. No seed folders were created, per gate answer 16.2.

Verify: ran — passed. The build, both suites and the script dry run succeeded; the plan's seed-folder part was not run because the person directed no folders in the real `%TEMP%`. The gate's "no new folders" condition failed with the two new folders above.

<!-- kncode-findings
{"reports":[{"id":"C2-12","raisedAgain":false,"bucket":"MustFix","what":"The full suites left two new folders in %TEMP%\\kn-tests that were not there before: kn-record-h3s1d2fj.kbg (from the unit suite) and kn-coordinator-bzq4lj0a.0q1 (from the integration suite). Both were reported as \u0022Test folder left behind ... The process cannot access the file \u0027runs.db\u0027 because it is being used by another process.\u0022 after the five retries, so TempFolder gives up and returns. Count went from 86 folders before the suites (64 kn-pretend-, 22 kn-record-) to 88 after. The suite runs also printed about 60 other transient \u0022left behind\u0022 diagnostics for kn-judge-* folders that were gone by the final count.","file":"src/tests/KnowledgeNetwork.Orchestration.TestSupport/Files/TempFolder.cs","line":53,"breaks":"Gate answer 16.1: the full suites must add no new folders under %TEMP%\\kn-tests, and any new folder must be reported as a finding.","failure":"Test folder left behind: kn-record-h3s1d2fj.kbg and kn-coordinator-bzq4lj0a.0q1 (full unit and integration suites)"}],"answers":[]}
-->
