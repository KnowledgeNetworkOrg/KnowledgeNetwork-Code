1. **Request and harnesses.** Add an optional `ResumeSessionId` to `AgentRunRequest` (`AgentHarness.cs`).
   - `ClaudeCodeHarness` adds `--resume <id>` and `OpencodeHarness` adds `--session <id>`. Everything else about the launch stays as it is, including the buttons address.
   - Update both harnesses' comments to match.
2. **Watch.** `AgentWatch.WatchAsync` takes an optional `resumeSessionId` and `timeout`, and passes them into the `AgentRunRequest`. It already publishes each event under the same run, position and step, so the second run's events reach the live feed.
3. **Merge in `WatchedAgent`.**
   - Add `AskedAgain` and a merge of the two runs.
   - The merge keeps the first run's `Message`, `SessionId` and `Model`, and takes the second run's `Outcome`.
   - It adds duration, turns, dollars, refusals and usage. Usage is summed field by field, and a field both runs left null stays null. `AllowanceUsed` is not summed; it takes the later reading.
4. **The ask, in `AgentStepRunner.RunAsync`.** Replace the lone `watch.WatchAsync` call inside the existing `try` with a helper. That keeps the buttons open and the reviewer isolation in place for both runs, and the `finally` still reads the presses and disposes.
   - The helper asks again only when the step is a Check or Review, the outcome is `Succeeded`, `SessionId` is set, and `opened.CheckVerdict` (Check) or `opened.Verdict` (Review) is null. Findings alone do not count as the answer.
   - It logs one line when it asks and one when the ask is answered or not. Each names the run, step and model.
   - It starts a second watch with `ResumeSessionId = first.SessionId`, the same buttons address, a 10-minute `Timeout`, and the new prompt, then merges the two runs.
   - Later code is unchanged: `ReplyJudge`, the cost row (one row from the merged run), the words file, the result and the commit.
5. **Prompt.** Add one message in `AgentPrompts.cs` for a Check and a Review.
   - It says: the answer was not pressed; do not re-run anything or change any file; press any unpressed failures or findings with `report_finding`; then press `submit_check` (PASS, FAIL or BLOCKED with `because`) or `submit_verdict` (REVISE, MINOR or PASS) once; read a refusal and press again; do not answer in words.
   - It mentions `report_finding` only when the step has finding buttons (`opened.Set != ButtonSet.Verdict`).
6. **Sentence (`StepSentence.cs`).** When the second ask was made and the step now has its answer, add " The answer came on a second ask." after the verdict sentence (for example after "Reviewed the change in 35s: PASS." or "The build and tests passed."). A failed or blocked Check gets it too. A step that is still unanswered or failed gets no addition.
7. **Docs.**
   - `ADR-010`: a dated "Narrowed" mark beside §4's last bullet, the same mark on the "Asking again when there is no press" line under "Considered, and not taken", and a dated addendum dated 2026-10-23. The addendum cites run `066ec218` of #608 and carries the four statements the card lists. The old text stays. This is a locked file, so the run holds it for the person's Allow.
   - `STEP_MOVES_SPEC.md`: add the extra ask to row A3, and a pointer in the Retry table near lines 339 and 349.
8. **Tests.**
   - Add a `ScriptedAgent` factory that presses nothing on call 1 and presses on call 2.
   - Add `AgentStepRunnerTests` cases for each bullet under "Done when":
     - Check and Review each get a pass and a fail case. Review is covered plain (verdict only), loop-owned (verdict plus findings) and as a second reviewer.
     - The second request carries the first session id and the same buttons address.
     - The step's words are the first run's.
     - Not re-asked (one request): a crashed, cancelled, timed-out or out-of-allowance first run, or no session id. Also never re-asked: a Plan, an Edit or a Fix that presses nothing.
     - A second run that presses and then ends `Failed` or `TimedOut` leaves the step failed.
     - A Check that pressed a failure but no answer keeps that failure.
     - One cost row holds the summed duration, turns and dollars.
   - Add `--resume` and `--session` tests in `ClaudeCodeHarnessTests` and `OpencodeHarnessTests` using `CapturedStreamingProcessRunner`, both with and without a session id.
   - Add an `AgentPrompts` text test; a snapshot needs its `.approved.txt` accepted from `.received.txt`.
   - Run the full suite and update, not delete, existing tests that press nothing on a Check or Review with a session id and then count requests, prompts, cost rows or finished events (for example in `RunAsyncSession`, `RunAsyncReview` and `RunAsyncCheck`).

Files: `src/backend/KnowledgeNetwork.Orchestration/Agents/AgentHarness.cs`, `…/Agents/ClaudeCodeHarness.cs`, `…/Agents/OpencodeHarness.cs`, `…/Agents/AgentPrompts.cs`, `…/Runs/StepRunning/AgentWatch.cs`, `…/Runs/StepRunning/WatchedAgent.cs`, `…/Runs/StepRunning/AgentStepRunner.cs`, `…/Runs/StepRunning/StepSentence.cs`, `docs/ADR-010-decisions-are-button-presses.md`, `docs/STEP_MOVES_SPEC.md`, `src/tests/KnowledgeNetwork.Orchestration.Tests/Support/Fakes/ScriptedAgent.cs`, `…/Runs/StepRunning/AgentStepRunnerTests.*.cs` (Check, Review, SecondReviewer, Session, and any other test that breaks), `…/Agents/ClaudeCodeHarnessTests.cs`, `…/Agents/OpencodeHarnessTests.cs`, `…/Agents/AgentPromptsTests*.cs` (plus a new approved snapshot if used).

Out of scope: retrying the whole step from the start; changing which models are offered; reading a verdict out of the agent's text; asking more than once, or asking a Fix, Plan, Edit or the conflict judge (`JudgeSessionButtons`); a new field in the run database; ADR-008 §6 (no session resumed across steps); rewriting any old ADR text.

Verify: with a scripted Check agent that ends `Succeeded` with session id "session" and presses nothing on its first run, then presses PASS on the extra ask, a person can observe four things.
- Exactly two requests are made. The second carries `ResumeSessionId == "session"`, the same `ButtonsAddress` and a 10-minute `Timeout`.
- The step succeeds with `CheckVerdict == Pass`, and its sentence contains "The answer came on a second ask."
- One cost row holds the summed duration, turns and dollars.
- The engine log has the "asked once more" line and the answered line.

The same agent pressing nothing on the second run gives "the check finished without pressing its answer" after exactly two requests. Reviews behave the same way.
```
dotnet build src/KnowledgeNetwork.sln
dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests
dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests --filter "FullyQualifiedName~AgentStepRunnerTests|FullyQualifiedName~ClaudeCodeHarnessTests|FullyQualifiedName~OpencodeHarnessTests|FullyQualifiedName~AgentPromptsTests"
```

Assumptions:
- If the second launch cannot start at all (`CouldNotRun`), the first run's result is kept unchanged, so the step fails exactly as today. Any other second-run outcome (`Failed`, `TimedOut`, `OutOfAllowance`) becomes the step's outcome, as the card says.
- The Review message names `report_finding` only for a step that was offered it (loop-owned and second reviewers). A plain verdict-only Review is not told to press a button it does not have. A Check always has it.
- " The answer came on a second ask." goes right after the verdict sentence, before the Verify line and "Recorded as…". It also appears on failed and blocked Check sentences when the second ask supplied the answer.
- A `TimedOut` sentence will quote the summed duration, since the card says durations are added.
- The 10-minute limit is a constant next to the helper in `AgentStepRunner`, not a new option, because the card asks for no setting.
- The incident says opencode ended with finish reason `stop` and the session id was recorded. I assume `opencode run --session <id>` continues that session with the same `--agent`, `--dir` and `OPENCODE_CONFIG_CONTENT`, and likewise `claude -p --resume <id>`. Neither is checked against the real CLIs here; only the harness argument tests and the optional `KN_RUN_AGENT_TESTS=1` run could confirm it.