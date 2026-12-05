# The documents

What each file in `docs/` is, and which one wins when two disagree. The rules on how they change
are in `CLAUDE.md`, Rules.

## Which wins

1. **The ADRs are the decisions.** An ADR wins over a card. Where two ADRs disagree, the later one
   wins, and the earlier one should carry a dated mark saying so.
2. **The specs describe the code** (`STEP_MOVES_SPEC.md`, `RUN_STORE_DESIGN.md`). The code wins over
   them, and a run that changes the code keeps them in step.
3. **Everything else may be stale**: the vision, the history and the reference material.
4. **`archive/` is history and decides nothing.**

## How a decision changes

An ADR is never rewritten. A change is a dated mark beside the passage it changes (*Narrowed*,
*Superseded*, *Amended*, *Reversed* or *Changed*, with the date and the card or ADR that did it), or
a dated addendum at the end of the file. The old text stays, so the reason for the old rule is
still there to read. The ADRs, `VISION.md`, `IMPLEMENTATION_ORDER.md` and `archive/` are locked
(`.kncode/locked-files`): a run that changes one does not publish until a person allows it (ADR-010,
addendum of 2026-10-13 on locked files; ADR-014, addendum of 2026-10-14).

- **A rename is a change like any other** (owner, 2026-10-13): the old word stays where it was
  written, and a dated mark or addendum says what it is called now.
- **A document too marked to read is remade** (owner, 2026-10-13): when its current rule can no
  longer be read for its marks, a new document is written with the current rule (an ADR takes the
  next number), and the old one is marked superseded at its top and retired to `archive/`.

## Active and archived

`docs/` is the active store: every document outside `archive/` is current, or its marks say where
it is not. A document that no longer holds as a whole is retired to `archive/`, its name dated the
day it was retired (`NAME_YYYY-MM-DD.md`), its first lines saying when, by whom and what replaced
it. A decision that still holds is lifted into an active document first, so nothing in the archive
decides anything. A retired ADR keeps its number and its row below, marked superseded and linked
to the archived file (owner, 2026-10-13; `archive/README.md`).

## The ADRs

| ADR | Decides | Decided |
| --- | --- | --- |
| [001](ADR-001-step-commits.md) | Steps hand off through git commits | 2026-09-06 |
| [002](ADR-002-remembering-runs.md) | Runs are remembered outside their branch | 2026-09-11 |
| [003](ADR-003-steps-pushed-and-runs-resumed.md) | Every step is pushed as it finishes, and a run resumes in place | 2026-09-14 |
| [004](ADR-004-steps-are-an-editable-list.md) | The steps of a run are a list a person edits | 2026-09-14 |
| [005](ADR-005-what-a-run-holds-and-when-it-lets-go.md) | What a run holds, and when it lets go | 2026-09-16 |
| [006](ADR-006-agent-identity-is-per-step.md) | The agent belongs to the step; a run only carries a default | 2026-09-18 |
| [007](ADR-007-step-words-live-in-files.md) | A step's words live in a file, sealed by its commit | 2026-09-20 |
| [008](ADR-008-loops-live-inside-a-stage.md) | Stages are a line, and a loop lives only inside a stage | 2026-09-24 |
| [009](ADR-009-step-moves-are-checked-and-recorded.md) | A step's state moves only as a table allows, and every move is recorded | 2026-09-25 |
| [010](ADR-010-decisions-are-button-presses.md) | An agent's decision is a button it presses; locked files wait for a person's Allow | 2026-10-03 |
| [011](ADR-011-a-runs-lasting-record-is-its-pull-request.md) | A run's lasting record is its pull request | 2026-10-07 |
| [012](ADR-012-connectors-not-a-host.md) | The tool is connectors and setup, run by each person on their own machine | 2026-10-09 |
| [013](ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md) | Reviews run to agreement, and loops end on progress | 2026-10-13 |
| [014](ADR-014-a-conflict-judge-watches-each-run.md) | A conflict judge watches each run, records what goes wrong, and may ask a person | 2026-10-13 |
| [015](ADR-015-the-test-stack.md) | The C# tests use xUnit v3, Shouldly, NSubstitute, Verify and a fake clock *(snapshots are Shouldly's, not Verify, since its addendum of 2026-10-16)* | 2026-10-14 |
| [016](ADR-016-an-ai-reaches-the-tool-through-one-mcp-server.md) | An AI reaches the tool through one MCP server, and the tool's own chat runs on the person's agents | 2026-12-05 |

Where the current rule is read today, when an older ADR's text has been replaced:

- **The loops, the review block, their pauses and who reviews:** ADR-013. ADR-008 keeps §1, §2, §5,
  §6 but its "Who reviews", and its addenda on step marks, the Delivery rename and the review
  thread, as ADR-013 narrows them; its §3, §4, §6's "Who reviews" and §7, and its addendum of
  2026-10-12, are each a line naming what replaced them, and their text is in git history (#436).
- **The conflict judge that watches each run:** ADR-014. Its question is one of ADR-013 §8's pauses
  outside a loop.
- **A step's states and events:** `STEP_MOVES_SPEC.md` §1 and §2, which ADR-009 decides.
- **The runs database as built:** the code (`RunsDatabaseLayout.cs`, `SqliteRunStore.cs`), then
  `RUN_STORE_DESIGN.md`.

## The other files

| File | What it is |
| --- | --- |
| `VISION.md` | The premise and what is undecided. Locked. |
| `IMPLEMENTATION_ORDER.md` | What each milestone is for, and why in this order. Locked. |
| `STEP_MOVES_SPEC.md` | A step's states and events, the moves allowed, and every way a step ends. A spec. |
| `RUN_STORE_DESIGN.md` | How runs are stored. A spec. |
| `TEST_ISOLATION.md` | What the tests share with each other and with the machine, and how each thing is kept apart. |
| `PROJECT_HISTORY.md` | The pivot, the deletions, superseded rules. History. |
| `LESSONS_FROM_OTHERS.md`, `REVIEW_EXPANSION_RESEARCH.md` | Dated reference material. |
| `UI_SHELL_HANDOFF.md` | A session handoff from 2026-09-09. Reference only. |
| `archive/` | Retired documents, each dated. History; decides nothing. |
