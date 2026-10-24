I found no Must fix findings. R0-1 and R0-2 are fixed in the code, and I accept the answer on R0-3. I didn't build or run the tests (the rules forbid creating files), so I'm relying on the previous step's 21 passing tests plus my read of the code and tests.

**Must fix:**
none

**Optional:**
1. `docs/STEP_MOVES_SPEC.md:204` says it lists every way a step ends, and group B (B1–B5) has no row for the new ending. A run on an outside-written card now fails its first agent step with the card's sentence, and the judge is skipped. B2, "The card could not be read", is the neighbouring row. The card doesn't name the spec, so this is better done than required.

**Nit:**
1. `GitHubIssueReaderTests.cs:226`: the comment "as it did when the read was `gh issue view`" tells the change's history. CONTRIBUTING.md says a comment never tells how the change came about. It could say only that a failed read gives null, so the run goes on without the card's text.

**How I checked the earlier findings:**
- **R0-1 (judge started on an outside card): fixed.**
  - `RunWalking.ContinueAsync` stops the run with `judgeFailure: false` (`RunWalking.cs:169-174`).
  - `StepStopping.StopAsync` only asks the judge when `judgeFailure` is true (`StepStopping.cs:198`).
  - Every route into `ContinueAsync` (a fresh run, an answer, a retry) goes through that check.
  - The run test configures a judge and asserts `judge.Calls` and `steps.Ran` are empty.
- **R0-2 (more than 100 outside comments hide trusted ones): fixed.**
  - `ReadAsync` walks `hasPreviousPage`/`startCursor` backwards and prepends each older page (`GitHubIssueReader.cs:184-204`).
  - Trust filtering therefore sees every comment, and the left-out count covers the whole thread.
  - `ReadAsync_EarlierPage_HasItsTrustedCommentsKeptInOrder` covers the second page and ordering.
- **R0-3 (judge told the card is and isn't its task): accepted, not re-raised.** The card requires this opening sentence for the judge too and gives its wording.

**Card requirements:** every "What changes" item and every listed test is in the change.
- The reader returns `authorAssociation` for the issue and each comment, and only `OWNER`, `MEMBER` and `COLLABORATOR` are trusted.
- `TaskBriefBuilder` filters before the ten-comment window and counts what it dropped.
- The outside-card stop and its exact sentence are in place.
- The title and comment authors are escaped, and `</card` and `</comment` are neutralised in any capitalisation.
- The opening sentence appears once, and the left-out count line is singular and plural as the plan states.
- All 13 approved snapshots that contain a card line have the new sentence.

**Scope:** no ADR text was rewritten, and `AgentPrompts.cs` changed only in the card-and-comments section plus its constants. The popup's `ReadCardAsync`, draft cards and the locked-file `CardText` are untouched.

**Noticed outside this card's scope:** none.

Assumptions: I judged R0-3 settled on the card's explicit wording rather than re-raising it. I treated the unbounded backward comment paging as acceptable, since threads rarely run to thousands of comments.

<!-- kncode-findings
{"reports":[{"id":"R1-5","raisedAgain":false,"bucket":"Optional","what":"STEP_MOVES_SPEC.md says it lists every way a step ends, but the new ending is not in it: a run on a card written by someone outside the repository now fails its first agent step with \u0022This card was written by someone outside the repository. Copy its text into a card of your own to run it.\u0022 and does not ask the conflict judge. Group B (B1\u2013B5) has no row for it, though B2 is the neighbouring \u0022The card could not be read\u0022 row.","file":"docs/STEP_MOVES_SPEC.md","line":204,"breaks":"Behaviour: the spec that \u0022describes the code\u0022 and lists every way a step ends leaves out a new way, so a reader of the spec would not know a run can fail this way or that it skips the failure judge. The card does not name the spec, so this is better done than required.","failure":null},{"id":"R1-6","raisedAgain":false,"bucket":"Nit","what":"The comment tells the change\u0027s history (\u0022as it did when the read was \u0060gh issue view\u0060\u0022) instead of saying why the test exists. CONTRIBUTING.md says a comment never tells how the change came about. It could say only that a failed read gives null so the run goes on without the card\u0027s text.","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Agents/GitHubIssueReaderTests.cs","line":226,"breaks":"CONTRIBUTING.md, \u0022Comments say why\u0022: a comment never tells how the card, the run or the change came about.","failure":null}],"answers":[]}
-->
