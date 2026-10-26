1. Re-check the four files against main: confirm the 100 method names, record a fresh per-class test count and git-launch count, and set up `subst Q:` for the long-path test runs.
2. In `AgentStepRunner.cs`, change only `ButtonsFor`, `PressesCount`, `Subject` and `Answered` from `private` to `internal`; add the single word `partial` to the `AgentStepRunnerTests` class line.
3. Add `ReplyJudgeTests` rows for `FlagOf`, `NoProgressIn`, `Judge` and `WithUnnamedFailure`, each theory row asserting the judgement’s three fields; add `WatchedAgentTests` rows for `ThenAsked`.
4. Add `StepSentenceTests` rows for every non-Fix `Explain` branch, including all 11 + 4 Verify wordings, last-Verify-wins, next-line words, next-numbered-item exclusion, second-ask, timeout, allowance, start failure and generic failure.
5. Add `AgentStepRunnerTests.Rules.cs` rows for `ButtonsFor` over every role with/without loop ownership, `ButtonSets.Offered`, `PressesCount`, `Subject` and `Answered`; add `StepButtonsTests.cs` only for the missing BLOCKED-then-FAIL line-clearing row.
6. Add `StepInstructionsTests.Steps.cs` rows for the plan/no-plan/older-plan/diff/earlier-Edit/no-previous-commit prompt rules, using the existing scripted `IStepCommits` `Scenario`.
7. Fold the four integration files: delete or move duplicated rule tests, merge same-setup variants into `[Theory]` rows over step/outcome, keep the named guards, call-site and wiring tests, slim their setup, and move the Blocked/Review commit-subject checks onto kept commit tests.
8. Record every removed test name with its covering row, produce the 100-row audit table for the tool to post as the PR comment, then plant each required bug (`VerifyOf` first line, `NoProgressIn` anywhere, `ButtonsFor` Review findings outside the loop, dropped `reviewBefore`) plus the optional call-site bugs, capture the red tests, restore each, and rerun green.
9. Measure after: per-class and total test counts, git launches for the four classes via `count-git-launches.ps1`, and confirm no out-of-scope file changed.

Files: `src/backend/KnowledgeNetwork.Orchestration/Runs/StepRunning/AgentStepRunner.cs`; `src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Runs/StepRunning/AgentStepRunnerRunAsyncCheckTests.cs`, `AgentStepRunnerRunAsyncReviewTests.cs`, `AgentStepRunnerRunAsyncEditTests.cs`, `AgentStepRunnerRunAsyncAskedAgainTests.cs`; `src/tests/KnowledgeNetwork.Orchestration.UnitTests/Runs/StepRunning/ReplyJudgeTests.cs`, `AgentStepRunnerTests.cs` (class line only), `StepSentenceTests.cs` (new), `AgentStepRunnerTests.Rules.cs` (new), `WatchedAgentTests.cs` (new), `StepInstructionsTests.Steps.cs` (new); `src/tests/KnowledgeNetwork.Orchestration.UnitTests/Buttons/StepButtonsTests.cs` (new, because the covering row is missing).

Out of scope: `AgentStepRunnerRunAsyncFixTests.cs`, `AgentStepRunnerRunAsyncLockedFilesTests.cs`, every other file under `IntegrationTests/Runs/StepRunning/` not named above, #651’s `StepInstructionsTests.Fix.cs` / `ReplyJudgeTests.Fix.cs` / `StepSentenceTests.Fix.cs`, the class line of `ReplyJudgeTests.cs`, the existing Buttons tests (`VerdictButtonTests.cs`, `ButtonServerTests.cs`), the main `StepInstructionsTests.cs`, the rest of `AgentStepRunnerTests.cs`, `AgentStepRunnerTestsBase*.cs`, anything under `IntegrationTests/Support` or TestSupport, and `CONTRIBUTING.md`; also no new fake, no default move to `InMemoryStepCommits`, and nothing else changed in `AgentStepRunner.cs`.

Verify: From `Q:\`, both suites are green, the four audited classes launch well under the 2,426-git baseline in `count-git-launches.ps1`, and the PR comment’s audit table has all 100 rows with a named covering test for every removed test.
```
subst Q: "C:\Users\ysz10\AppData\Local\KnowledgeNetwork-Code\workspaces\runs\652-19096fa2"
rem run the following from Q:\
dotnet build src/KnowledgeNetwork.sln
dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests
dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 -Against src/tests/launch-baseline.csv
subst Q: /D
```

Assumptions: the 2,426-launch baseline is re-measured on this main before edits and the card’s names are re-checked first; `ButtonServerTests.Answer_CheckPressesTwice_KeepsTheLast` does not assert a BLOCKED line is dropped by a later press, so `StepButtonsTests.cs` is added and the existing Buttons tests stay untouched; unlisted integration tests whose sole key check has no covering row are kept or slimmed under “if none does, keep it”; “test count” is reported both for each of the four classes and for the whole suite; the tool, not this run, posts the audit table and removed-test list as a PR comment.