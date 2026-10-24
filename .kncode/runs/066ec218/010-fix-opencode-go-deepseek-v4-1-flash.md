**Must fix:** Nothing to fix.

**Optional:**
- R1-5 — fixed: docs/STEP_MOVES_SPEC.md:211 adds B9 (moves and sentence), :351 adds its §5 recovery row, :172–173 updates the count to 25; the run test also asserts the move tuple at RunCoordinatorTests.StartAsyncMoves.cs:290.

**Person's answer:** no change asked for beyond skipping the gate review; nothing further to do.

Nit findings also fixed: R1-4 (summary now covers both reads, GitHubIssueReaderTests.cs:8–9) and R1-6 (history-telling comment removed, GitHubIssueReaderTests.cs:223–228).

Checked with `dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests --filter "FullyQualifiedName~StartAsync_CardWrittenByAnOutsideWriter"` — 1 passed.

Assumptions: I treated the reviewer's "B1–B5" as the whole group B (B1–B8), and dated the new row to the card's date, 2026-10-23; the spec's §8 coordinator-move test is the existing run test, now asserting the tuple.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R1-4","answer":"Fixed","because":"Class summary now covers both readers: \u0022Reading an issue\u0027s text, and the facts beside it, for a person opening its card and for a run\u0027s brief.\u0022 (GitHubIssueReaderTests.cs:8-9)","duplicateOf":null},{"id":"R1-5","answer":"Fixed","because":"Added B9 to \u00A74 with its moves and the sentence, B9\u0027s recovery row to \u00A75, and updated the ending count to 25 with the dated note (docs/STEP_MOVES_SPEC.md:172-173, 211, 351); the run test now also asserts the Waiting-\u003EFail-\u003EFailed move (RunCoordinatorTests.StartAsyncMoves.cs:290).","duplicateOf":null},{"id":"R1-6","answer":"Fixed","because":"Removed the history-telling comment rather than restating what the code does; the test\u0027s name and the class remarks already carry why (GitHubIssueReaderTests.cs:223-228).","duplicateOf":null}]}
-->
