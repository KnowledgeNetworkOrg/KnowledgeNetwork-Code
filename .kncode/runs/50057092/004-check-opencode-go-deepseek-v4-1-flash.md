**Failures:**
- `KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination.RunCoordinatorRetryAsyncTests.RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt` — failed in all 25 runs (5 batches × 5), ~5m30s each: `Run aaaaaaaa was not where the test waits for it within 00:02:00: Idle, at Decide (Waiting)`. Passes alone in 12s.
- `KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination.RunCoordinatorRetryAsyncTests.RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime` — failed in 3 of 25 runs (batch 2), ~5m15s each: `... within 00:02:00: Working, at Land (Running)`.

Both are the shared two-minute `TestWaits.StuckAfter` give-up expiring under five-suite load, not a port or temp-folder collision.

**Commands:**
- `dotnet build src/KnowledgeNetwork.sln --nologo` — succeeded, 0 warnings
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests --nologo` — 2457 passed
- `dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests --nologo` — 956 passed, 10 skipped
- `npm ci` (in `src/frontend`) — package-lock.json unchanged
- `npm run build`, `npm run lint`, `npm test` (in `src/frontend`) — 123 passed, lint clean
- `npm run test:browser` — 270 passed (Chromium + Firefox)
- `powershell -File src/tests/five-at-once.ps1 -Runs 5 -Results src/tests/TestResults/five-at-once-1` … `-5` — all five batches: `5 runs … 5 failed`
- `powershell -File src/tests/count-git-launches.ps1 -Check src/tests/test-launch-exceptions.csv` — 956 passed, 10 skipped, every counted test within its allowance (CPU 1.2% quiet)
- Held all ten port-block lock files, then `dotnet test … --filter FullyQualifiedName~AddressProbeTests` — `Test resource collision: no free port block in 20000-20099 …`
- Pointed `KN_TEST_TEMP_ROOT` at a file and ran `--filter FullyQualifiedName~ProcessRunnerTests` — `Test resource collision: no throwaway folder could be made under … KN_TEST_TEMP_ROOT names …`

Left out: the real-agent integration tests (`KN_RUN_AGENT_TESTS=1`), which need a credential and are opt-in; the parked `code-analysis/` analysers, which have no tests by design; and nothing else.

**Verify:** ran — failed. Every batch of the five-at-once check reported `5 runs … 5 failed`, with the two give-up failures above. The collision half of the check holds: a held port block and a bad temp root both produce a `Test resource collision:` message naming the block range/lock folder or the root and variable. The streaming test (`StreamingProcessRunnerTests`) passed in all 25 runs and in the counted run, and the five-at-once runs left no `%TEMP%\kn-tests\five-at-once-*` folders behind. Also noticed: `five-at-once.ps1` prints the same elapsed time for every run (e.g. `1,980.7 s` five times), because each `Elapsed` is computed after all runs have exited.

<!-- kncode-findings
{"reports":[{"id":"C0-1","raisedAgain":false,"bucket":"MustFix","what":"RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt timed out in all 25 runs of the five-at-once check (5 batches of 5). Each run failed after about 5m30s with \u0022Run aaaaaaaa was not where the test waits for it within 00:02:00: Idle, at Decide (Waiting): This run changed locked files: CLAUDE.md\u0022 \u2014 the shared TestWaits.StuckAfter give-up fires while five suites share the machine. The same test passes alone in 12s, so the five-at-once expectation of no failures is not met.","file":"src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorRetryAsyncTests.cs","line":1430,"breaks":"Five full suites started together pass, five times in a row","failure":"RetryAsync_ALaterFailedStep_LeavesAnEarlierHeldFileAndLandStillHoldsIt"},{"id":"C0-2","raisedAgain":false,"bucket":"MustFix","what":"RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime failed after about 5m15s in 3 of the 25 runs of the five-at-once check (batch 2, runs 1, 2 and 4), with \u0022Run aaaaaaaa was not where the test waits for it within 00:02:00: Working, at Land (Running)\u0022 \u2014 again the two-minute test give-up firing under load, not a port or temp-folder collision.","file":"src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorRetryAsyncTests.cs","line":1170,"breaks":"Five full suites started together pass, five times in a row","failure":"RetryAsync_RetryCommitFails_PutsTheFilesBackAndRetriesCleanlyNextTime"}],"answers":[]}
-->
