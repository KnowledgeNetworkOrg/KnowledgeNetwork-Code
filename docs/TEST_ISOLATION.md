# What the tests share, and how each thing is kept apart

A full integration suite can be run several times at once. This document lists everything those
runs can share — with each other and with the machine — says which tests touch it, how it is kept
apart today, and what keeps it apart or why it must stay shared.

Written 2026-10-29 for #738, on `main` at `66d8a735`, on a 32-logical-processor Windows machine.
The port blocks, the temp roots and the naming of a collision are #722's; this document covers
what #722 did not.

## In short

- **A run claims a block of ports and a root folder of its own.** `five-at-once.ps1` gives each
  suite a block and a temp root, and the suite names a collision rather than retrying it.
- **Within a process, everything else is either per test or per repository.** Throwaway folders
  and repositories are made per test and deleted when it ends.
- **Four things are shared on purpose:** the port-block folder under `%TEMP%`, the git
  configuration the process gives every git program, the one give-up time every wait uses, and the
  emptying of every SQLite pool, which runs alone in its process.
- **Two things are not isolated, and why:** the person's configuration folders that the real-agent
  tests read, and a snapshot's `.received.txt` when a test fails.

## The inventory

| Shared thing | The tests that touch it | Kept apart how | Why, or what would keep it apart |
| --- | --- | --- | --- |
| Loopback ports 20000–20099 | `PageServerTests`, `AddressProbeTests`, `ButtonListener`, and every test that starts an address or a listener | Per run: a process claims one ten-port block through an exclusive file, and takes free ports from it | Enough. No test binds a port any other way; there is no listener in the test projects that does not come from `LocalAddresses`. |
| `%TEMP%\kn-tests-port-blocks` | `LocalAddresses` alone | Machine-wide, and must be | The one place two runs agree who owns which block. A file per block, held open for the life of the process. Nothing else reads or writes it. |
| The temp root: `KN_TEST_TEMP_ROOT`, or `%TEMP%\kn-tests` when it is unset | Every test that makes a folder, through `TempFolder` | Per run when `five-at-once.ps1` sets the variable; otherwise the parent is shared and each folder under it is random | Enough: folder names carry a random part, so two runs never make the same folder even under one parent. A leftover is named and kept, never deleted. |
| Folders under the temp root: working copies, record folders, clones, judge folders, the git configuration folder | `TempRepository`, `TempOriginRepository`, the run coordinator's tests, the judge's tests, `GitSettingsOff` | Per test, or per process for the git folder: made under the run's temp root, deleted when the test or process ends, with read-only flags cleared first | Enough. |
| The prepared repository template, one per process per shape | `TemplateRepository`, `PreparedOriginRepository`, and the tests built on them | Per process, under the temp root: built once under a static lock, and each test gets a copy in a folder of its own. The origin-bearing fixture copies a bare origin with its working copy, and rewrites the copy's remote to that copy's own origin, so a push reaches no other test | Deliberately shared: the start (init, identity, line endings, README, first commit) is the same for every test, and building it once is what leaves a test only the verbs its assertion names. A test writes only in its own copy. |
| SQLite files and their connection pools | `SqliteRunStoreTests`, `RunsDatabaseWipeTests`, `ConfiguredListedBoards`, every test built on a store | Per test folder; `SqliteFiles` lets go of that folder's connections only, and `ConfiguredListedBoards` lets go of its own | Enough. A pool belongs to one connection string, so a test touches no other test's pool. |
| Every pool in the process, emptied at once | `RunsDatabaseWipeTests` alone | Per process, and serialised inside it: the class joins the named collection `TestsThatEmptyEverySqlitePool`, which runs it alone | The narrowest it can be. Emptying every pool is how the wipe deletes its files on Windows; done beside another test it breaks that test mid-query. Two processes at once are unaffected: each has its own pools. |
| The git configuration every git program reads (`GIT_CONFIG_GLOBAL`, `GIT_CONFIG_NOSYSTEM`, and ten `GIT_CONFIG_KEY_n`/`GIT_CONFIG_VALUE_n` entries) | Every git program the suite starts, the product's own clones included | Not read from the machine: the process points git at a global file of its own, holding only `receive.autogc=false` (the program that receives a local push is not handed the `GIT_CONFIG_*` entries), and turns the system file off, then sets what the suite needs — no tidy-up, no signing, no credential helper, no hooks, `core.autocrlf=false`, `core.longpaths=true`, `init.defaultBranch=main` | Deliberately process-wide: a person's signing key, hooks path or credential helper can fail a test, and the second program git starts after a commit is pure cost. It writes only under the run's temp root, and that folder is deleted when the process ends; a folder that cannot be deleted is a leftover the suite names. If the file cannot be made at all, the person's global file is still read, and the system file is off either way. |
| Git identity, line endings and the first branch name | Every test with a real repository | Per repository: `TempRepository` sets `user.name`, `user.email` and `core.autocrlf=false` locally; `TempOriginRepository` and `PreparedOriginRepository` set `user.name` and `user.email`; the process sets `core.autocrlf`, `init.defaultBranch` and `core.longpaths` for every git program | Enough for what the tests decide, so a test does not depend on how the machine is configured. |
| `KN_TEST_PORT_BLOCK`, `KN_TEST_TEMP_ROOT`, `KN_COUNT_LAUNCHES`, `KN_RUN_AGENT_TESTS`, and the `GIT_CONFIG_*` family above | `LocalAddresses`, `TempFolder`, `RealGitRunnerBuilder`, `Toolchain`, `GitSettingsOff` | Read once per process (see the statics below); `five-at-once.ps1` sets the first two for each run | Enough. Two runs cannot inherit each other's value: each is a separate process started with its own. `KN_COUNT_LAUNCHES` is the exception: `count-git-launches.ps1` runs one suite at a time, because several would append to one launch file. |
| Process-wide statics: `LocalAddresses.Block`, `LocalAddresses.next`, `TempFolder.Parent` | Every test that needs a port or a folder | Per process by construction | Enough. The block and the parent are fixed at first use and each process is one suite; the next port is a counter, so it moves within the process by design. |
| Fixed names under `%TEMP%` (for example `kn-data`, `kn-user`, `kn-layout`, `kn-discard-stuck`, `kn-discard-failed`, `kn-discard-{id}`, `kn-owned-folder`, `kn-workspaces-not-created`, `kn-page-server-unused`, `kn-data-mine`, `kn-data-theirs`, `no-such-directory-2c9f41`) | Tests that assert or resolve a path: `DataFolderTests`, `UserFolderTests`, `OrchestrationServiceCollectionExtensionsTests`, `RunsDatabaseLayoutTests`, `RunCoordinatorCancelAsyncTests`, `RunCoordinatorDiscardAsyncTests`, `RunCoordinatorEndInterruptedRunsAsyncTests`, `WorkspaceProviderTests`, `PageServerTests`, `StreamingProcessRunnerTests` | Not shared: each is a value a test compares or hands to a stand-in, and nothing makes a folder at that name | Nothing to isolate today. Apart from the port-block folder and the default temp parent, no `Directory.CreateDirectory` call in either test project names a fixed path, and the stand-ins that receive one never make it. A product path that created or removed the folder would make two runs meet; none of these tests reaches one, and the 25-run sample showed no collision. |
| Files in `Recordings/`, `StandIns/` and the approved snapshots (`*.approved.txt`) | The unit tests' recorded texts, the fake agent, and every snapshot test | Read only, from the repository | Enough for reading. See "Not isolated" for what a failing snapshot writes. |
| The machine's processors, and `TestWaits.StuckAfter` (two minutes) | Every test that waits, and the suite's own parallelism | Per process; the wait is the one give-up time the tests share | The wait is not raised: it catches a test that is stuck, and on a loaded machine it can also fail one that is merely slow. That is why `five-at-once.ps1` is measured on an idle machine. It also caught a product bug in #738, where a pause the run was already waiting at carried no start time, so the wait could not see it as reached. |

## Not isolated, and why

- **The person's own configuration folders.** `ClaudeCodeHarnessTests` and `OpencodeHarnessTests`
  read the real `~/.claude` and `~/.agents/skills` (`ClaudeCodeHarnessTests` reads the folder
  `CLAUDE_CONFIG_DIR` names when it is set, and `~/.claude` otherwise), and `PersonSetupFiles` reads
  the real profile folder; `UserFolderTests` resolves the profile path. This is the subject of
  those tests — that the tool does not see the person's instructions, styles or skills — so a
  throwaway folder would prove nothing. The tests that start a real agent run only when
  `KN_RUN_AGENT_TESTS=1` and that agent is installed.
- **A snapshot's `.received.txt`.** On a mismatch Shouldly writes one beside the approved file,
  inside the repository. Two suites failing the same snapshot at once would write the same path,
  and the last write wins: only one received text survives. It happens only on a failure, the file
  is in `.gitignore`, and a run that fails is not the case this document is about.

## How this was checked

Each row was read from the code rather than assumed:

- **Ports.** Every `new HttpListener` and `new TcpListener` in either test project, other than the
  ones inside `LocalAddresses`, was searched for: there are none.
- **Fixed paths.** Apart from the port-block folder and the default temp parent, every
  `Directory.CreateDirectory` call in both test projects was read: each takes a folder a builder
  made, none a fixed name. Each fixed name is compared with, or handed to a stand-in that only
  records it.
- **Pools.** `ClearAllPools` appears in `RunsDatabaseWipeTests`; `ClearPool` appears in
  `SqliteFiles` and in `ConfiguredListedBoards`.
- **git.** Every write to the environment or to a repository's config was listed: one module
  initialiser, `GitSettingsOff`, giving git its own global file and ten settings; the throwaway
  repository builders, the `WorkspaceProviderTests` helper and `RunsDatabaseWipeTests` setting
  identity, with only `TempRepository` setting line endings locally; and the product's own
  `-c credential.interactive=false`.
- **Environment.** Every `SetEnvironmentVariable` call and every variable the suite reads was
  listed: the four in the row above, the `GIT_CONFIG_*` family, and `CLAUDE_CONFIG_DIR` above.

To re-check after a change, search the two test projects for `HttpListener`, `TcpListener`,
`CreateDirectory`, `ClearAllPools`, `ClearPool`, `SetEnvironmentVariable`, `GIT_CONFIG`,
`GetTempPath`, `SpecialFolder`, `GetEnvironmentVariable` and `static readonly`.

## How the old timings were checked

The timings recorded on 2026-10-27 and 2026-10-28 were taken on a machine that was doing other
work, so they cannot be compared with a quiet one. On 2026-10-29 the code as it stood at
`fa922239`, before the in-memory-commit cards, was built in a worktree and run here: 967 tests in
42 s, 957 passed and 10 skipped, and five suites at once passed in 125 s. The 2026-10-27 results
kept in `src/tests/TestResults` (which git does not carry) record 25,148 s of test time for the
22:45 run, 6,255 s for the 21:22 run and 5,469 s for the 23:42 run — the same code, a 4.6× spread.
The tests that blew up are the ones that start git programs and touch files; the ordinary tests
were no slower than today.

## Running several suites at once

`src/tests/five-at-once.ps1` runs the full integration suite several times, capped at a number at
once, and prints the cap it used. A failure whose message starts `Test resource collision:` is a
finding, naming the shared thing, and is not retried.

The 25-run sample was taken on 2026-10-29 at `e2f6e39a`: five invocations of five suites at once,
25 runs, 0 failed, 965 tests and 955 passed in each. The machine was idle when the sample started
(5.5% average over five readings); the five suites themselves averaged 38% CPU while they ran,
which is their own load. Each invocation took 166.9, 165.8, 175.3, 178.0 and 180.7 s. No run
reported a collision and none left its temp root behind. The 10 skipped in each run are the
real-agent tests, which run only when `KN_RUN_AGENT_TESTS=1` and the agent is installed. The
machine was slower than for the first sample earlier that day, where one suite alone took 32 s
against 50 s here; every invocation still passed. The drift is the machine, not a run left behind.
The numbers above came from the script's console output; those results were not kept.
