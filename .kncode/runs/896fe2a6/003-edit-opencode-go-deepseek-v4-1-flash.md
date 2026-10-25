Implemented card #648.

- Added `InMemoryStepCommits` with all `IStepCommits` members, seeding (`Start`, `SealWordsAsync`), recorded writes/pushes, settable diff and size answers, and the not-a-repository behaviour.
- Added `StepCommitsContract` with the shared facts, made `StepCommitsTests` derive from it over real git, and added `InMemoryStepCommitsTests` in the unit project.
- Moved `AgentStepRunnerBuilder`, `ScriptedAgent`, `PretendStepCosts`, `PretendLockedFiles` and `PretendBaseMerge` into `TestSupport`; deleted the integration copies.
- Converted the two prompt tests into unit tests using seeded words, and removed their integration originals.
- Updated `TestRules` for contract-derived test classes, and updated `TestSupport.csproj` plus locked `CONTRIBUTING.md` as the card asks.

Verification: solution builds; both `TestRulesTests` pass; the in-memory contract (20 facts) and the two converted tests pass with no git; integration `StepCommitsTests` and the remaining thread tests pass against real git. Planting untrimmed `FileAsync` turned the in-memory `FileAsync_CommittedFile_ReturnsItsText` red, then was reverted. Real git did return `GitFailure.NotARepository`, so that assertion stays.

Assumptions: “all three projects that run `TestRules`” means the two test projects in this checkout (unit and integration); `Start` is synchronous and `SealWordsAsync` falls back to the sole started folder when `run.Directory` is null; `StageEverything` also drops deleted snapshot paths, matching `git add --all`; the contract hook returns a named tuple; `InMemoryStepCommitsTests` is exempt from the “named after a tool class” rule because it is named after the helper it checks.