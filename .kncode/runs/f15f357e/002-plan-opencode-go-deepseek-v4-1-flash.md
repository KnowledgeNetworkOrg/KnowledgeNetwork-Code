1. Add `Buttons/VerdictButton.cs`, `Buttons/StepButtons.cs`, and `Buttons/ButtonServer.cs` (with a nested `ButtonReply`) and register `ButtonServer` as a singleton.
2. Add `ButtonsController` at `buttons/{token}/mcp` (POST answers, GET 405, DELETE 200) and a separate every-start `ApplicationStarted` registration in `Program.cs` that sets the engine address.
3. Add `ButtonsAddress` to `AgentRunRequest`; pass it to Claude Code as inline `--mcp-config` plus `ENABLE_TOOL_SEARCH=false`, and to opencode as an `mcp.kncode` remote entry.
4. Rewrite `AgentPrompts.Review` to ask for the press, forbid writing the verdict, remove the old first item and renumber the rest, and update its remark.
5. In `AgentStepRunner`, open and close the Review’s buttons around `WatchAsync`, pass the address through `AgentWatch`, fail a Review with no press, and use the pressed verdict in `ReplyJudge.Judge`, `StepSentence.Explain`, and `AgentStepResult.Verdict`.
6. Persist the verdict: add `ReviewVerdict` to `RunStep`, add the trailing `Recording` parameter and coordinator calls, round-trip and clear it in `SqliteRunStore`.
7. Make `PullRequestWords` head the reviewer section from the stored verdict and quote the reply as prose; pass the stored verdict into `RunBlock.Write`; delete `ReviewReply.cs`, its tests, and `StepReply.WithoutSurroundingMarks`.
8. Add the dated notes to `STEP_MOVES_SPEC.md` (A3, B8, recovery) and `RUN_STORE_DESIGN.md` (§5, §13).
9. Add test helpers: `ButtonListener`, `ScriptedAgent.Reviewing`, the runner builder’s default/with/without `ButtonServer`, and the `Buttons/` test area in `TestRulesTests`.
10. Add `VerdictButtonTests` and `ButtonServerTests`; update the Claude, opencode, and prompt tests and the Review approved text.
11. Update every existing Review test to press and to store/assert verdicts, add the new Review, pull-request, coordinator, and SQLite tests, and regenerate the affected approved snapshots.
12. Add the two real-agent button tests.
13. Run the build, test suite, frontend checks, and the manual engine route check.

Files: `src/backend/KnowledgeNetwork.Orchestration/Buttons/VerdictButton.cs` (new), `Buttons/StepButtons.cs` (new), `Buttons/ButtonServer.cs` (new), `OrchestrationServiceCollectionExtensions.cs`, `Agents/AgentHarness.cs`, `Agents/ClaudeCodeHarness.cs`, `Agents/OpencodeHarness.cs`, `Agents/OpencodeConfig.cs`, `Agents/AgentPrompts.cs`, `Runs/StepRunning/AgentStepRunner.cs`, `Runs/StepRunning/AgentWatch.cs`, `Runs/StepRunning/ReplyJudge.cs`, `Runs/StepRunning/StepSentence.cs`, `Runs/RunModel/RunModels.cs`, `Runs/RunModel/RunEdits.cs`, `Runs/Storage/SqliteRunStore.cs`, `Runs/PullRequestText/PullRequestWords.cs`, `Runs/PullRequestText/RunBlock.cs`, `Runs/Coordination/RunWalking.cs`, `Runs/RunModel/ReviewReply.cs` (delete), `Runs/RunModel/StepReply.cs`, `src/backend/KnowledgeNetwork.Api/Controllers/ButtonsController.cs` (new), `src/backend/KnowledgeNetwork.Api/Program.cs`, `docs/STEP_MOVES_SPEC.md`, `docs/RUN_STORE_DESIGN.md`, `src/tests/KnowledgeNetwork.Orchestration.Tests/Buttons/VerdictButtonTests.cs` (new), `Buttons/ButtonServerTests.cs` (new), `Support/Fakes/ButtonListener.cs` (new), `Support/Fakes/ScriptedAgent.cs`, `Support/Builders/AgentStepRunnerBuilder.cs`, `TestRulesTests.cs`, `Agents/ClaudeCodeHarnessTests.cs`, `Agents/OpencodeHarnessTests.cs`, `Agents/AgentPromptsTests.cs`, `Agents/AgentPromptsTests.For_EachPrompt_MatchesApprovedText.Review.approved.txt`, `Runs/StepRunning/AgentStepRunnerTests.cs`, `Runs/StepRunning/AgentStepRunnerTests.RunAsyncReview.cs`, `Runs/StepRunning/AgentStepRunnerTests.RunAsyncThread.cs`, `Runs/StepRunning/LandingStepTests.cs`, `Runs/Coordination/RunCoordinatorTests.StartAsyncReviewLoop.cs`, `Runs/Storage/SqliteRunStoreTests.cs`, `Runs/PullRequestText/PullRequestWordsTests.cs`, the affected `PullRequestWordsTests.BodyAsync_EachKindOfRun_MatchesApprovedText.*.approved.txt` snapshots, and `Runs/RunModel/ReviewReplyTests.cs` (delete).

Out of scope: keeping the person’s own agent setup out of runs (#439), a Check’s presses and the “report a finding” button (#213, #420), stuck-flag buttons, conflict-judge buttons (#432), recording findings as presses, asking the agent again when it did not press, changing `Runs/LoopRules.cs`, and every locked file not named by this card.

Verify: start the engine with a plain `dotnet run --project src/backend/KnowledgeNetwork.Api`, POST an `initialize` message to `http://localhost:5000/buttons/0/mcp` and observe the controller’s 404 for an unknown token, then run a real Review and observe the engine log’s “pressed submit_verdict” line and a pull-request reviewer heading matching the press.
```
dotnet build src/KnowledgeNetwork.sln
dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests
```
Then from `src/frontend`:
```
npm ci
npm run build
npm run lint
```

Assumptions: use the review comment’s preferred stored field name `ReviewVerdict` rather than the card’s `Verdict`; place `ButtonReply` as a nested type so the `Buttons/` folder keeps its three files; make `EngineAddress` an instance property set through the registered singleton; make `OpencodeConfig.Content`’s new parameter optional so existing callers stay valid; use the current subfolder paths because the card’s paths and line numbers are stale; #369 and #439 are already merged in this checkout.