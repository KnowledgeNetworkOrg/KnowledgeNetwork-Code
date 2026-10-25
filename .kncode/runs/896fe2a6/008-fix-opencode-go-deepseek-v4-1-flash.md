1. R0-1 fixed: added `MeasureAsync_AddedFile_CountsFilesAndLines` with the original 1 / 3 / 0 assertions at `StepCommitsTests.cs:112`.
2. R0-2 fixed: contract facts now check `AnythingChangedAsync` after staged/unstaged commits (`StepCommitsContract.cs:132`, `:148`), add `ChangedPathsAsync_CommittedFileChanged_NamesIt` (`:258`), and make fact 2's later commit stage only paths (`:56`).
3. R0-3 fixed: `HandMade` exempts both builder layouts via `BuilderFolders` (`TestRules.cs:271`), with messages updated (`:253`, `:261`).
4. R0-4 not fixed: Nit left alone as permitted; unchanged housekeeping at `InMemoryStepCommits.cs:151`.
5. R0-5 not fixed: Nit left alone; no CONTRIBUTING.md wording change beyond the card's requested edits (`CONTRIBUTING.md:180-201`).

Person's answer ("Allow the edit"): fixed — the permitted locked `CONTRIBUTING.md` changes are in the change; this step made no further locked edit.

Checks: `dotnet test` unit filtered to `InMemoryStepCommitsTests` and `TestRulesTests` (55 passed); integration filtered to `StepCommitsTests` and `TestRulesTests` (60 passed).

Assumptions: the `Measure` half belongs in a separate git-only test now that the contract fact uses `FileAsync`; and the two Nits were left untouched because the person's answer only allowed the locked edit.

<!-- kncode-findings
{"reports":[],"answers":[{"id":"R0-1","answer":"Fixed","because":"Added the git-only MeasureAsync_AddedFile_CountsFilesAndLines to StepCommitsTests.cs:112, keeping the original 1 / 3 / 0 assertions; the contract fact keeps the FileAsync check.","duplicateOf":null},{"id":"R0-3","answer":"Fixed","because":"HandMade now exempts both Support/Builders/ and the shared project\u0027s Builders/ via BuilderFolders (TestRules.cs:271) and the rule messages name its Builders/ folder (:253, :261).","duplicateOf":null},{"id":"R0-5","answer":"NotFixed","because":"Nit left alone: the CONTRIBUTING.md wrapping is unchanged in this round; the card\u0027s requested Builders bullet and contract exception are already in place (CONTRIBUTING.md:180-201).","duplicateOf":null},{"id":"R0-4","answer":"NotFixed","because":"Nit left alone, as the instructions allow: no code change was needed to answer this round (InMemoryStepCommits.cs:151 and the push lines are unchanged housekeeping).","duplicateOf":null},{"id":"R0-2","answer":"Fixed","because":"StageEverythingOff now asserts AnythingChangedAsync true and the stray file still on disk (StepCommitsContract.cs:132); StageEverythingOn asserts AnythingChangedAsync false (:148); added ChangedPathsAsync_CommittedFileChanged_NamesIt (:258); fact 2\u0027s later commit now uses StageEverything false with AlsoStage so the parent snapshot must supply README (:56).","duplicateOf":null}]}
-->
