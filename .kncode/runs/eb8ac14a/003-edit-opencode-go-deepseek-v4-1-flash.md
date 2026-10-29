1. **Summary**
   - Moved the no-artifact tests in all six classes onto `SeededRepository`, using a new `SeededAsync` helper in `AgentStepRunnerTestsBase` that writes an earlier step’s words file and commits it through `IStepCommits`.
   - Replaced every `BeforeTheFixAsync` call in Fix and Asked-again with seeded earlier words; the helper now remains only for ThreadTests.
   - Made `BeforeTheCheckFixAsync` store-agnostic and seeded its earlier plan, edit, review and check instead of replaying them.
   - Kept the real-git tests on `TempRepository` for the artifacts the card names: the fix’s commit, the review-loop flag, the check’s commit/failures, the second reviewer’s partner file and cancel, the session trailers, the person’s sealed answer and held-file restores.
   - Removed two Fix tests that only checked button mappings already decided by unit `AgentStepRunnerTests.ButtonsFor_TheRoleAndLoop_OffersTheSetsTheJobCanAnswer`.
   - Measured the six classes together: **661 launches, down from 1,896** (card baseline 1,880), across 73 cases. The machine was not quiet, so seconds are stamped “not quiet”; the counts still hold.
   - Updated `test-launch-exceptions.csv` so every remaining test over 20 has a row, and added `launch-after-710.audit.md` with each test’s level, and each real test’s artifact, verbs and launches.
   - No production files were changed.

Assumptions:
- The card’s 42/1,880 counts are not reproducible exactly from this checkout: `launch-after-656.csv` gives 493 for Asked-again where the card keeps 477, and totals 1,896. I used those measured rows as the before baseline and recorded the divergence.
- “No git artifact” was applied by whether the assertion needs real git, not by the table’s count alone. Only one Second-reviewer test and one Person test could move without breaking the card’s “keep real” list; the rest stay real and are recorded that way.
- The before baseline is derived from `launch-after-656.csv` rather than re-measured at this checkout, because the edit step allowed only the post-change measurement run.
- Planted-bug red/green runs were not repeated in this edit step; the build and the six-class measurement run both passed, and the check step is left to exercise the planted bugs.