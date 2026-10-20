All 1700 Orchestration tests pass against a clean solution build.

**What I changed**

The tool no longer reads a reviewer's verdict out of its reply. A Review now gets a private web address for its own buttons, the reviewer presses `submit_verdict`, and the step runner reads that press — no press means the step fails.

- New `Buttons/` folder in `KnowledgeNetwork.Orchestration`: `VerdictButton` (the tool's name, description and JSON schema, plus `Read`), `StepButtons` (one step's address, its last valid press and press count, locked), and `ButtonServer` (the singleton that opens per-step addresses and answers MCP JSON-RPC).
- The engine serves it: `ButtonsController` at `buttons/{token}/mcp` (POST answers, GET 405, DELETE 200), and `Program.cs` sets the engine address on every start, including a plain `dotnet run`, not only the one-file start.
- `AgentRunRequest` carries `ButtonsAddress`; Claude Code gets inline `--mcp-config` beside `--strict-mcp-config` plus `ENABLE_TOOL_SEARCH=false`; opencode gets an `mcp.kncode` remote entry in its config.
- `AgentPrompts.Review` tells the reviewer to press and not to write the verdict; its approved snapshot was updated.
- `AgentStepRunner` opens the buttons around `WatchAsync`, closes them, fails a Review whose reviewer never pressed, and uses the pressed verdict for judging, its sentence and `AgentStepResult.Verdict`.
- The verdict is stored on the step (`RunStep.ReviewVerdict`), set by the coordinator, round-tripped and cleared by a Retry in `SqliteRunStore`; the pull request's reviewer section and its run block read it there.
- Deleted `ReviewReply.cs`, `ReviewReplyTests.cs` and `StepReply.WithoutSurroundingMarks`; `rg "ReviewReply\."` finds nothing.
- Added dated notes to `STEP_MOVES_SPEC.md` (A3, B8, recovery) and `RUN_STORE_DESIGN.md` (§5, §13).
- Added `VerdictButtonTests`, `ButtonServerTests`, the Claude/opencode/prompt tests including real-agent button tests, `ButtonListener`, `ScriptedAgent.Reviewing`, builder support, and updated every existing Review, landing, coordinator and SQLite test.

**Assumptions:**
- I used the review comment's preferred stored field name `ReviewVerdict` (paired with `CheckVerdict`) rather than the card's `Verdict`.
- `EngineAddress` is an instance property on the registered `ButtonServer` singleton (set from `Program.cs`), leaving `EngineAddressFrom` static; `ButtonReply` is a plain type in `ButtonServer.cs`.
- `OpencodeConfig.Content`'s new `buttonsAddress` parameter is optional so existing callers stay valid; I added `ScriptedAgent.ReviewingAndEditing` beyond the card's `Reviewing` for the two tests where a reviewer both writes a file and presses.
- I used the repository's current subfolder paths (`Runs/StepRunning/`, `Runs/RunModel/`, `Runs/PullRequestText/`, `Runs/Coordination/`) because the card's line numbers and some paths predate the split; #369 and #439 are already merged here.
- I did not run `npm ci`/`build`/`lint`: no frontend file changed, and the card says nothing there reads the new field. The frontend and the manual engine-route check are left to the check step.