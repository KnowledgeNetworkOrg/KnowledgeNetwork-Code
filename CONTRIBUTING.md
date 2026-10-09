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
would otherwise get the code wrong. Plain code needs no comment, and a well-named member needs no summary that repeats its name. When
in doubt, leave it out.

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
| `A_gigantic_card_is_cut_down_rather_than_sent_whole` | `Plan_BodyOver20k_TruncatesUnder30k` |
| `Changing_is_handed_the_plan_that_was_produced` | `Edit_Always_IncludesPlanText` |

The examples use the prompt names from #98, which renames `Understand` to `Plan` and `Change` to
`Edit` so that they match the step kinds.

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

`TestNamingTests` fails the suite and lists every offender, for each of these:

- a test not named `Member_Context_ExpectedResult`;
- a test class not named after a class in the tool, plus `Tests`;
- a test whose first part is not a member of the class it tests;
- a file that does not hold exactly one type named after the file.

`TestNamingTests` itself is the one exception, because it tests the suite rather than a class.
