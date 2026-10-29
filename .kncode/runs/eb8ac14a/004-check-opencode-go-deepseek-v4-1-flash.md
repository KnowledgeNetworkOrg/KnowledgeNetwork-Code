## 1. Failures

- `KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination.RunCoordinatorRetryAsyncTests.RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack` — failed in the full integration run: `Shouldly... Run aaaaaaaa was not where the test waits for it within 00:02:00: Idle, at Land (Waiting)`. Passed alone in 5 s on rerun, so it is a load-related flake, not one of the six #710 classes; reported as MUST_FIX because the suite run exited 1.

## 2. Commands run

```
dotnet build src/KnowledgeNetwork.sln
dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests --no-build
dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests --no-build
dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests --no-build --filter "FullyQualifiedName~RunCoordinatorRetryAsyncTests.RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack"
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 -Filter "FullyQualifiedName~AgentStepRunnerRunAsyncAskedAgainTests|FullyQualifiedName~AgentStepRunnerRunAsyncFixTests|FullyQualifiedName~AgentStepRunnerRunAsyncCheckTests|FullyQualifiedName~AgentStepRunnerRunAsyncSecondReviewerTests|FullyQualifiedName~AgentStepRunnerRunAsyncSessionTests|FullyQualifiedName~PersonStepRunnerTests" -Csv <temp>\launch-recheck-710.csv -PerTest <temp>\launch-recheck-710.by-test.csv -Against src/tests/launch-before-710.csv -Check src/tests/test-launch-exceptions.csv -NotQuiet
dotnet build code-analysis/KnowledgeNetwork.AnalysisTester
npm ci  (in src/frontend)
npm run build  (in src/frontend)
npm test  (in src/frontend)
npm run test:browser  (in src/frontend)
```

Results: solution build and parked-analyser build succeeded; unit tests 2,457 passed; frontend build succeeded; Vitest 123 passed; Playwright 270 passed; the six #710 classes 73/73 passed with **661 git launches (from 1,896)** and every counted test within its allowance (13 tests over 20, each with an exception row). `package-lock.json` was not modified.

Left out:
- The real-agent integration tests (10 skipped), which need the opt-in `KN_RUN_AGENT_TESTS=1` and spend real agent allowance.
- The plan's two CSV command lines exactly as written: `launch-before-710.csv` and `launch-after-710.csv` already exist, and `count-git-launches.ps1` deliberately refuses to overwrite a measured file (the literal commands exit 1 before running). I ran the check once with fresh output paths in `%TEMP%` and compared against the recorded `launch-before-710.csv`.
- The planted-bug red/green exercise: it requires editing production files to plant and revert six bugs, which this step forbids.

## 3. Verify

Verify: ran — passed for the build, unit, frontend and six-class checks and for the launch/allowance check (661 launches against 1,896, all allowances green, audit rows cover all 63 counted methods); the full integration suite failed the one coordinator test named above; the two CSV lines were re-pointed to fresh files because the recorded ones are never overwritten; the planted-bug red/green item was not run — it needs edits this step forbids.

<!-- kncode-findings
{"reports":[{"id":"C0-1","raisedAgain":false,"bucket":"MustFix","what":"The full integration suite is not green: RunCoordinatorRetryAsyncTests.RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack timed out after 2 minutes waiting for the run to leave Idle at Land (Waiting). It passed alone in 5 s on rerun, so it looks like a load-related flake in the wait, but the suite run failed.","file":"src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/Coordination/RunCoordinatorRetryAsyncTests.cs","line":228,"breaks":"A full \u0060dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests\u0060 run exits 1; the six classes under #710 are not the cause and were green inside the same run.","failure":"KnowledgeNetwork.Orchestration.IntegrationTests.Runs.Coordination.RunCoordinatorRetryAsyncTests.RetryAsync_InterruptedEditWithAnUncommittedFile_CommitsItBeforeGoingBack"}],"answers":[]}
-->
