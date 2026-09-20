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

## Comments say why

A comment carries what the code cannot: the reason it is shaped this way, the constraint it must
respect, the thing that was observed when it was written. It never restates what the code below
it does. A restatement goes stale the first time the code changes, and is wrong from then on.

A fact gets one home. Decisions live in the ADRs, history in `PROJECT_HISTORY.md`, and a comment
that needs one points at it instead of telling the story again. When two comments in different
files would say the same thing, keep the one where the fact belongs and delete the other.

Checked in review.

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
says *what* is checked. *Why* it matters goes in a comment at the top of the test.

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

## How the test rules are checked

`TestNamingTests` fails the suite and lists every offender, for each of these:

- a test not named `Member_Context_ExpectedResult`;
- a test class not named after a class in the tool, plus `Tests`;
- a test whose first part is not a member of the class it tests;
- a file that does not hold exactly one type named after the file.

`TestNamingTests` itself is the one exception, because it tests the suite rather than a class.
