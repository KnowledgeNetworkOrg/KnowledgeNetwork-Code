Must fix:

1. none

Optional:

1. none

Nit:

1. `src/tests/KnowledgeNetwork.Orchestration.Tests/Agents/GitHubIssueReaderTests.cs:9` — the class summary still says the file reads an issue "for a person opening its card", but it now also covers the run's `ReadAsync` and its trust results; the summary should cover both. Wording only.

The thread's findings are resolved: R0-1 and R0-2 verified fixed in the code (judge suppressed on the outside-card stop; comments paged so the filter and count see the whole thread), and R0-3 dropped as the card's chosen wording.

Assumptions: paging every comment page is accepted as the way to make "a run of outside comments cannot push trusted ones out" and an accurate left-out count hold, even though it is more than the card's "one GraphQL query"; "before its first step" is after Prepare and before the first agent step, as the plan states; and the judge is treated as an agent when the card says no agent is started.

<!-- kncode-findings
{"reports":[{"id":"R1-4","raisedAgain":false,"bucket":"Nit","what":"The class summary still says the file reads an issue \u0022for a person opening its card\u0022, but the file now also tests the run\u0027s ReadAsync with each writer\u0027s trust; the summary should cover both. Wording only.","file":"src/tests/KnowledgeNetwork.Orchestration.Tests/Agents/GitHubIssueReaderTests.cs","line":9,"breaks":"A reader of the test file is told it covers only the popup read, though the new ReadAsync tests are for a run\u0027s read; no behaviour goes wrong.","failure":null}],"answers":[{"id":"R0-1","answer":"Fixed","because":"StepStopping.StopAsync now takes judgeFailure (StepStopping.cs:116, gate at :198), RunWalking passes judgeFailure: false for the outside-card stop (RunWalking.cs:169-174), and the run test now configures a judge and asserts judge.Calls is empty alongside steps.Ran (RunCoordinatorTests.StartAsyncMoves.cs:271-286). The judge is asked only from StopAsync, RoundEnding and RunLanding, so no agent runs before the stop.","duplicateOf":null},{"id":"R0-2","answer":"Fixed","because":"ReadAsync now pages backwards through comments(pageInfo/startCursor) and prepends each earlier page (GitHubIssueReader.cs:182-204), so TaskBriefBuilder filters and counts the whole thread; the new earlier-page reader test covers it. Fetching every page is accepted as what the card\u0027s \u0022a run of outside comments cannot push trusted ones out\u0022 and the left-out count require.","duplicateOf":null},{"id":"R0-3","answer":"Dropped","because":"Accepted: the card requires this one opening sentence for the judge too and states its content as \u0022is the task to do\u0022, so the wording tension with JudgeHeader is the card\u0027s own choice rather than a defect in the change.","duplicateOf":null}]}
-->
