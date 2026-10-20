1. fixed — reads every JSON-RPC value only when it is text, so a non-text `verdict`, non-object `arguments`/`params`, or non-text `method` falls into the existing refusal or method-not-found path; added `Answer_ArgumentsNotText_RefusesAndSaysWhatIsAllowed`, `Answer_InitializeParamsNotAnObject_UsesTheDefaultProtocolVersion` and `Answer_MethodNotText_ReturnsMethodNotFound`.
2. fixed — the changed and deleted tests are named with their reasons in the Assumptions line below, which is where the description takes a step's own words.

Assumptions: `PullRequestWordsTests` changes for finding 2, and why:

Deleted:
- `ReviewerSection_VerdictInItalicsOrCode_BoldsItWithoutThem` — the heading now comes from the stored verdict, so there is no reply line whose marks need stripping.
- `ReviewerSection_VerdictLineHoldsMarkers_ShowsOneCleanBoldLine` — same reason.
- `ReviewerSection_ReplyOpensWithAPreamble_BoldsTheVerdictLine` — a preamble no longer matters; the reply is quoted as prose under the stored heading.

Changed (now record the review step's stored verdict):
- `ReviewerSection_FixFailedBeforeTheNextReview_QuotesTheReviewBeforeIt` — records `ReviewVerdict.Revise` so `**REVISE**` is headed from the step.
- `ReviewerSection_SucceededReviewWithNoWords_SaysTheyCouldNotBeRead` — records `ReviewVerdict.Revise` so a succeeding review means a press, keeping the "words could not be read" case coherent.
- `ReviewerSection_ReplyHoldsAssumptions_DropsThatLine` — records `ReviewVerdict.Revise` so the heading comes from the step.
- `ReviewerSection_ReplyOver20k_Truncates` — records `ReviewVerdict.Revise` so the heading comes from the step.
- `Body_WithAScopeNotice_ShowsTheScopeHeading`, `Body_WithNoScopeNotice_OmitsTheScopeHeading`, `Body_WithFindingsContinuedWithoutResolution_ShowsTheContinuedHeading`, `Body_WithNoOpenFindings_OmitsTheContinuedHeading` — the shared `BuildBodyAsync` helper now records `ReviewVerdict.Pass`, so their quoted review carries `**PASS**` from the step rather than a bolded reply line.
- `BodyAsync_StepSentenceCarriesCommentClose_ReadsBackTheSameSteps` — stores `ReviewVerdict.Pass` and asserts the run block's `review.verdict`.
- `BodyAsync_EachKindOfRun_MatchesApprovedText` — the review-bearing cases store verdicts, and the `Reviewed`, `ContinuedWithOpenFindings` and `AnsweredReviewDecision` approved snapshots were regenerated with the stored heading and the reply quoted as prose.

Added per the card (not changes to existing tests): `ReviewerSection_StoredVerdict_HeadsTheSectionWithIt`, `ReviewerSection_NoStoredVerdict_QuotesWithoutAHeading`, `ReviewerSection_ReplyStartsWithAWordLikeAVerdict_QuotesItAsProse`, `BodyAsync_ReviewWithStoredVerdict_CarriesItInTheRunBlock`. I also added the two `ButtonServerTests` above beyond the card's list, because finding 1 named those same reads.