# Contributing

How code in this repository is written. This applies to people and to the coding agents this
tool runs against its own cards.

## Names follow the domain

A name in code uses the word the rest of the tool uses for the same thing. If a run's steps are
called Plan, Edit, Review and Check, then the code that serves them says Plan, Edit, Review and
Check. It does not use older or private synonyms.

When the domain word changes, rename the code in the same change. A name that drifted from the
word everyone else uses is a bug, even though nothing fails.

Checked in review.

## Comments say why, and most code needs none

A comment carries what the code cannot: the reason it is shaped this way, the constraint it must
respect, the thing that was observed when it was written. Write one only where a careful reader
would otherwise get the code wrong. Plain code needs no comment, and a well-named member needs
no summary that repeats its name. When in doubt, leave it out.

A comment never:

- restates what the code below it does. A restatement goes stale the first time the code
  changes, and is wrong from then on;
- tells how the card, the run or the change came about. That is the commit's and the pull
  request's job. A pointer to the issue or ADR that decided something is fine; the story is not.

A fact gets one home. Decisions live in the ADRs, history in `PROJECT_HISTORY.md`, and a comment
that needs one points at it instead of telling the story again. When two comments in different
files would say the same thing, keep the one where the fact belongs and delete the other.

Checked in review: a needless comment is a finding, as much as a missing one.

## Test names

Every test is named in three parts:

```
Member_Context_ExpectedResult
```

- **Member**: the method or property under test, spelled exactly as it is in the code. The class
  is already named by the test class (`SqliteRunStoreTests` tests `SqliteRunStore`), so do not
  repeat it. Write `Constructor` for a constructor. A test checks one behaviour, on the member
  that decides it. When several members share a behaviour, test it once where it is decided,
  not once per caller.
- **Context**: the input or state that makes this case different. Use `Always` when the
  expectation holds whatever the input.
- **ExpectedResult**: what the member should do or return in that context.

Write each part in PascalCase, separated by single underscores. Keep each part short. The name
says *what* is checked, and most tests need nothing more. When the reason a test exists is not
plain from its name and body, a short comment at the top says why:

```csharp
[Fact]
public void Plan_CardHasNoBody_SaysNoDescription()
{
    // A blank card would otherwise reach the agent as an empty tag, and it would guess.
    ...
}
```

| Instead of | Write |
| --- | --- |
| `A_card_with_no_description_says_so_rather_than_handing_over_a_blank` | `Plan_CardHasNoBody_SaysNoDescription` |
| `A_gigantic_card_is_cut_down_with_a_note_rather_than_sent_whole` | `Plan_BodyOver100k_SaysHowMuchWasShown` |
| `Changing_is_handed_the_plan_that_was_produced` | `Edit_Always_IncludesPlanText` |

## Unit tests and integration tests

The C# tests are two projects, each run on its own (decided 2026-10-23, #619; ADR-015's addendum
of that date):

- **`src/tests/KnowledgeNetworkCode.Orchestration.UnitTests`** checks one piece of the tool with
  stand-ins for everything around it: no real git, no real database file, no started program, no
  real network port, no run walking in the background. Plain files in a throwaway folder are
  allowed. The whole project runs in about a second.
- **`src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests`** checks pieces working together
  for real: commits in a throwaway repository, a real SQLite file, a stand-in program actually
  started, a real local port, or a run walking its steps in the background.
- **`src/tests/KnowledgeNetworkCode.Orchestration.TestSupport`** is the library of helpers both use.
  It holds no test classes of its own. Two shared checks live there, each run by a test class in
  the test projects: `TestRules`, the written rules, and `StepCommitsContract`, the facts each
  project runs against its own step-commit store.

A new test goes where what it touches puts it: a rule or a decision is a unit test; a step that
really commits, a run that really walks, or a program that really starts is an integration test.
The helpers that touch the real world (`TempRepository`, the `Needs…Fact` attributes, the
coordinator's builder, `LocalAddresses`…) live only in the integration project, so a unit test
that reaches for one does not compile. A test class whose tests are of both kinds keeps its name
in both projects, each holding its own kind.

## What each test is for

The goal is the smallest suite that still proves every behaviour. A test earns its place only by
proving something no other test proves, at the cheapest level that can prove it (decided
2026-10-24, #645; the Lean tests epic, #658). In the heaviest integration test classes most of the
time went on tests that replay a whole run through real git to check one rule that another test,
or a unit test, could check alone. These rules keep that from coming back:

- **A rule is proven once, by a unit test on the code that decides it.** A prompt's wording, the
  verdict read from a reply, a sentence on the board, the buttons a step offers: each is tested
  where it is decided. Several cases of one rule are rows of one `[Theory]`, not copies of a test.
- **An integration test proves that real parts fit together:** a commit really written, a merge
  really made, a push, a program really started and stopped, a run really walking its steps. Its
  name's Context part, or a comment above it, says which fit it proves. It checks that a rule's
  answer arrives where it is used, not the rule's cases again.
- **A test sets up only what it checks.** Where a step reads what an earlier step wrote, the test
  writes those words in directly; it does not run the earlier steps to produce them.
- **No test repeats another test's deciding check.** Two tests of the same member that differ only
  in their input are one test with two rows.
- **A test waits on a signal, never on real time,** as "How tests are written" sets out below.
- **A test's cost is the work it does:** the git commands and other programs it starts, counted on
  a machine doing nothing else; a pull request that gives a cost says how it was counted. Its
  seconds in a full run say little: on a busy machine they have been six to nineteen times what
  they are on a quiet one (#647). `src/tests/count-git-launches.ps1` counts the git programs a
  test starts. When a change touches tests, the Check step runs it with
  `-Check src/tests/test-launch-exceptions.csv`, and a test over its launch allowance fails.

A test is removed, folded into another, or moved to a unit test only when its pull request shows,
for each rule those tests proved:

- the test that now proves it;
- the integration test that still drives it through the real parts, or a line saying the rule
  reaches no real parts.

Checked in review.

A test that is added, or that takes over a rule from a removed or folded test, is proven by a
planted bug: a temporary change to the code that decides the rule, made in a private copy, that
turns the named test red. For a fold or a removal the same bug is planted before and after the
change, and a test goes red both times. The pull request names each bug and the test it turned
red. A planted bug is never staged or committed (the Simpler tests and Missing tests epics, #778
and #793, worked this way). Checked in review.

## Test classes and files

- **A test class is named after the class it tests, plus `Tests`**: `RunEditsTests` tests
  `RunEdits`. Tests of another class go in that class's own test class, even when they need a
  real agent or a real program to run. The attribute on the test (`NeedsClaudeCliFact`,
  `NeedsGitFact`) says what it needs; the class name does not.
- **Each file in a test project holds one type, named after the file.** That includes
  stand-ins, fixtures and attributes: `ScriptedAgent` lives in `ScriptedAgent.cs`, not in the test
  file that used it first. A type used by one test class alone may be nested inside it instead.
- **A test class too long to read in one file is a `partial` class split by subject into
  `<Type>.<Subject>.cs` files.** The file name up to its first dot names the type, and every such
  file holds a part of that `partial` type.
- **A class whose tests are slow is made leaner first** (see "What each test is for"). xUnit runs
  one class's tests one after another and only separate classes side by side, so splitting a class
  shortens the wait but not the work. A class still the suite's longest wait once lean may be
  several classes: its shared helpers go in an `abstract partial` base named `<Class>TestsBase`, in
  `Support/Builders/` (members `private protected`), and each subject is a `sealed` class built on
  it, named `<Class><Subject>Tests` in its own file (`RunCoordinatorCancelAsyncTests :
  RunCoordinatorTestsBase`); such a class tests the class its base names. The run coordinator's
  and the agent step runner's integration tests are split this way.

## How tests are written

The C# tests use the stack ADR-015 decides: xUnit v3, Shouldly (with its approved-file
snapshots), NSubstitute and `FakeTimeProvider`. Decided 2026-10-14; epic #466 moved the whole
suite to it, so every test, old or new, is written this way. What the tests share with each other
and with the machine — ports, temp folders, SQLite pools, git's own settings — is in
`docs/TEST_ISOLATION.md`.

- **Folders mirror the code.** A test file sits in the folder that mirrors the namespace of the
  class it tests (`Runs/`, `Agents/`…), and its own namespace is its project's followed by its
  folder: `KnowledgeNetworkCode.Orchestration.UnitTests.Runs.RunModel.RunEditsTests` tests
  `KnowledgeNetworkCode.Orchestration.Runs.RunModel.RunEdits`. A class in `KnowledgeNetworkCode.Orchestration`
  itself, such as `Shortening`, has its tests at the top level too, as does the test of these
  rules, `TestRulesTests`.
- **Every helper type sits in the folder named for its job,** unless it is nested in the one test
  class that uses it. A helper both projects use is in `TestSupport`, in the folder without a
  `Support/` above it (`TestSupport/Builders/`); a helper only integration tests use is in the
  integration project's `Support/`:
  - `Builders/` makes what a test starts from: a run, a step, a run part-way through, a
    workflow's steps, and the step runner; and, in the integration project, the coordinator;
  - `Fakes/` stands in for a part of the tool, and holds the "no other calls" helper that checks
    an NSubstitute fake;
  - `Files/` makes throwaway folders; and, in the integration project, throwaway repositories and
    the SQLite files' release before a folder is deleted;
  - `Conditions/` sets what a test needs from the machine it runs on: whether it may run there
    (the `Needs…Fact` attributes), the local addresses it may use, which tests run alone because
    they empty every SQLite connection pool, and the git configuration every git program gets, so
    the machine's own settings cannot decide a test; and, in `TestSupport`, how long a test waits
    before it gives up (`TestWaits`);
  - `Rules/`, in `TestSupport` only, holds the test rules each project runs against itself, and
    `StepCommitsContract`, the facts each project runs against its own step-commit store.

  A helper's name says what it does, in as many words as that takes. A helper has no tests of
  its own: the tests that use it fail when it breaks. The exceptions are `DelegatingRunStore`
  and `DelegatingStepCommits`, which pass each call on to what they wrap: a call one of them
  drops may break no other test, so `Runs/Storage/IRunStoreTests` and `Runs/BranchRecord/IStepCommitsTests`, named
  after the interface each wraps, check every member (#404). `StepCommitsContract` is another:
  its facts run against both the real store and `InMemoryStepCommits`, so the two stay in step.
  And `SqliteFiles`: a test folder it fails to let go of is only left undeleted, so `SqliteRunStoreTests` checks it. `StandIns/` (the integration
  project's) and `Recordings/` (the unit project's) stay where they are: they hold files the tests
  run or read, not C# types.
- **Builders first.** A run, a step, the step runner and the coordinator are made by the shared
  builders in `Builders/`, each named after what it builds (`RunBuilder`). A test states
  only what differs from the usual. A private helper stays only where it states something the
  builders cannot, such as a real working folder, and says why.
- **A shared base class may set up what does not change.** Where several test classes need the
  same unchanging environment, such as a throwaway repository with a store in it, they may share
  a base class that sets it up. It sits in the folder for its job (see above), holds no tests
  (a test in a base class runs again in every class built on it), and is built on no other class
  of the test project. What differs from test to test still comes from the builders.
- **Checks are Shouldly,** written on the value checked: `result.ShouldBe(expected)`, not
  `Assert.Equal(expected, result)`. Every test checks its result.
- **A new simple fake**, one that only returns fixed answers or records its calls, **is made with
  NSubstitute.** Its analyzers' findings are build errors in every test project (`src/tests/.editorconfig`).
  An existing hand-written simple fake becomes NSubstitute when that reads better; it is never
  forced.
  - A fake that carries behaviour (it scripts a sequence, holds state, or waits to be released)
    stays hand-written. So does one that refuses calls: it fails at the call itself, while the
    code runs, for a call that must never happen. It sits in a `Fakes/` folder (see above), or nested in its
    test class when only that class uses it (as "Test classes and files" allows).
  - Where it matters that an NSubstitute fake received nothing else, check that afterwards with
    the shared "no other calls" helper, an extension in `TestSupport/Fakes/`.
- **A long text is a snapshot:** `text.ShouldMatchApproved(b => b.NoDiff())`, Shouldly's own,
  kept beside its test as `<TestClass>.<TestMethod>.approved.txt`. Always pass `NoDiff()`, so a
  failure never opens a comparison program; a test run once per input adds
  `.WithDiscriminator(…)` to name each file, and a snapshot taken inside a shared helper adds
  `.UseCallerLocation()`, so each test calling it gets its own file. A first run, or a mismatch,
  writes a `.received.txt` beside it and fails; `.gitignore` keeps it out of every commit. A new
  snapshot records what the code produces today: accept it as written (rename `.received.txt` to
  `.approved.txt`), never edit it to what the text ought to say. When the text changes on
  purpose, run the test and accept the new `.received.txt` in its place: the difference the pull
  request shows is what the reviewer reads.
  A fragment check stays where it says why a part matters.
- **Time is the fake clock** wherever a test waits on a timer: give the code a `FakeTimeProvider`
  and move time on with `Advance`.
- **A run in the background is waited on, never timed.** A coordinator test that waits for a run
  to get somewhere uses the shared waits (`WaitUntil`, `WaitForEnd`, `WaitForDecide`, `Cleared`
  and the rest). They look again each time the store is written and each time a run's work comes
  to rest (`RunCoordinator.WorkUnderWay` and `AllWorkUnderWay`), only on a write, a rest, or a
  stand-in's signal, and fail at once, saying where the run stands, once nothing is under way and
  the run is not there. A step a test holds open says so itself, through a signal on its stand-in.
  No test counts tries or elapsed time to decide that a run is done; a wait that moves the
  pretend clock counts looks (`MostPollsWaited`) only to fail a wait that never reaches the
  state, never to decide it is done. A wait for a run to reach a state, and a wait on a
  stand-in's own signal (a step held open), give up after
  `TestWaits.StuckAfter`, two minutes, the one give-up time of the tests: it catches a test that
  is stuck, never one that is slow, and no test types its own. The ten-minute hang limit, set by
  the integration project's `hang-limit.runsettings`, is the outer net for everything else,
  including a wait on a run's own work in `AtRest` or `Discarded` that never comes to rest.
- **A short real wait may stay only to show something did not happen** (a held action is still
  held, a queued run still waits): on a slow machine it proves less, but it cannot fail a change
  that is right.
- **Real git, real SQLite and real processes stay** where a test is about what they do, and
  that test is an integration test.

Checked in review, except what the test of these rules checks (below).

## Browser tests

The tests in `src/frontend/e2e/` drive the built app in Chromium and Firefox, for what `tsc` and
ESLint can't see: what a person does with a keyboard and a mouse. Add one when a bug of that kind is
found, not for breadth. `npm run test:browser` from `src/frontend` installs the browsers, builds,
then runs them.

- **Every `/api` call is stubbed**, from typed data, by the fixture in `e2e/support/test.ts`. A call
  no test stubbed fails the test, naming the path.
- **No sleeps.** Time passes only when a test moves `page.clock`; otherwise wait with an assertion
  that retries.
- **No test depends on another**, so the suite runs in parallel and shards unchanged. There are no
  retries: a flaky test is fixed.
- **Nothing is browser-specific**: no Chromium-only calls, no `page.coverage`.

A server already on port 4173 is reused without a word, and `npx playwright test` doesn't rebuild,
so stop any other preview first, and rebuild before running Playwright directly.

A test's title is a sentence saying what a person sees, not the .NET `Member_Context_ExpectedResult`
form. Its comments follow the same rule as any other code's.

## How the test rules are checked

The rules live once, in `TestSupport/Rules/TestRules.cs`, and each test project runs them against
itself through a `TestRulesTests` built on them, so each fails its own run and lists every
offender, for each of these:

- a test not named `Member_Context_ExpectedResult`;
- a test class not named after a class in the tool, plus `Tests` (or, built on `<Class>TestsBase`,
  `<Class><Subject>Tests`);
- a test whose first part is not a member of the class it tests, or whose body reaches that
  class through another member and never through the one it names;
- a file that does not hold exactly one type named after the file;
- a test class whose namespace does not mirror the class it tests;
- a file whose folder is not its namespace;
- a helper type outside the project's `Support/` folders that is not nested in a test class (the unit
  project has none, so every helper it uses is in `TestSupport`);
- a base class of test classes that sits outside them, holds a test or is built on another class
  of the test project;
- a plain xUnit `Assert` anywhere;
- a step runner or a coordinator made with `new AgentStepRunner(` or `new RunCoordinator(`
  anywhere but the builders.

The unit project's `TestRulesTests` also checks, once, what is not about one test project:

- a file of `TestSupport` that breaks the file rules above (one type, folder is namespace, no
  plain `Assert`), sits outside its `Builders/`, `Conditions/`, `Fakes/`, `Files/` and `Rules/`,
  or makes a step runner or a coordinator;
- a helper of the integration project's `Support/` copied into `TestSupport` under its name, or the
  unit project referencing the integration project;
- an entry of `.kncode/locked-files` that names no file;
- a test wait on a clock, such as `Task.Delay(`, `Thread.Sleep(`, `SpinWait.SpinUntil(` or
  `new SpinWait(`, that no named row keeps with a reason;
- an integration test that writes real git without `[NeedsGitFact]` or `[NeedsGitFactTheory]`,
  unless a named row keeps it with a reason;
- a file of the run engine that uses an area above its own. The areas, and what each may use,
  are listed in the test;
- a file of the run engine that takes the writer slot outside the named places, names the
  conflict judge outside the places that wrap it, writes a round's pause outside `RoundEnding`,
  writes a step-commit request outside `StepSeal` and the three named commits (landing, a retry's
  go-back, the judge's leftovers), or writes or pushes a step commit anywhere but the places named
  for it;
- a person's action on a run reported by another type than `PersonActionResult`;
- a file of the orchestration project whose namespace is not its folder;
- a file of the orchestration project, outside `Startup/`, that reads the computer's clock
  (`DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now` or `DateTimeOffset.UtcNow`) instead of
  the clock service;
- a file of a test project or of `TestSupport` that types its own give-up time — a `.Wait(`,
  `.WaitAsync(` or `.WaitOne(`, a `new CancellationTokenSource(…)`, a `.CancelAfter(…)` or the
  target-typed `new(…)` given a `TimeSpan.From…`, a `new TimeSpan(…)`, a `TimeSpan` field or
  `var` local or a count of milliseconds — instead of using `TestWaits.StuckAfter`.

The integration project's `TestRulesTests` also checks, once, that every row of
`src/tests/test-launch-exceptions.csv` names a real integration test method; the reason column is
for a person and is not checked.

A comment that introduces a reading kept only for rows written before some change carries the
marker `Older rows: layout N.`, N being `RunsDatabaseLayout.Version` when it was written. The suite
fails, naming the file and line, for any such marker in `src/backend` whose N is below the current
layout version.

The test of these rules is itself the one exception, because it tests the suite rather than a
class.
