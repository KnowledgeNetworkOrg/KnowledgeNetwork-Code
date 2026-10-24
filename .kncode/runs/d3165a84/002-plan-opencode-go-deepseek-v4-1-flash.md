1. Remove `AgentAndModelChoice.RefuseSameReviewers`, its call in `RunCoordinator.StartAsync`, and the now-unused `AnotherModelCanRun`, leaving `SecondReviewer` preselection unchanged.
2. Rewrite `StartAsync_BothReviewersTheSameWhileAnotherModelCanRun_Refuses` as an accepted start: assert both picks are stored as named, then run a Balanced review block where the second Review step carries `ReviewerRole.Second` and its prompt is the second-review prompt.
3. Rework the other two tests that assert the removed refusal (`...DefaultToTheSame...` and `...SpelledInOtherCase...`) so they test accepted same-model starts, while leaving the default-preselection tests untouched.
4. Add a dated admin addendum immediately beneath §4's second-reviewer bullet in ADR-013 without rewriting the bullet, and change `docs/IMPLEMENTATION_ORDER.md` to say the second reviewer is "preselected on a different model".
5. Build and run the backend and frontend suites, confirming no frontend code change is needed because the preselection default stays the same.

Files: src/backend/KnowledgeNetwork.Orchestration/Runs/Coordination/AgentAndModelChoice.cs, src/backend/KnowledgeNetwork.Orchestration/Runs/Coordination/RunCoordinator.cs, src/tests/KnowledgeNetwork.Orchestration.Tests/Runs/Coordination/RunCoordinatorTests.Picks.cs, docs/ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md, docs/IMPLEMENTATION_ORDER.md

Out of scope: a warning on the Run choices when both reviewers are the same; #421 naming the reviewer role in its review signature (a note goes on #421); changing the preselection defaults; rewriting ADR-013 §4's original second-reviewer bullet.

Verify: Start a run at Balanced naming the same agent and model for reviewer and second reviewer; it starts, its second Review step is stored as `Second` and runs that model with the second-review prompt, and the pull request labels it "Second reviewer"; a start naming no second reviewer still preselects a different model where one can run.
```
dotnet build src/KnowledgeNetwork.sln
dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests
cd src/frontend; npm test
cd src/frontend; npm run build
```

Assumptions: the "block review" test uses a Balanced run so the second reviewer participates; "asks it with the second-review prompt" is asserted through the existing role-to-prompt path (`AgentPrompts.For`/`StepInstructions`) because coordinator tests use a pretend step runner; the ADR addendum is placed physically directly beneath §4's second-reviewer bullet rather than as a new section at the file's end; the two unmentioned refusal tests are treated as part of the removed behaviour and must be updated, not left failing.