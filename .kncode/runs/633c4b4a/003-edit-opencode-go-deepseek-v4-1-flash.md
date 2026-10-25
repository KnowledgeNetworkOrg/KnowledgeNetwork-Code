1. **What changed**

- **Reading GitHub:** added `GitHub/IRepositoryFiles.cs` and `GitHub/RepositoryFiles.cs` (`HeadAsync`, `FileAsync`, `BranchesAsync`), all values as GraphQL variables, binary/truncated/folder blobs treated as unreadable, unknown repositories as `NotFound`.
- **Copies:** added `Settings/SharedFileCopies.cs`, holding the per-checkout/per-pick copy in memory and in `shared-file-copies.json`, with five-minute background refresh, `EarlierText` kept through `BranchGone`, no writes to GitHub or picks, and pruning of copies no project has.
- **Projects and boards:** reworked `ListedProjects` to read each project’s shared file from its copy (or its checkout under rule 1/3), added branch/commit/read-time/refusal fields, a repository cache, pick-aware `WithList`/`IgnoredIn`/`ClashesIn`, and `ReadAsync`; extended `ListedBoards` with `AnyRefusing`, `RefusalFor` and `Owners`.
- **Missing-branch refusal:** added `CardBoards`, changed `RunStatusReporter` to return the sentence and publish an `AgentTrouble`, added `PersonActionResult.Notice`, and made `RunsController` return 409 on a refused start and 200 `{ notice }` on a merge; `BoardController` now sets `SettingsRefusal`.
- **Settings and picks:** added `PickedBranch`, the computer-file field, validation and store round-trip, the branches endpoint, default-branch pick removal, new-pick-only checks (400/502), and the new `ProjectView` fields.
- **Startup:** `Program.cs` now waits up to ten seconds for the first reads before ending interrupted runs; `DataFolder` gains `SharedFileCopies`; DI registers the new services.
- **Front end:** added `branchList.ts` and its Vitest tests, the branch combobox/listbox picker with debounce and keyboard handling, the read line and problem, `settingsRefusal` through the board/run panels, and merge notices.
- **Tests/docs:** added `RepositoryFilesTests`, `SharedFileCopiesTests`, `CardBoardsTests`, `RunsControllerTests`, new cases in the existing suites, the integration merge-notice case, Playwright fixtures/specs, and the ADR-012 addendum/dated marks, RUN_STORE_DESIGN §24 and README updates.

2. Assumptions:
- `IListedProjects.ReadAsync` returns per-pick results (`PickedBranchRead`) rather than bare sentences, so a save can tell 400 (missing branch) from 502 (unreachable).
- A pick equal to the default branch is stored as the null/default pick, so dropping it on save leaves the existing copy usable by the view.
- `SharedFileCopies` gained two small members beyond the card’s list, `FindAny` (for the rule-3 reason) and `KeepOnly` (pruning), called from `ListedProjects.ReadAsync`.
- The branches endpoint calls `HeadAsync` for the default branch as well as `BranchesAsync`, since only the latter returns names.
- `ListedBoards.Owners` includes the shipped board’s owner through `All`, preserving the picker’s previous behaviour when no project lists a board.
- The locked `docs/ADR-012-connectors-not-a-host.md` was changed only by a dated addendum and dated marks; it needs the run’s Allow.
- I ran the full unit suite, the changed integration tests, `npm run build`, `npm run lint`, `npm test`, and the settings/board Playwright specs (including the new ones), rather than the entire integration and browser suites, per the narrowest-check rule.