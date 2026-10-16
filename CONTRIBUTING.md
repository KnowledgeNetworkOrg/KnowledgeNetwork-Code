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
  is already named by the test class (`AgentStepRunnerTests` tests `AgentStepRunner`), so do not
  repeat it. Write `Constructor` for a constructor. A test checks one member: when several
  members share a behaviour, write one test for each.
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

## Test classes and files

- **A test class is named after the class it tests, plus `Tests`**: `RunEditsTests` tests
  `RunEdits`. Tests of another class go in that class's own test class, even when they need a
  real agent or a real program to run. The attribute on the test (`NeedsClaudeCliFact`,
  `NeedsGitFact`) says what it needs; the class name does not.
- **Each file in the test project holds one type, named after the file.** That includes
  stand-ins, fixtures and attributes: `ScriptedAgent` lives in `ScriptedAgent.cs`, not in the test
  file that used it first. A type used by one test class alone may be nested inside it instead.
- **A test class too long to read in one file is a `partial` class split by subject into
  `<Type>.<Subject>.cs` files.** The file name up to its first dot names the type, and every such
  file holds a part of that `partial` type.

## How tests are written

The C# tests use the stack ADR-015 decides: xUnit v3, Shouldly (with its approved-file
snapshots), NSubstitute and `FakeTimeProvider`. The suite moves to it area by area, in the
order epic #466 gives.

Decided 2026-10-14 and built card by card: the libraries and the folders arrive with #456, the
builders, the "no other calls" helper and #404's pass-through tests with #457. Until each has
merged, a new test is written as the tests beside it are.

- **Folders mirror the code.** A test file sits in the folder that mirrors the namespace of the
  class it tests (`Runs/`, `Agents/`…), and its own namespace follows its folder:
  `KnowledgeNetwork.Orchestration.Tests.Runs.RunEditsTests` tests
  `KnowledgeNetwork.Orchestration.Runs.RunEdits`. A class in `KnowledgeNetwork.Orchestration`
  itself, such as `Shortening`, has its tests at the top level too, as does the test of these
  rules, `TestNamingTests` (`TestRulesTests` once #456 renames it).
- **Every helper type sits in the folder of `Support/` named for its job,** unless it is nested
  in the one test class that uses it:
  - `Support/Builders/` makes what a test starts from: a run, a step, a run part-way through, a
    workflow's steps, the step runner and the coordinator;
  - `Support/Fakes/` stands in for a part of the tool, and holds the "no other calls" helper
    that checks an NSubstitute fake;
  - `Support/Files/` makes throwaway folders and repositories;
  - `Support/Conditions/` sets what a test needs from the machine it runs on: whether it may run
    there (the `Needs…Fact` attributes), the local addresses it may use, and which tests run one
    after another because they open a real SQLite file.

  A helper's name says what it does, in as many words as that takes. A helper has no tests of
  its own: the tests that use it fail when it breaks. The one exception is `DelegatingRunStore`
  and `DelegatingStepCommits`, which pass each call on to what they wrap: a call one of them
  drops may break no other test, so `Runs/IRunStoreTests` and `Runs/IStepCommitsTests`, named
  after the interface each wraps, check every member (#404). `StandIns/` and `Recordings/` stay
  where they are: they hold files the tests read or run, not C# types.
- **Builders first.** A run, a step, the step runner and the coordinator are made by the shared
  builders in `Support/Builders/`, each named after what it builds (`RunBuilder`). A test states
  only what differs from the usual. A private helper stays only where it states something the
  builders cannot, such as a real working folder, and says why.
- **A shared base class may set up what does not change.** Where several test classes need the
  same unchanging environment, such as a throwaway repository with a store in it, they may share
  a base class that sets it up. It sits in the folder of `Support/` for its job, holds no tests
  (a test in a base class runs again in every class built on it), and is built on no other class
  of the test project. What differs from test to test still comes from the builders.
- **Checks are Shouldly,** written on the value checked: `result.ShouldBe(expected)`, not
  `Assert.Equal(expected, result)`. Every test checks its result.
- **A simple fake**, one that only returns fixed answers or records its calls, **is made with
  NSubstitute.** Its analyzers' findings are build errors in the test project. A hand-written
  simple fake becomes NSubstitute when its area is converted and that reads better; it is never
  forced.
  - A fake that carries behaviour (it scripts a sequence, holds state, or waits to be released)
    stays hand-written. So does one that refuses calls: it fails at the call itself, while the
    code runs, for a call that must never happen. It sits in `Support/Fakes/`, or nested in its
    test class when only that class uses it (as "Test classes and files" allows).
  - Where it matters that an NSubstitute fake received nothing else, check that afterwards with
    the shared "no other calls" helper, an extension in `Support/Fakes/`.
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
  and move time on with `Advance`. A short real wait that gives a background task time to act is
  not a timer, and may stay.
- **Real git, real SQLite and real processes stay** where a test is about what they do.
- **Old files keep their old style until their area is converted.** A new test in an old file
  follows its file, unless its card says otherwise. A new file uses this stack.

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

`TestNamingTests` (`TestRulesTests` once #456 renames it) fails the suite and lists every
offender, for each of these:

- a test not named `Member_Context_ExpectedResult`;
- a test class not named after a class in the tool, plus `Tests`;
- a test whose first part is not a member of the class it tests;
- a file that does not hold exactly one type named after the file;
- once #456 adds them: a test class whose namespace does not mirror the class it tests, a file
  whose folder is not its namespace, a helper type outside the folders of `Support/` that is not
  nested in a test class, and a base class of test classes that sits outside them, holds a test
  or is built on another class of the test project;
- once the card that converts an area switches it on: a plain `Assert` in that area;
- once #457 and #460 add them: a step runner or a coordinator made with `new AgentStepRunner(`
  or `new RunCoordinator(` anywhere but the builders.

The test of these rules is itself the one exception, because it tests the suite rather than a
class.
