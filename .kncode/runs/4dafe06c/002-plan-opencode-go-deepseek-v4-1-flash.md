1. In `RunEventHubTests`, replace both timed `Task.Run` watchers with a directly held enumerator: call `MoveNextAsync().AsTask()` on the test thread before publishing/closing, remove both `Task.Delay(100)` calls, await the pending moves through `TestWaits.StuckAfter`, and dispose each enumerator.
2. Plant a bug that stops a waiting watcher being reached or ended, run the two rewritten tests to see them fail, restore the product code unchanged, and record the observation for the pull request.
3. In `StreamingProcessRunnerTests`, delete the `Duration < 20 s` assertion and keep the `TimedOut`, null exit-code and not-succeeded checks.
4. In `TempFolder`, keep the constructor signature and prefixes but create `%TEMP%\kn-tests\` plus a random-named child inside it; retry deletion a few times with a short back-off and read-only clearing, then report the path and reason through a guarded xUnit diagnostic message without failing the test.
5. Add `clean-test-folders.ps1` at the repository root: dry run by default, `-Delete` to act; print count and total size before deleting; target day-old folders under `%TEMP%\kn-tests` and day-old direct `%TEMP%` folders matching the hard-coded 26 prefixes; refuse the live `kn-merge-`, `kn-step-`, `kn-pr-` and `kn-aside-` items and nothing else.
6. Check the longest test temp path still fits Windows limits (the new parent adds only `kn-tests\`), build both test projects, run both suites, confirm no `Task.Delay` remains in `RunEventHubTests`, and capture the script's dry-run output for the pull request.

Files: `src/tests/KnowledgeNetwork.Orchestration.UnitTests/Runs/LiveUpdates/RunEventHubTests.cs`; `src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Processes/StreamingProcessRunnerTests.cs`; `src/tests/KnowledgeNetwork.Orchestration.TestSupport/Files/TempFolder.cs`; `clean-test-folders.ps1` (new).

Out of scope: no product change, so `RunEventHub` and the rest of `src/backend` stay untouched; only the four files above change; the prefixes and `TempFolder`'s constructor stay as they are; the live tool's `kn-merge-`, `kn-step-`, `kn-pr-` and `kn-aside-` temp items and everything else in `%TEMP%` are never touched.

Verify: Seed an old folder under `%TEMP%\kn-tests\` and an old `%TEMP%\kn-merge-...` folder, then run the script without a switch: a person sees it report one folder and its total size, delete nothing, and leave the `kn-merge-` folder alone; then both suites pass without the short pauses.
```
dotnet build src/KnowledgeNetwork.sln
dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests
dotnet test src/tests/KnowledgeNetwork.Orchestration.IntegrationTests
powershell -NoProfile -ExecutionPolicy Bypass -File clean-test-folders.ps1
```

Assumptions: the card does not name the script, so I will use `clean-test-folders.ps1`; "older than a day" means `LastWriteTime` older than 24 hours; deletion retries will be five attempts with a 50-200 ms back-off; "xUnit's diagnostic message" will be `TestContext.Current.SendDiagnosticMessage`, guarded so reporting cannot fail a test; the pre-card prefix sweep stays in the script on every run (it only looks at direct `%TEMP%` children, so it is safe without a marker file); the four live prefixes are refused even if found under `kn-tests`; the random child name uses `Path.GetRandomFileName()` to keep paths close to their old length.