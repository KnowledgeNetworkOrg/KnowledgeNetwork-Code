**Must fix:**
none

**Optional:**
none

**Nit:**
1. `src/tests/KnowledgeNetwork.Orchestration.Tests/Agents/GitHubIssueReaderTests.cs:12-15` — the class remarks still describe only the popup read ("this one is said to the person"), now that the class also tests the run's `ReadAsync`; scoping the remark to `ReadCardAsync` or covering both would match the new summary. Wording only.
2. `src/backend/KnowledgeNetwork.Orchestration/Agents/GitHubIssueReader.cs:182` — the comment says "Newest first", but the newest page is kept oldest-first within the page and older pages are prepended; "the newest page first" is what the code does. Wording only.

**How I checked the earlier findings:**
- **R1-4 — fixed.** The class summary at `GitHubIssueReaderTests.cs:8-11` now covers both the popup and the run's brief.
- **R1-5 — fixed.** `docs/STEP_MOVES_SPEC.md:172` counts 25 endings, `:211` adds B9 (moves and sentence), and `:352` adds its recovery row; the run test asserts the `(1, Waiting, Fail, Failed)` move (`RunCoordinatorTests.StartAsyncMoves.cs:290`).
- **R1-6 — fixed.** The history-telling comment is gone from `ReadAsync_GhFails_ReturnsNull` (`GitHubIssueReaderTests.cs:224-230`).

**Card requirements:** all are present.
- `ReadAsync` reads the issue's and each comment's `authorAssociation` through GraphQL, trusting only `OWNER`/`MEMBER`/`COLLABORATOR`, and returns null when GitHub fails (`GitHubIssueReader.cs:99-228, 351-386`).
- `TaskBriefBuilder` filters before the ten-comment window, counts dropped outside comments, and carries the card writer's trust (`TaskBrief.cs:75-81`).
- The outside-written card stops before the first agent step with the exact sentence, and the judge is suppressed (`RunWalking.cs:167-177`, `StepStopping.cs:122, 198`), covered by the run test with a configured judge.
- The opening sentence, attribute escaping and case-insensitive `</card`/`</comment` neutralisation are in `AgentPrompts.CardAndComments`, and the left-out line is singular/plural as the plan states (`AgentPrompts.cs:1211-1277`).
- All 13 approved snapshots contain the opening line; the new prompts tests cover the title, closing tags, counts and the three agent kinds. Draft cards, `ReadCardAsync`, and `CardText` are untouched.

**Noticed outside this card's scope:**
- `docs/STEP_MOVES_SPEC.md` (not named by the card) gains the B9 row and its recovery entry; it was asked for by the earlier review and matches the code, so it is not a finding.
- `StepStopping.cs` gained `judgeFailure` beyond the plan's file list; this is what makes "no agent is started" true for the conflict judge, so it is within the card's requirement.

Assumptions: I treated the conflict judge as an "agent" (the card names it), "before its first step" as after Prepare and before the first agent step, and accepted the earlier resolutions (judge suppressed on the outside-card stop; all comment pages read so the filter and count are complete; the judge's opening wording as the card requires). I did not run the suite, since that would create files; I relied on reading and the previous step's filtered test run.

<!-- kncode-findings
{"reports":[{"id":"R2-7","raisedAgain":false,"bucket":"Nit","what":"The class remarks still describe only the popup read (\u0022this one is said to the person\u0022), even though the class now also tests the run\u0027s ReadAsync. The remark should be scoped to ReadCardAsync or cover both reads.","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Agents/GitHubIssueReaderTests.cs","line":12,"breaks":"Wording only: a reader of the file may take the class-level remarks as a claim about ReadAsync too.","failure":null},{"id":"R2-8","raisedAgain":false,"bucket":"Nit","what":"The new comment says \u0022Newest first\u0022, but Comments(card) keeps the newest page in the order GitHub returns it (oldest first within the page), and each older page is prepended. Saying \u0022the newest page first\u0022 would match the code.","file":"src/backend/KnowledgeNetwork.Orchestration/Agents/GitHubIssueReader.cs","line":182,"breaks":"Wording only: no behaviour changes; the comment can mislead a reader about the list\u0027s order while the code is correct.","failure":null}],"answers":[{"id":"R1-4","answer":"Fixed","because":"The class summary now reads \u0022for a person opening its card and for a run\u0027s brief\u0022 (GitHubIssueReaderTests.cs:8-11), covering both reads.","duplicateOf":null}]}
-->
