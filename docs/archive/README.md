# Archive

Documents written for a direction or a phase this project has moved past. **Do not
implement from anything in here.** Read it for archaeology: why a decision was made, what
was tried, what went wrong. Then check it against the code, which is the only thing here
that cannot be out of date.

Most of it is the old direction. Three files are a finished phase of the current one, and two are
earlier versions of the order of cards.

## The old direction

Written for a **different project**.

Until 2026-09-06 this repository was a tool that derived a graph of C# code using
Roslyn, to answer "what did this change touch?". These documents describe that
work: its architecture, its design decisions, its sprint logs, and a file-browser
interface that has since been deleted.

That direction is **parked, not abandoned**. The analysers themselves are still in
the tree and still build. If they ever wake up it will be as tools an agent can
call — "what calls this", "what would this change touch" — not as the pre-built
graph pipeline these documents describe. So even for the parked direction, these
are a record of how the thinking went, not a plan to execute.

Two files deserve a specific warning:

- `CURRENT_REALITY.md` presents itself as verified status. It is a snapshot from
  2025 and was already stale before the pivot.
- `kn-implementation-roadmap.md` plans a product that is no longer being built.

## The completed MVP

Three documents here are the exception — they were written for **this** project, not the
old one. `MVP.md` defined the first part of the premise — the "MVP" — and tracked it to
completion, the last gap closing on 2026-09-11. `MVP_HANDOFF.md` and `MODULES_DESIGN.md`
were its bridge and design notes, saying where the build stood and how the pieces were
shaped. They sit here because that phase is over and it is no longer the boundary the tool
is judged against; they are the record of what "self-sufficient" meant and what was built
to meet it. Read `docs/VISION.md` for the premise; read the board for current work.

## The order of cards before 2026-10-08

`IMPLEMENTATION_ORDER_2026-10-07.md` is `docs/IMPLEMENTATION_ORDER.md` as it stood before it was
rewritten on 2026-10-08: its dated revisions, its numbered items, and the owner's decisions of
2026-09-23 and 2026-09-24. Cards and ADRs that cite "item N", "decision N of <date>" or one of its
dated sections mean that file. **It is the one exception to the warning above:** the owner's
decisions in it still stand, unless it marks them replaced, reversed or deferred. Its order of
cards does not; the live order is `docs/IMPLEMENTATION_ORDER.md`.
*(Reversed 2026-10-13 by the owner: there is no exception. The archive decides nothing; where each
of those decisions stands is in `docs/IMPLEMENTATION_ORDER.md`, addendum of 2026-10-13.)*

## The order of cards from 2026-10-08 to 2026-10-11

`IMPLEMENTATION_ORDER_2026-10-11.md` is `docs/IMPLEMENTATION_ORDER.md` as it stood before it was
rewritten around goals on 2026-10-12: four milestones, each with its cards in numbered steps, and
its "where things stand" and "what waits on the owner" lists. Cards that cite a line or a numbered
step of `IMPLEMENTATION_ORDER.md` written from 2026-10-08 until the rewrite merged mean that file. Its progress and its lists
are a snapshot; the GitHub milestones and the board are live.

## The current direction

The premise lives in `docs/VISION.md`; the repository `README.md` says how to run the
tool; `CLAUDE.md` orients a coding agent.

## How a document comes here (2026-10-13)

Decided by the owner on 2026-10-13. `docs/` is the active store and this folder is history:

- **A document that no longer holds as a whole is retired here.** Its name carries the date it was
  retired (`NAME_YYYY-MM-DD.md`), and its first lines say when, by whom, and what replaced it.
- **Nothing here decides anything.** A decision that still holds is lifted into an active document
  before its file is retired.
- **A retired ADR keeps its number.** `docs/README.md` keeps its row in the index, marked
  superseded, with a link to the file here.
- **The files here from before 2026-10-13** keep their names; what this README says about each
  still describes them.
