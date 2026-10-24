A Check or Review that ends successfully without its answer is now asked once more in the same session. I ran the narrow test selection once. 421 tests passed, 7 were skipped and 1 failed. The failure was in one of my new tests, which I then fixed without re-running, so that fix is untested.

The failing test used the usual run's Review, which sits inside the review loop and so was offered finding buttons. It now uses a Review outside any loop, the same setup the existing "offers only the verdict" test uses.

## What changed
- **Request and harnesses.** `AgentRunRequest` has an optional `ResumeSessionId`. `ClaudeCodeHarness` adds `--resume <id>` and `OpencodeHarness` adds `--session <id>` when it is set, and nothing otherwise. Everything else about the launch is unchanged, including the buttons address.
- **When it asks.** `AgentStepRunner.RunAsync` makes the second request in the same `try` that holds the buttons open. It asks only for a Check or Review whose first run ended `Succeeded`, with a session id and no cancel, and without its own answer. A Check's answer is `CheckVerdict` and a Review's is `Verdict`. Findings alone do not count.
- **How it asks.**
  - The second run gets the first run's session id, the same buttons address and a 10-minute `Timeout`.
  - Its prompt is a new `AgentPrompts.AnswerMissing`. It names PASS, FAIL and BLOCKED for a Check, and REVISE, MINOR and PASS for a Review.
  - It names `report_finding` only for steps that were offered it.
  - The words are never read.
- **What the step keeps.** The step's words, session id and model stay the first run's. The outcome is the second run's, and duration, turns, dollars, refusals and usage are added, so there is still one cost row. The second run's events go to the same step in the live feed.
- **Logging and sentence.** The log has one line when the ask is made and one when it is answered or not, each naming the run, step and model. The sentence adds " The answer came on a second ask." right after the verdict sentence, and also on failed or blocked Checks, but only when that ask supplied the answer.
- **Docs.**
  - ADR-010 has a dated "Narrowed" mark beside §4's last bullet and on the "Considered, and not taken" line. It also has a new addendum dated 2026-10-23 citing run `066ec218` of #608, with the four statements the card lists. Old text is untouched. This is a locked file, so the run will be held for the person's Allow.
  - `STEP_MOVES_SPEC.md` has the extra ask in row A3 and a pointer in the Retry table.
- **Tests.**
  - `ScriptedAgent.AskedAgain` is a new fake whose second run reports its own session id and different numbers.
  - `AgentStepRunnerTests.RunAsyncAskedAgain.cs` covers each "Done when" bullet. That includes a plain Review, a loop-owned Review and a second reviewer, and the cases that are not re-asked.
  - New harness tests cover `--resume` and `--session`, each with and without a session id. New prompt tests check the wording.
  - No existing test needed changing. The ones that press nothing on a Check or Review only assert the result.

Assumptions:
- If the second launch cannot start (`CouldNotRun`), the first run's result is kept and the step fails exactly as before. Any other second-run outcome (`Failed`, `TimedOut`, `OutOfAllowance`) becomes the step's outcome.
- I also skip the ask when the cancel token is already set as the first run finishes. The card lists cancel among the no-ask cases, and a real harness would throw on a cancelled token anyway.
- The plain-Review prompt omits `report_finding` because a verdict-only Review is not offered that button.
- The 10-minute limit is a constant next to the helper in `AgentStepRunner`, not a new option.
- A timed-out second run quotes the summed duration, as the card says durations are added.
- I assumed `claude -p --resume <id>` and `opencode run --session <id>` continue the session with the same flags and environment. Only the argument tests check this; the optional real-agent run (`KN_RUN_AGENT_TESTS=1`) could confirm it.
- I wrote the new prompt tests as plain assertions rather than an approved snapshot, so no `.approved.txt` file was added.