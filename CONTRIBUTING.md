# Contributing

How code in this repository is written. This applies to people and to the coding agents this
tool runs against its own cards.

## Names follow the domain

A name in code uses the word the rest of the tool uses for the same thing. If a run's steps are
called Plan, Edit, Review and Check, then the code that serves them says Plan, Edit, Review and
Check. It does not use older or private synonyms.

When the domain word changes, rename the code in the same change. A name that drifted from the
word everyone else uses is a bug, even though nothing fails.

## Test names

Every test is named in three parts:

```
Member_Context_ExpectedResult
```

- **Member**: the method or property under test. The class is already named by the test class
  (`AgentStepRunnerTests` tests `AgentStepRunner`), so do not repeat it.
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

Tests written before this guide use a sentence style. Name new tests this way. The existing
tests are renamed in one sweep on their own card (#120), not piecemeal inside unrelated changes.
