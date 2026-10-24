**Must fix:**
none

**Optional:**
none. R0-3 is resolved.
- R0-3: `AgentStepRunnerTests.RunAsyncSecondReviewer.cs:282` gives the Second-role step and its partner the same `claude`/`sonnet`. It asserts the second-review prompt ("you are the second reviewer, reading this change with fresh eyes", "Check every answer against the new code") and that no review-thread text is present. `AgentPrompts.cs:711,720` builds that prompt with `ReviewReply("")`, so the assertions match the real prompt.

**Nit:**
none. R0-4 is resolved. The ADR-013 mark at line 293 now opens "Narrowed 2026-10-23 by #609". The original bullet at lines 286–291 is untouched.

**What I checked:**
- `RefuseSameReviewers`, its call in `RunCoordinator.StartAsync` and the unused `AnotherModelCanRun` are gone. The only remaining text describing the refusal is ADR-013's original bullet, which stays under the addendum.
- `SecondReviewer` preselection is unchanged. Nothing in the frontend changed, and none was needed.
- `RunCoordinatorTests.Picks.cs:114` covers a Balanced run with both reviewers `claude`/`sonnet`. It checks that both picks are stored equal and that the second Review step is `ReviewerRole.Second` on `claude`/`sonnet`. The other two refusal tests now assert accepted starts, and the default-pick tests are untouched.
- `docs/IMPLEMENTATION_ORDER.md` now says "preselected on a different model".
- I did not run the build or the tests. The earlier steps reported them passing, apart from the `RetryAsync` timeouts the person told us to move on from.

**Noticed outside this card's scope:** none.

Assumptions: I counted the card's "pull request labels it Second reviewer" line as covered. The label is chosen from the stored role, not the model, and the first review confirmed that at `PullRequestWords.cs:601`; I did not re-read it.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R0-3","answer":"Fixed","because":"AgentStepRunnerTests.RunAsyncSecondReviewer.cs:282 now gives the Second-role step and its partner the same claude/sonnet and asserts the second-review prompt (\u0022you are the second reviewer, reading this change with fresh eyes\u0022, \u0022Check every answer against the new code\u0022) with no review-thread text. The prompt builder (AgentPrompts.cs:711,720) uses ReviewReply(\u0022\u0022) for it, so that holds.","duplicateOf":null},{"id":"R0-4","answer":"Fixed","because":"ADR-013 line 293 now opens \u0022Narrowed 2026-10-23 by #609\u0022, one of the house mark words. The original bullet at lines 286-291 is untouched.","duplicateOf":null}]}
-->
