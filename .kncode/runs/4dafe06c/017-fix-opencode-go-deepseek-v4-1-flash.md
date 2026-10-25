1. Changed nothing. The check's failure was the `runs.db` pool leak that the owner already fixed by hand in commit 14b6e82; that fix is present at `src/tests/KnowledgeNetwork.Orchestration.TestSupport/Builders/ConfiguredListedBoards.cs:97-108` (Dispose clears the SQLite pool). Per gate answer 19.1, this Fix step makes no change, and a folder `TempFolder` reports after its retries is an intermittent timing leftover to list on the pull request, not a Must fix. C2-12 is answered NOT_FIXED with that reason.

Assumptions: I did not run the full suites or a narrower test, since no edit was made and the person directed no change; the check runs again afterwards.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"C2-12","answer":"NotFixed","because":"No change in this step, as gate answer 19.1 directs. The root cause is already fixed by the owner in commit 14b6e82: ConfiguredListedBoards.Dispose now clears the runs.db SQLite pool before deleting the folder (src/tests/KnowledgeNetwork.Orchestration.TestSupport/Builders/ConfiguredListedBoards.cs:97-108), so both full suites leave no new folder. TempFolder.cs:53 only reports a folder after its retries; per gate answer 19.1 any such intermittent, timing-caused leftover is listed on the pull request (with the transient kn-judge notes) rather than treated as a Must fix, and a follow-up card will chase it.","duplicateOf":null}]}
-->
