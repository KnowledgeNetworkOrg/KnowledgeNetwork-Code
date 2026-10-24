**Must fix:**
none

**Optional:**
1. `src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.Picks.cs:114` — The rewritten test asserts the Second role, agent and model on the second reviewer's step, but not that the step is asked with the second-review prompt. The card's item 3 asks for that, and "Reached when" says the step "runs that model with the second-review prompt".
   - The coordinator tests use a pretend step runner, so no prompt is visible at that level.
   - The behaviour itself is right. `StepInstructions.cs:178` picks the second-review prompt from the role alone, and `AgentStepRunnerTests.RunAsyncSecondReviewer.cs:242` and `AgentPromptsTests.cs:1526` cover that path.
   - No test covers a second reviewer that shares the journey reviewer's model. A small step-runner test would close this: give the Second-role step and its partner the same agent and model, and assert the prompt is the second-review prompt.

**Nit:**
1. `docs/ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md:293` — The new mark opens with "Added". The ADRs' marks are Changed, Narrowed, Superseded, Amended and Reversed, and `CLAUDE.md` lists those words. This text narrows "never two copies … while another model can run", so "Narrowed" or "Amended" would match. The original bullet is untouched, and the mark carries the date and the card, so this is wording only.

**What I checked:**
- `RefuseSameReviewers`, its call in `StartAsync` and the unused `AnotherModelCanRun` are gone. Nothing else references them.
- `SecondReviewer` preselection is unchanged on both sides, and no frontend code needed to change. The existing default-pick tests are untouched.
- The three tests that asserted the refusal now assert accepted starts. The same-model start stores both picks equal, and in a Balanced run the second Review step is stored as `Second` with the claude/sonnet pick.
- The pull request labels "Second reviewer" by role (`PullRequestWords.cs:601`). Step file names come from the step number as well as model and effort, as the card says.
- The ADR-013 addendum sits under the second-reviewer bullet, and the original text is intact. `docs/IMPLEMENTATION_ORDER.md` now says "preselected on a different model".
- Nothing outside the card's scope changed.
- I did not run the build or the tests myself. I relied on the previous step's report: the 94 reviewer-pick tests and 89 frontend tests passed. Its two `RetryAsync` timeouts passed when rerun alone, and your answer at the gate was to move on from them.

**Noticed outside this card's scope:** none.

Assumptions: I counted the missing prompt assertion as Optional rather than Must fix. The behaviour is already covered by the role-keyed tests, and the coordinator test cannot see prompts. I did not treat the ADR's mark wording as blocking, since the card itself asked for an "addendum".

<!-- kncode-findings
{"reports":[{"id":"R0-3","raisedAgain":false,"bucket":"Optional","what":"The rewritten test checks the Second role, agent and model on the second reviewer\u0027s step, but not that the step is asked with the second-review prompt. The coordinator tests use a pretend step runner, so no prompt is visible there. Nothing ties the prompt to a same-model start either. \u0060StepInstructions.cs:178\u0060 picks the prompt from the role alone, and \u0060AgentStepRunnerTests.RunAsyncSecondReviewer.cs:242\u0060 and \u0060AgentPromptsTests.cs:1526\u0060 cover that path. None of them uses a second reviewer that shares the journey reviewer\u0027s model. A small step-runner test would close it: give the Second-role step and its partner the same agent and model, and assert the prompt is the second-review prompt.","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.Picks.cs","line":114,"breaks":"Card \u0022What changes\u0022 item 3: the test records the Second role \u0022and asks it with the second-review prompt\u0022. Card \u0022Reached when\u0022: the second-reviewer step \u0022runs that model with the second-review prompt\u0022.","failure":null},{"id":"R0-4","raisedAgain":false,"bucket":"Nit","what":"The new ADR-013 mark opens with \u0022Added\u0022. The marks in the ADRs are Changed, Narrowed, Superseded, Amended and Reversed, and \u0060CLAUDE.md\u0060 lists those words. \u0022Added\u0022 is used nowhere else. This text narrows the sentence \u0022Two reviewers are never two copies of one reviewer while another model can run\u0022, so \u0022Narrowed\u0022 or \u0022Amended\u0022 would match the house wording. The original bullet is untouched and the mark carries date and card, so this is wording only.","file":"docs/ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md","line":293,"breaks":"CLAUDE.md rule on ADR changes: a dated mark (Narrowed, Superseded, Amended, Reversed or Changed) or a dated addendum.","failure":null}],"answers":[]}
-->
