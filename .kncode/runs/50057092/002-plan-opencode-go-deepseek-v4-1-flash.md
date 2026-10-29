Chosen option: **1 — make the suite safe to run several times at once.** Ports and temp roots are shared state that can be isolated directly, and #696/#728 already removed the timing flakes that made load look unsafe; capping the check would hide collisions rather than name them.

1. Record the choice and its reason in `src/tests/five-at-once.ps1`'s header, the in-repo home of #656's check, and repeat it in the pull request body so #656 can carry it.
2. In `LocalAddresses.cs`, divide 20000-20099 into ten blocks of ten and claim one block per test process at startup with an exclusive lock file under `%TEMP%\kn-tests-port-blocks`, honouring `KN_TEST_PORT_BLOCK` as the preferred block and falling back to the process id.
3. Make every block-exhaustion or bind loss throw an `InvalidOperationException` beginning `Test resource collision:` and naming the block range, the port, and the lock folder; keep five bind attempts but report the taken port after them.
4. In `TempFolder.cs`, resolve the parent from `KN_TEST_TEMP_ROOT` when set (fallback `%TEMP%\kn-tests`), create the parent and a fresh random child with a retry, and wrap creation failures in a `Test resource collision:` message naming the root and the variable; keep the existing delete retry and left-behind diagnostic.
5. In `five-at-once.ps1`, give each child a distinct `KN_TEST_PORT_BLOCK` and a GUID-named `KN_TEST_TEMP_ROOT` at `%TEMP%\kn-tests\five-at-once-<batch>\run-N`, refusing a temp root that already exists or holds files.
6. In the same script, scan console logs and TRX failure messages for `Test resource collision:`, report `Run N: collision (<named resource>)` as a finding with “do not retry”, still exit non-zero, and print each run's block, temp root, elapsed time and logical processor count.
7. After each batch, remove only empty run temp roots; a root that holds files is named as a leftover rather than deleted.
8. Keep the five-at-once expectation: five invocations of `-Runs 5` with fresh results folders; if a failure turns out to be a machine limit rather than a named collision, fall back to option 2, cap the number of suites, and record the measured reason in the header.
9. Confirm the 25-run sample leaves no new `%TEMP%\kn-tests` leftovers and that the streaming test passes under load; treat any new streaming failure as a new symptom to reproduce, not the old stopwatch bug.

Files: `src/tests/KnowledgeNetwork.Orchestration.IntegrationTests/Support/Conditions/LocalAddresses.cs`; `src/tests/KnowledgeNetwork.Orchestration.TestSupport/Files/TempFolder.cs`; `src/tests/five-at-once.ps1`.

Out of scope: The suite's git cost (#704) and the engine's own ports and processes.

Verify: Run five suites together five times in a row: each invocation prints `5 runs …; 0 failed`, and a deliberately held port or bad temp root produces a message naming the block/root rather than a bare test failure; the streaming test passes each time.

```
dotnet build src/KnowledgeNetwork.sln --nologo
dotnet test src/tests/KnowledgeNetwork.Orchestration.UnitTests --nologo
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/five-at-once.ps1 -Runs 5 -Results src/tests/TestResults/five-at-once-1
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/five-at-once.ps1 -Runs 5 -Results src/tests/TestResults/five-at-once-2
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/five-at-once.ps1 -Runs 5 -Results src/tests/TestResults/five-at-once-3
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/five-at-once.ps1 -Runs 5 -Results src/tests/TestResults/five-at-once-4
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/five-at-once.ps1 -Runs 5 -Results src/tests/TestResults/five-at-once-5
powershell -NoProfile -ExecutionPolicy Bypass -File src/tests/count-git-launches.ps1 -Check src/tests/test-launch-exceptions.csv
```

Assumptions: #656 is the card that owns the check, and because its body lives only on GitHub the in-repo record is the script header plus the pull request body; the 25-run sample means five invocations of `-Runs 5`, not one `-Runs 25`; ten blocks of ten ports are enough because only a few integration test classes use `LocalAddresses` at once; `KN_TEST_TEMP_ROOT` and `KN_TEST_PORT_BLOCK` are optional so plain `dotnet test` still uses `%TEMP%\kn-tests` and a pid-preferred block; the option 2 cap is only the documented fallback if 5×5 fails on machine limits, not the chosen design.