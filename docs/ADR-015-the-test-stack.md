# ADR-015 — The C# tests use xUnit v3, Shouldly, NSubstitute, Verify and a fake clock

*(Changed 2026-10-16 by the addendum of that date: snapshots are Shouldly's `ShouldMatchApproved`,
and Verify is not used. The title keeps its first wording.)*

Decided 2026-10-14 by the owner, who asked for the C# test suite to be refactored and chose its
libraries; the plan that carries it out was agreed on 2026-10-15 (epic #466, card #455). Status:
**accepted. Built card by card by #456 to #461 and #467; a dated mark beside this line says when
the last has merged.** *(Built 2026-10-16: the last card, #461, merged that day through #482.
No test file uses xUnit's plain `Assert` any more, and `TestRulesTests` keeps it so.)*

The rules a test author follows are in `CONTRIBUTING.md`, "How tests are written". This record
decides the libraries those rules use, and why.

## In short

- **xUnit v3** runs the tests, in place of xUnit v2.
- **Shouldly** writes the checks, in place of xUnit's `Assert`.
- **NSubstitute** makes the simple fakes, and its analyzers' findings are build errors.
- **Verify** keeps a long text, such as a prompt or a pull request description, as a snapshot file
  next to its test. *(Changed 2026-10-16 by the addendum of that date: Shouldly's
  `ShouldMatchApproved` keeps the snapshot, not Verify.)*
- **FakeTimeProvider** stands in for time wherever a test waits on a timer.
- **What a test proves does not change.** Real git, real SQLite and real processes stay where a
  test is about them, and a fake that refuses calls or carries behaviour stays hand-written.

## The problem

Counted on `main` at `24f7be2`, 2026-10-15:

- **The tests are one flat folder** of 148 files: 1,542 tests in about 37,800 lines, with 42 shared
  helpers mixed in among them.
- **Setup is written out again in each file.** 21 test files keep their own private helpers that
  make a run or a step, 63 in all; `new AgentStepRunner(` appears 22 times in 10 files; the
  coordinator's tests build the coordinator through two private helpers, called about 260 times in
  24 files.
- **Every check is xUnit's `Assert`.** A failed `Assert.Equal` says what it expected and what it
  got, but not which value it was looking at, so a failure is read by opening the test.
- **xUnit v2 is finished.** Its last release was 2.9.3, on 2025-01-08; new work goes into v3.
- **Long texts are checked in fragments.** A prompt or a pull request description is tested by a
  few `Assert.Contains`, so a change elsewhere in the text passes unseen.
- **Time is hurried, not controlled.** `HurriedTime` runs timers a thousand times faster, but the
  waits are still real, so those tests depend on the machine's speed.

## The decision

### 1. xUnit v3 runs the tests

The package is `xunit.v3`. *(Changed 2026-10-16 by #456: the package is `xunit.v3.mtp-off`, the
same xUnit v3 without Microsoft's newer test platform. Plain `xunit.v3` 4.x runs on that
platform, and the .NET 10 SDK's `dotnet test` refuses it unless `global.json` opts in; #473 says
so.)* Its own version numbers run ahead of the name: it was at 4.0.2 on 2026-10-15, and that is
still xUnit v3; there is no v4. The test project builds as a program, as v3
needs. The `Needs…Fact` attributes keep skipping, not failing, a test whose program is missing.

### 2. Shouldly writes the checks

A check is written on the value it checks: `result.ShouldBe(3)`. When it fails, Shouldly names the
expression that failed, `result should be 3 but was 4`, so the failure says what broke without
opening the test. The owner knows it, so its failures are already familiar.

### 3. NSubstitute makes the simple fakes; its analyzers' findings are errors

A simple fake is one that returns fixed answers or records the calls it received. NSubstitute
makes one in a line, where a hand-written class takes a file.

NSubstitute can only stand in for a member it can override. Asked to fake one it cannot, the real
member runs, and NSubstitute either throws an error that names some other call or quietly sets up
a different call than the one written; either way the test proves less than it says.
`NSubstitute.Analyzers.CSharp` finds that misuse while building, and its findings are build errors
in the test project, so such a test fails the build.

A fake that carries behaviour (it scripts a sequence, holds state, or waits to be released) stays
hand-written: its code says what it does more plainly than a chain of NSubstitute setups would. So
does a fake that refuses calls, because it fails at the call itself, while the code runs. When it
is enough to know afterwards that an NSubstitute fake received nothing else, a shared helper
(#457) says so in one line.

### 4. Verify keeps long texts as snapshots

*(Changed 2026-10-16 by the addendum of that date: the snapshot is Shouldly's
`ShouldMatchApproved`, its files are `.approved.txt`, and Verify is not used. What a snapshot is
for, and how a new one is accepted, stand as written.)*

A test of a long text hands the whole text to Verify, which compares it with a `.verified.txt` file
beside the test. A change to the text then shows in a pull request as a readable difference, line
by line. A first run, or a mismatch, writes a `.received.txt` instead; it is never committed.

A snapshot is worth having only if it records what the code does, so a new one is accepted as
the code writes it; a fragment check stays where a test must say why a part of the text matters.
The rules are in `CONTRIBUTING.md`. Snapshot files must keep `\n` line endings on every machine,
and #456 adds a `.gitattributes` for that. (#449 met the same Windows line-ending trap in the
tests' throwaway repositories, and fixed it there by turning line-ending conversion off.)

### 5. FakeTimeProvider stands in for time

The coordinator already takes a `TimeProvider`. A test that waits on a timer gives it a
`FakeTimeProvider` and moves time on with `Advance`, so the test takes no real time and no longer
depends on the machine's speed. `HurriedTime` goes.

A short real wait that gives a background task time to act is not waiting on a timer, so the fake
clock cannot replace it. Those stay until a card of their own deals with them. *(Changed 2026-10-23
by the addendum of that date: the coordinator's tests wait on the run's own writes and background
work, and never time a run.)*

### 6. What does not change

- **What each test proves.** A converted test keeps its name, its why-comment and every check; it
  may gain a clearer failure message, never lose a check.
- **Real git, real SQLite and real processes**, where a test is about what they do.
- **The rules on test names and on one type per file** (`CONTRIBUTING.md`, "Test names", "Test
  classes and files"), and the checks of them in `TestNamingTests`, which #456 renames
  `TestRulesTests`. #456 and later cards add checks beside them, listed in `CONTRIBUTING.md`.
- **Two styles live side by side** until each area is converted, so no card has to convert a file
  it only touches; the rule is in `CONTRIBUTING.md`, and the order is epic #466's.

## Considered, and not taken

- **Staying on xUnit v2.** It works today, but it is finished, and every later year of tests would
  have to move anyway.
- **TUnit.** Faster, because it finds tests while building, but moving to it means rewriting every
  test's attributes and set-up, where v3 changes little.
- **MSTest or NUnit.** Nothing to gain over xUnit, and a rewrite to get it.
- **FluentAssertions v8.** It needs a paid licence for commercial use since v8 (January 2025).
- **AwesomeAssertions**, the free continuation of FluentAssertions v7. Sound, but the owner knows
  Shouldly, and the two do the same job.
- **Moq.** In August 2023 two releases, 4.20.0 and 4.20.1, shipped SponsorLink, a hidden check
  that hashed each developer's git email and sent it off; 4.20.2 took it out after an outcry. The
  owner rejected Moq for that, and because its releases rest on a single maintainer.
- **Keeping the hand-written fakes for everything.** They stay where they carry behaviour (§3); for
  a fake that only returns an answer, a class per fake is the repeated setup this record is about.

## What it costs, honestly

- **One large move.** Installing v3 and moving 146 of the test project's 148 C# files (#456)
  touches nearly every file, so it runs alone.
- **Two styles side by side** until the last area is converted. A reader meets `Assert` in one file
  and Shouldly in the next.
- **Feature cards that add or edit a file in the test project wait** from #456's start until the
  last stage has merged (epic #466).
- **Snapshots must be read.** A snapshot that changes is a difference a reviewer reads, and one
  accepted without reading proves nothing.
- **Five more packages** to keep up to date in the test project. *(Changed 2026-10-16 by the
  addendum of that date: four, since Verify is not used.)*

## Still open

- **The short real waits** that give a background task time to act (in the coordinator's tests,
  `RunEventHubTests` and `StreamingProcessRunnerTests`). They wait on threads, not timers. A card of
  their own if they prove flaky. *(2026-10-23: the coordinator's did, under a full suite on a busy
  machine. They are integration tests now, and wait on the run's own writes and background work
  instead, by the two addenda of that date. `RunEventHubTests` and `StreamingProcessRunnerTests`
  keep theirs: never seen to flake.)*
- **The front-end tests** are not covered by this record.

## The cards, in order

This list is the order as agreed on 2026-10-15. Epic #466 holds the order and why, and wins where
the two differ.

1. **#455** — this record and `CONTRIBUTING.md`'s "How tests are written". By hand: it edits
   locked files.
2. **#456** — xUnit v3 and the libraries, and every test file moved to the folder that mirrors the
   code it tests. Runs alone.
3. **#457** — shared builders, the fake clock and the "no other calls" helper; beside it **#458**,
   the Agents, Processes and Power tests, which need none of #457.
4. **#459, #460, #467 and #461** — the remaining areas, side by side: the small folders, the
   coordinator, the step runner, and the rest of `Runs/`.

## Addendum, 2026-10-16 — snapshots are Shouldly's, and Verify is not used

Decided 2026-10-16 by the owner, when #456's run stopped on it.

**What happened.** Every Verify release since 33.0.0 (2026-09-12) carries a build-time check for
the Open Source Maintenance Fee: a build that references Verify fails (SC021) until the project
declares a fee status (that it sponsors VerifyTests, has a private arrangement, is exempt, or
opts out with a warning that it breaches the licence), and an exemption ends at most 12 months
out, after which the build fails again until it is renewed. This project owes nothing, but
the declaration is a statement about the owner's finances that a run may not make, and a yearly
renewal that breaks the build when forgotten. Releases on or before 2026-09-01 carry no fee, but
pinning one freezes the library.

**The decision.**

- **A snapshot is Shouldly's `ShouldMatchApproved`**, which Shouldly 4.3.0, already in this
  stack, ships. It works as §4 says of Verify: a test hands it the whole text; it compares it with
  `<TestClass>.<TestMethod>.approved.txt` beside the test file; a first run or a mismatch writes
  `<TestClass>.<TestMethod>.received.txt` beside it and fails, printing the difference. A test run
  once per input names each file with `WithDiscriminator(…)`.
- **Every call passes `NoDiff()`,** so a failing snapshot never opens a comparison program on the
  machine running the tests, a run's included.
- **A snapshot taken inside a shared helper passes `UseCallerLocation()`.** Shouldly names the
  file after the first method on the call stack that is not its own, so without it every test
  using the helper would share one file named after the helper.
- **Line endings.** Shouldly ignores line endings when it compares, and writes the text as the
  code produced it, so a text built with `Environment.NewLine` is written with `\r\n` on Windows.
  The `.gitattributes` #456 adds keeps `*.approved.txt` at `\n` in the repository, so the files
  read the same on every machine.
- **A received file is never committed** because #456 adds `*.received.*` to `.gitignore`: a
  run's step commits every file it finds, and a failing snapshot writes one into the source folder.
- **Shouldly finds the test's folder from its debug information.** It cannot when the test
  project is built without a PDB (`DebugType` `none`), or with deterministic source paths
  (`ContinuousIntegrationBuild` or `DeterministicSourcePaths`) unless `SHOULDLY_SOURCE_PATH_MAP`
  is set. The repository sets none of these today; a build setup that does must allow for it.
- **Verify is not installed,** and the test project gains four packages, not five.

Tried before deciding, in a throwaway xUnit v3 project (`xunit.v3.mtp-off` 4.0.2, Shouldly 4.3.0):
a missing approved file fails and writes a received file; accepted, the test passes; a changed text
fails with the difference; an `async` test and a test run once per input both find their files;
an approved file with `\r\n` still matches.

**Considered, and not taken.**

- **Declaring an exemption to Verify's fee.** True for this project, but renewed yearly or the
  build fails, and only a person may declare it. Opting out instead passes the build only with
  a warning that the project breaches Verify's licence.
- **Verify 32.0.0, the last release before the fee.** Free, but frozen: no fixes, and built
  against an older xUnit v3 than this stack's.
- **Snapshooter.** Free (MIT) and reads plain text as written, but keeps its files in a folder of
  its own rather than beside the test, adds Newtonsoft.Json, and rests on one maintaining company.
- **A helper of our own.** About forty lines, but Shouldly already ships it.
- **No snapshots.** The prompts and pull request descriptions would stay checked in fragments, the
  problem this record names.

## Addendum, 2026-10-23 — unit tests and integration tests are two projects

Decided 2026-10-23 by the owner, who asked for the integration tests to be split out into a
project of their own (#619), done by hand rather than by a run.

**What happened.** The suite had grown to about 2,700 tests in one project, taking some 26 minutes
for one `dotnet test`. Nothing said which tests touched the real world: the `Needs…Fact`
attributes marked about 400 of them, but only so a machine without git or node skips them. Four
coordinator tests that walk a real run timed out while the whole suite ran beside them, and
stopped the Checks of #583, #589, #609 and #612 for changes that never touched them.

**The decision.**

- **Two test projects and a library.** `KnowledgeNetworkCode.Orchestration.UnitTests` checks one piece
  with stand-ins around it; `KnowledgeNetworkCode.Orchestration.IntegrationTests` checks pieces working
  together for real (real git, a real SQLite file, a started program, a real port, a run walking
  in the background); `KnowledgeNetworkCode.Orchestration.TestSupport` holds the helpers both use.
  `CONTRIBUTING.md` says which a test is.
- **The boundary keeps itself.** The helpers that touch the real world live only in the integration
  project, so a unit test that reaches for one does not compile.
- **A partial test class moves whole**, since its parts share private helpers; a class whose tests
  are of both kinds keeps its name in both projects, each with its own kind.
- **The test rules run in each project** from one base class in `TestSupport`; the rules that are
  not about one project (the engine's areas, the locked list, `TestSupport`'s own files) run once,
  from the unit project. The rule for areas converted to Shouldly became one rule, since every
  area was.
- **A change is checked by both**, the unit tests first, so a broken rule fails in seconds, then
  the integration tests on their own.

**Considered, and not taken.**

- **One project with a trait** (`[Trait("Kind", "Integration")]` and a filter), #619's first
  version. It keeps one build and needs no library, but the boundary is a label a test can forget,
  checked only by a rule; a project boundary is checked by the compiler.
- **Moving tests from integration to unit**, by giving them stand-ins in place of real git or a
  real run. Worth doing area by area (#577 counts the overlap), but not in a move that should
  change no test.

**What it costs.** Every C# test file moved, so open branches that add or edit a test need a
rebase onto it. The integration project's longest output path, `bin/Debug/net10.0/` and its
program, is 22 characters longer than the old project's: 200 characters in the owner's checkout
and 207 inside a run's working copy, 53 under Windows' 260. Past it, `dotnet test` cannot start
the test program ("The filename or extension is too long"), and run any other way the tests that
hand node a path from `AppContext.BaseDirectory` fail, because that path then starts `\\?\`, which
node cannot open. A checkout in a longer folder has to be moved somewhere shorter.

## Addendum, 2026-10-23 — a run in the background is waited on, never timed

Decided 2026-10-23 by the owner, who rejected a longer time limit on the coordinator's waits
("timed tests are bad design") and asked for them to be rethought (#620), done by hand rather than
by a run.

**What happened.** A coordinator test starts a run, which walks its steps on a background task, and
then waits for it to get somewhere. The shared waits read the run's stored row every 50 ms and gave
up after 100 tries, about five seconds ("The run never settled."). On a machine kept busy, four of
them failed every time, and they had stopped the Checks of #583, #589, #609 and #612. Raising the
limit to 30 seconds made them pass, but a longer guess is still a guess.

**The decision.**

- **The coordinator says when a run's work is at rest.** `RunCoordinator.WorkUnderWay(id)` is the
  run's background work under way, its pass and the rest of a cancel that answered before the pass
  came to rest, as a task that finishes once all of it has, down to offering the queue its room; a
  finished task when there is none. The coordinator keeps that work by run until it has finished,
  apart from the run's attempt, which a cancel forgets a moment before its own last steps. Nothing
  in the coordinator reads it. `RunCoordinator.AllWorkUnderWay()` is every run's work as one count,
  which rises for a run the queue starts before it falls for the pass that started it, so a look
  run by run cannot read that handover as nothing under way. Together they replace
  `PassesUnderWay`, a count only the tests read, and are the one change outside the tests.
- **The tests' store says when it is written.** The coordinator's tests hand their SQLite store to
  the coordinator inside a `WatchedRunStore`, which only listens: it wakes a waiting test at each
  write, and knows the coordinators built over it.
- **A wait looks again only when something happened**: a write, or the work under way coming to
  rest. It returns as soon as the run is where the test waits for it. Once no pass of any run is
  under way, nothing but the test can move a run, so a run that is not there, and not waiting in
  the queue, fails the test at once with its state and the step it rests on. `WaitForEnd`,
  `WaitForDecide` and `WaitForApprove` also wait for that pass to come to rest, so what the test
  does next does not meet its end. `Cleared` discards a run, and when the discard is refused because
  the run has not ended, cancels it, waits for its work and discards it again.
- **A step a test holds open says so itself,** through a signal on its stand-in, and the fake
  clock of the silence watch says each time the watch waits on it, so a test moves it on one look
  at a time.
- **One hang limit.** The integration project's `hang-limit.runsettings` gives every test ten
  minutes: past that it is stopped, named, and a dump of the test process shows where it was
  stuck. It is the only limit on a run, and the plain `dotnet test` carries it. Waits on a
  stand-in's own signal (a step held open, a working copy being made) keep their limit of a few
  seconds, as before: they wait on the stand-in, not on the run.

**Considered, and not taken.**

- **A longer limit on the same loop** (30 seconds, tried 2026-10-23): passes on a busy machine
  today, fails on a busier one tomorrow, and makes every truly stuck test slower to report.
- **Waiting only for the work to come to rest.** Simpler, but a test that holds a step open, or a
  pass that ends only after the test acts, would never see it rest; the writes cover those.

**What stays.** Eight short real waits that show something did *not* happen (a held merge is still
held, a queued run still waits, the silence watch did not stop a step) keep their 200 ms. On a slow
machine they prove less, but none can fail a change that is right, so none is the problem this
addendum names.

## Addendum, 2026-10-24 — one give-up time, two minutes

Decided in card #642, after the integration tests stopped the Checks of #401 and #636 on a busy
machine, on tests those changes never touched.

**What changes.** The previous addendum said waits on a stand-in's own signal "keep their limit of
a few seconds". Those limits, 91 of them typed by hand as 10 or 5 seconds around real `git` work, were
what failed: a test that takes under a second alone took more than ten on a loaded machine. They
are now one value, `TestWaits.StuckAfter` (two minutes, in the integration project's
`Support/Conditions/`), and the unit project's `TestRulesTests` refuses a `.WaitAsync(TimeSpan.From…)`
anywhere in the integration project. Two minutes is long enough never to time a slow test and short
enough that a stuck one is still named on its own, rather than left to the ten-minute hang limit,
which ends the whole run.

**The process runner's time limit is tested on a pretend clock.** `ProcessRunner` takes an optional
`TimeProvider` (the real clock when none is given), so its time-limit test runs out the limit only
once the program has started, however slowly that is.

## Addendum, 2026-10-26 — the run-state waits give up too, in two minutes

Decided in card #696, after two planted silence bugs twice stalled a whole integration test command
for ten minutes instead of failing one test, and a queue bug kept the Coordination tests running for
over six minutes before it was stopped by hand (#683).

**What changes.** The 2026-10-23 addendum left `RunCoordinatorTestsBase.WaitUntil` with no give-up
time. The other run-state waits, `WaitForEnd`, `WaitForDecide`, `WaitForApprove` and `WaitForClose`,
are built on it, as are about sixty direct calls; `Cleared` already gives up through `Rested`. It
failed at once only once the run's work had come to rest without getting there and the run was not
waiting in the queue; while a step was held open, or a run never came to rest, it looped for ever,
and the ten-minute hang limit then ended the whole run. `WaitUntil` now gives up at
`TestWaits.StuckAfter`, two minutes from the call, failing the test that waited with its state and
the step it rests on. It still looks again on every write and every rest; the give-up time is a
timer only because in the stuck case nothing is written and nothing comes to rest, so nothing else
would ever wake the wait to see it.

A wait on the run's work coming to rest, in `AtRest` or `Discarded`, is not changed by this card;
the ten-minute hang limit remains its outer net, and it is left for a follow-up card.

**A wait that moves the pretend clock also stops after a bounded number of looks.**
`MostPollsWaited`, beside `SilencePoll`, allows twenty looks that do not reach the state, ten
pretend minutes, counted per call over every look made with a clock; the next look may still pass.
Past it the wait fails the same way, naming the cap. A look on a pretend clock can come back at
once, so a timer alone would never fire there; the deadline is still checked on every look, and the
cap fails a missing note in seconds rather than two minutes. Every caller that passes a clock stays
well under twenty looks.

**This is not the 30-second limit the 2026-10-23 addendum rejected.** That was a longer guess on
the same loop: it fails a busier machine and delays every truly stuck test. This is the shared
two-minute give-up time the 2026-10-24 addendum set for stand-in waits: it names the test that
waited rather than ending the run, and the waits still look again on writes and rests.

**The ten-minute hang limit is no longer "the only limit on a run".** It stays as the outer net for
anything else that never comes back, its setting unchanged in `hang-limit.runsettings`.

**The 2026-10-24 addendum names the wrong home.** `TestWaits.StuckAfter` is in
`KnowledgeNetworkCode.Orchestration.TestSupport/Conditions/TestWaits.cs`, which both test projects
share, not in the integration project's `Support/Conditions/`. The rule that refuses a typed
give-up time is in the unit project's `TestRulesTests`, which checks the integration project's
files.
