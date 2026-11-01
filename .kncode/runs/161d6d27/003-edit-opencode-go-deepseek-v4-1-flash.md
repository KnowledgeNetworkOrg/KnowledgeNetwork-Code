## Summary

I implemented the card in these parts:

- **A new read of a merge's two sides.** Added `MergeHistory`, `MergeSideHistory` and `HistoryCommit` in `Runs/BranchRecord/MergeHistory.cs`, plus `IStepCommits.MergeHistoryAsync` and its real implementation. It uses the symmetric range (`first...second`), literal pathspecs, `core.quotepath=false`, CR-LF-safe parsing, no git at all when there are no paths, and lets a git failure throw. The fakes and shared contract gained the member.
- **One renderer.** `MergeHistoryWords` now owns the `<merge-history>` block, the two side labels, the unreadable sentence, the newest-6 cap, the 4-file cap, the 160-character subject cut, escaping and the “and N more” notes.
- **Earlier findings apart from answerable ones.** Added `EarlierFinding` and `FindingsLedger.EarlierFor`; the Land-loop step-id set is now one private helper shared with `ForStep`, and naming comes from `StepNaming.Of`.
- **Prompt wiring.** `StepInstructions` hands the Resolve `HEAD`/`MERGE_HEAD` history and every non-duplicate earlier finding; Land reviewers get each Resolve's history between its comparisons and its diff and the earlier findings; the Land Fix for the review gets the earlier findings. A failed read logs a warning and writes the unreadable sentence instead of failing. `AgentPrompts` gained the optional `History`/`Earlier` inputs, the earlier-findings block, the three rule sentences, the `raised-by` wording and the one `LandChangeIntro` clause.
- **Tests and approved text.** Added the named unit tests, the two partial-file changes/new partial, the real-git integration test, the shared-contract fact, and the three new approved snapshots; changed only the two Land-intro approved files that the card names.
- **Launch rows.** Raised rows 20–22 by the two expected extra git programs.

`dotnet build` succeeded, the full unit suite passed (2764 tests), and the new integration tests passed against real git.

Assumptions:
- `MergeHistoryWords.Account` takes the number of conflicted files beside the `MergeHistory`; the record alone cannot decide whether to print file names, and the plan assumed this.
- `Review`, `SecondReview` and `Fix` accept the new `History` parameter but do not print it: a reviewer's history already sits inside the change text.
- `RaisedByWords` reads a Check from `NamedStep.Reviewer == null`, since findings are raised only by Reviews and Checks.
- The card's “finding raised by a step that was dropped” row cannot occur through `EarlierFor`: `FindingsLedger.Apply` never reads a dropped step's presses. That naming path is already proven by `StepNamingTests.Of_ADroppedStep_IsStillNamed`; the new test covers every finding the ledger does hold.
- Launch rows 20–22 were raised by two without a fresh counted run (the step forbids running the whole suite); the new integration test stays under 20 programs, so it needs no row. The check step should confirm the exact counts.
- No file under `docs/` was touched; `AgentPrompts.cs` is the one named-by-the-card file changed.