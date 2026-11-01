**Must fix**

1. **R0-1 is still open.** `FindingEntry` now escapes `what`, `file`, `breaks`, `failure` and the `answer:` line, but the `status` attribute is still written raw: `status="{StatusOf(finding)}"` (`src/backend/KnowledgeNetwork.Orchestration/Agents/AgentPrompts.cs:1157`; `StatusOf` at `:1205`). When a finding’s last answer is NOT_FIXED, DROPPED or LEFT and its reason contains `<`, `>` or a quote, that reason is escaped in `answer:` and unescaped in `status="..."`. The card’s item 5 covers a finding’s last-answer words, so the status value needs the same escaping. Add a last-answer case to `Resolve_EarlierFindingWithAngleBrackets_EscapesThem` so the gap is proved.

**Optional**

None.

**Nit**

1. **R0-6** — `FindingsLedgerTests.cs:887` still has no row for a Fix after a Check (position 3 is a plain Edit), and `:850` has no dropped-step row. The branch is the same, but the card names both rows.
2. **R0-7** — the opening brace and first line are still joined at `StepCommitsContract.cs:159` and `IStepCommitsTests.cs:120`.

**Dropped and fixed**

- **R0-2 fixed.** Rows 20–22 are 34/34, 34/34 and 30/30, each two above the old 32/32, 32/32 and 28/28, and the reasons name the new read; the new Resolve prompt starts exactly two git programs, and row 23 stays 24/24.
- **R0-5 dropped.** The conflicted-file count is needed to decide whether file names print, `MergeHistory` carries no such count, and the second argument is documented at `MergeHistoryWords.cs:32-35`.
- **R0-8 dropped.** `LogHanded` reports the count the read takes over all commits since the sides diverged, and one line per Resolve is one per history hand-off.

**Assumptions:** The shell was denied in this session, so I could not run the build, the unit or integration suites, or `count-git-launches.ps1`; I read the code, tests, approved files and CSV directly. The card discussion in the task text was truncated, so I reviewed the signed-off card body and the visible re-check, not the final part of the first review.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R0-1","answer":"StillOpen","because":"The body fields are escaped, but FindingEntry still writes StatusOf(finding) raw into the status attribute at AgentPrompts.cs:1157 (StatusOf at :1205). A last answer whose reason contains \u003C or \u003E (or a quote) is escaped in the answer: line but raw in status=\u0022...\u0022; the same reason is therefore shown escaped and unescaped in one entry. Card item 5 covers a finding\u0027s last-answer words.","duplicateOf":null},{"id":"R0-6","answer":"StillOpen","because":"FindingsLedgerTests.cs:887 still has no row for a Fix after a Check (position 3 is a plain Edit) and :850 still has no dropped-step row. The branch is the same, but the card names both rows and adding them is cheap.","duplicateOf":null},{"id":"R0-5","answer":"Dropped","because":"The conflicted-file count is needed to decide whether file names are printed (card item 2), and MergeHistory carries no such count. The parameter is documented at MergeHistoryWords.cs:32-35. Changing the record would change the card-defined shape, so the documented second argument is the right call.","duplicateOf":null},{"id":"R0-2","answer":"Fixed","because":"Rows 20-22 are 34/34, 34/34 and 30/30, each two above the old 32/32, 32/32 and 28/28, and the reasons name the new read. The new Resolve prompt starts exactly two git programs (rev-list and log), and the clean-merge row 23 stays 24/24. The previous step reports the filtered count check passed.","duplicateOf":null},{"id":"R0-7","answer":"StillOpen","because":"The brace and first line are still joined at StepCommitsContract.cs:159 and IStepCommitsTests.cs:120. Cosmetic, but in changed lines and a one-line fix.","duplicateOf":null},{"id":"R0-8","answer":"Dropped","because":"LogHanded reports MergeSideHistory.Commits, the count the read takes over all commits since the sides diverged, and one line per Resolve is one per history hand-off; the Resolve is the step whose history was read. The card\u0027s wording does not require the listed-six count.","duplicateOf":null}]}
-->
