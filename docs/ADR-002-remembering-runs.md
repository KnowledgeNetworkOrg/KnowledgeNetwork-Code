# ADR-002 — Runs are remembered outside their branch

Decided 2026-09-11. Status: ~~**accepted in principle; the shape is issue #55.**~~ **Accepted and built
2026-09-16** — issues #68, #69 and #70; the shape is `RUN_STORE_DESIGN.md`. What is
still open is listed at the bottom, and it is open on purpose. **Narrowed 2026-10-07 by
`ADR-011-a-runs-lasting-record-is-its-pull-request.md`:** the store is a run's working memory
until its pull request merges or is closed; the lasting record is on GitHub. *(Changed 2026-10-07 by
#315, in place and without a mark; marked 2026-10-13. It read "until its pull request merges".)*

This record supersedes one rule, and it is the only rule it touches: **"there is no local
storage of any kind"** is withdrawn. It also closes a question `ADR-001-step-commits.md`
listed as deliberately unresolved — *whether anything outside the branch indexes runs, and
what minimum it would hold*. The answer is yes, and the minimum is set out below.

Nothing else in ADR-001 changes. In particular its first rule stands untouched: **live
output is streamed and disposable.** What is being kept is the index, not the churn.

## What the rule was, and why it was right

Written 2026-09-06, and repeated in `CLAUDE.md`, `archive/MVP.md`, `archive/MODULES_DESIGN.md` and
`archive/MVP_HANDOFF.md`. The argument, in its own words: guessing an execution schema before
watching a single real run is exactly the pre-design this project moved away from. Build
the runner first, then persist the shape that turned out to matter.

That was correct, and it should be read as a decision that worked rather than one that
failed. It bought two things. The design never grew a table for a concept that turned out
not to exist — and the concepts a run actually produced (a step, a step commit, a handover,
a landing) were discovered by building them rather than predicted. It also made the
five-step shape cheap to change while it was still being argued about, which it was, twice.

**The rule carried its own exit condition, and the condition has now been met.** "Watch
what runs actually produce, then persist the shape that turned out to matter" is not a
permanent prohibition. Real runs exist. Several have finished end to end and opened pull
requests. The thing the rule was waiting for has happened.

## What happened

Three pieces of evidence, in the order they arrived.

**2026-09-07, recorded in `archive/MODULES_DESIGN.md`.** Losing run history on restart costs more
than predicted: a run holds the only handle to its working copy, so a restart strands the
folder. Three test runs left three checked-out copies on disk with nothing left that knew
how to release them. Recorded at the time as not changing the decision, which was the right
call then — one consequence, already tracked as card #41.

**2026-09-10 to 2026-09-11, the shutdown.** The machine was turned off with runs in flight.
This is not an edge case and not a crash; it is the ordinary thing a person does with a
computer at the end of a day, and this tool is explicitly a personal instrument on one
machine. Everything the engine knew went with it. What was actually lost: which pull
request came from which run, what each step had said and how long it had taken, and where
each working copy was. Two more orphaned copies were left on disk — `33-9de10ac5` and
`33-df75be8e` — with nothing tracking them. GitHub still held the cards and the pull
requests, exactly as designed; what vanished was everything this tool owned.

**The same window, the duplicate run.** Card #33 was run twice and produced two complete
pull requests. That is issue #56 rather than a storage problem, but it sharpened the same
point: a run that nothing remembers cannot be reasoned about after the fact, and the
question "has this card already been attempted, and how did it go" has no answer at all
once the process has restarted.

## What replaces it

**A run survives the engine being restarted.** The tool keeps its own execution record
locally. Direction, not schema: a local file-backed database, following the reference
implementation's choice rather than inventing one. The schema belongs to issue #55 and is
not decided here.

The minimum it holds is the minimum the shutdown proved was missing, and no more:

- **That a run exists at all**, against which card, in which repository, when it started
  and how it ended.
- **Where its working copy is**, so a restart cannot strand a folder that nothing can
  release. This is what closes card #41.
- **What each step said and how long it took**, so a finished run can still be read back.
- **Which pull request came out of it**, so a run and its result stay joined.

**What it must not hold.** GitHub owns task state; this tool owns run state; they never
write the same field. Nothing stored here may become a second copy of the board, and no
column name may be stored or keyed off — column names belong to whoever owns the board.
A run's step history still lives in its own branch, as ADR-001 decided; what is stored
outside it is the index and the things that live nowhere else.
*(Reversed 2026-10-13 by the owner: "no column name may be stored or keyed off" no longer holds. A
run may store the column its card started from, and act on it. The rest of the paragraph stands.
See the addendum of that date.)*

## Two constraints carried from Orca

Both from `docs/LESSONS_FROM_OTHERS.md`, and both are about the first version rather than
a later one.

**Decide the vocabulary of states and outcomes before writing the first row, not after.**
Orca paid for this repeatedly — the list of things that can happen is the expensive thing to
extend once rows exist that were written under the old list. This tool already has that
vocabulary in code and it is small: a run's state, a step's state, a step's performer, an
agent's outcome. Naming it as a stored contract is cheap now and expensive later.

**Do not store what might one day be useful.** The rule being superseded was aimed at
exactly this failure, and withdrawing it does not license the thing it was protecting
against. Everything in the list above was lost by a real event; nothing is there because
it seemed likely to matter.

## Still open

- ~~**The schema, and the database itself.** Issue #55.~~ **Closed 2026-09-16:** designed in
  `RUN_STORE_DESIGN.md` and built as #68, #69 and #70.
- ~~**Whether a stored run is ever deleted**, and by what — age, count, or only by hand.~~
  **Answered 2026-10-07 by ADR-011:** a run's row goes as soon as its pull request merges, or
  is closed on a run that finished, wherever that happened. A run with no pull request is kept, for now, until it is
  discarded or its card is run again. *(Changed 2026-10-07 by #315, in place and without a mark;
  marked 2026-10-13. It read "once its pull request has merged, however it merged, and GitHub has the run".)*
- ~~**What a restart does with a run that was mid-step when the engine stopped.** It cannot
  be resumed: the agent process is gone. Whether it reads as failed, as stopped, or as
  something with its own name is undecided, and it overlaps with issue #54, which is about
  what stopping a run means.~~ **Closed 2026-09-14 by `ADR-003-steps-pushed-and-runs-resumed.md`:**
  a step that was running is *failed*, with the sentence "The tool was stopped before this
  step finished.", when its performer is the tool or the agent, because the process is gone;
  it is left *waiting* when its performer is a person, because nothing was lost. The run is
  then resumable from its last checkpoint — the attempt ended, not the run.
  *(Superseded 2026-09-26 by ADR-009: such a step is `Interrupted`, not failed (ADR-003, addendum of
  2026-09-25). Marked 2026-10-13.)*
- **Whether the store is also what stops a second run starting on a card that already has
  one.** Issue #56 can be answered from what is in memory today; whether it *should* be
  answered from the store instead is a separate question.

## Addendum, 2026-10-13 — a run may store the column its card started from

Decided by the owner on 2026-10-13. "No column name may be stored or keyed off" was written under
different assumptions: before a run moved its own card, and before Discard put a card back where
it was. Since #279 (2026-10-05) the code has stored the column a run's card sat in when the run
started (`StartedFromStatus`), and Discard moves the card back there. The rule is reversed, not
worked around.

- **Reversed:** a run may store the name of the column its card started from, and act on it. It is
  an undo fact: where the card was, never where it is.
- **What stays:** GitHub owns task state. A run never keeps a second copy of the board, so there is
  still no `Cards` table, and where a card is now is always read from GitHub. A run and the board
  still never write the same field.
