# ADR-003 — Every step is pushed as it finishes, and a run resumes in place

Decided 2026-09-14. Status: **accepted; the cards are named at the bottom.** What is still
open is listed there too, and it is open on purpose.

This record extends `ADR-001-step-commits.md` and `ADR-002-remembering-runs.md`. It changes
one rule of the first and closes one open item of each. Nothing else in either changes.

## The problem

The owner asked what a run has to leave behind so that three things are possible without
anyone having watched it: **resuming** a run after a failure, a stop or a restart; **auditing**
a run afterwards, by a person or by a second agent; and **trusting** the whole loop enough that
the person is needed only at its two ends. The tool is a personal instrument on one machine,
and its owner is not at the keyboard while a fleet of runs works. Whatever a run leaves behind
is therefore the *only* account of it.

Three facts about the code as it stood on 2026-09-14 shaped the answer:

- Every agent step already ends in a commit on the run's branch, with the run's id, the step,
  the commit it started from, the card, the agent and the outcome written as git trailers. A
  failed step commits too. So the branch is already the record of what each step produced.
- Only the last step pushed. A run that failed in the middle — the interesting kind — left its
  commits on this machine only. Discard removes the folder but keeps the branch in the shared
  clone while it has commits, so nothing was lost, but nothing outside the machine could see it
  either, and the local clone is deletable by design.
- The agent's session id arrived in its first event and was written to the log, then dropped.
  Nothing kept it.

## The decision

Four rules, one model, and one boundary.

### 1. A step ends in a commit and a push, and the tool does both

ADR-001's rule 8 — *the tool commits; the agent never does* — gains a second verb. After every
step commit, successful or failed, the tool pushes the branch. Failure is not a special case:
a failed step already commits a marked failure, and that commit is pushed by the same rule as
a successful one. There is no separate "push on failure" path to build or to get wrong.
*(Narrowed 2026-10-13 by ADR-010's addendum on locked files: a step commit that holds locked files
is not pushed until the person allows or drops them; the answer's push carries it.)*

**A push that fails does not fail the step.** The work is committed locally and the step did
its job. The failure is logged, and the next push sends everything not yet on GitHub, because
that is how `git push` works. Only the landing step's push stays mandatory, as it is today,
because without it there is no pull request. A flaky network must not turn twenty minutes of
good work into a failed run.

What it buys on one machine: the branch on GitHub is never more than one step behind the
working copy; whatever a step produced is beside the pull request before the next step starts;
a person can open the branch on GitHub during a run and read the plan while the agent is still
editing; and the local clone becomes what Discard and the sweep already treat it as, a cache.

What it costs: every run leaves a branch on GitHub, including failed ones. Failed and
abandoned branches accumulate until something removes them. See "Still open".

**Corrected 2026-09-17.** The paragraph above used to add that merged runs were fine, because
the repository merged with merge commits and so a run's step commits survived in `main`.
Neither half holds now. The repository squash-merges, which replaces a whole pull request with
one commit, and `main`'s past was rebuilt to match (issue #108). A merged run's step commits
now live only on its pull request's page. Where a run's record should live instead is being
decided; everything else in this record stands. **Decided 2026-10-07 in
`ADR-011-a-runs-lasting-record-is-its-pull-request.md`:** in the pull request's ref and its
description.

### 2. A run is a lineage: one working copy, one branch, one row

Pausing a run — a person pressing Stop, the tool being shut down mid-step, or a step waiting
on a person — does not end the lineage, so **resuming continues it.** The row in the run store
is an index and may be updated. The branch is the append-only truth. Every attempt at a step
is a commit on the branch, so nothing is ever lost by updating the row.

The alternative considered and rejected was a new run per resume, cut from the old run's
checkpoint. It kept every attempt visible and never rewrote a row, but it needed a new branch
per attempt, a new word for steps inherited from an earlier run, and a new way for the first
step to start from somewhere other than `main` — all machinery to copy a record git already
keeps.

Two actions with two meanings follow. **Run**, on a card, starts a new run from `main`; it
exists today. **Resume**, on a run, continues that run from its last checkpoint; it is new.

### 3. Resume means this, and the tool does all of it

- Anything the interrupted attempt left uncommitted in the working copy is committed as a
  marked stop or failure, with the outcome word the step already carries, and pushed. Nothing
  is thrown away — ADR-001's rule 7, applied to the leftovers.
- The working copy's files are restored to the **last good checkpoint**, which is the commit the
  previous step ended on, **without moving the branch**. The marker commit stays in history.
  History on a run's branch is linear and only ever grows, so every push is a fast-forward and
  there is never a force push.
- The step's entry in the row goes back to running, with an **attempt** counter one higher.
  Every step after it goes back to waiting.
- The step runs again. Its commit carries the attempt number, so the branch reads as "plan,
  change attempt 1 stopped, change attempt 2, check".

A run whose working copy has been discarded cannot be resumed; Resume needs the folder, and
Discard forfeits it. A run that failed at `prepare` has no working copy either, and the option
left is Run again. Both are sensible boundaries, and they keep Discard meaning what it says.

**Two kinds of resume; this builds one and records for the other.** Retry-from-checkpoint needs
only git and is guaranteed to work. Continue-the-session — reviving the same agent with its
memory intact — needs the session id, needs the agent host's own session file to still be on
disk, and ties the run's memory to the agent host, which ADR-001's last open item already
flagged as cutting against its own design. The session id is recorded from now on; continuation
is built only if a real failure shows that the retry loses too much.

### 4. What a step records, and where

The row's step entry gains three facts: the **attempt** number, the **commit** the step ended on
so that resume can find the checkpoint without reading git, and the agent's **session id**. A
tool step fills the commit; an agent step fills all three; a person's step fills none of them.
Older rows read them as empty, which the run store's rules already allow.

The commit trailers gain three: `Attempt`, the attempt number; `Session`, the agent's session
id; and `Cause`, what caused this attempt — `card` for a run started from the board, `person`
for a resume, with `retry` reserved for an automatic retry if one is ever built. `Outcome`
gains the word `stopped`. So each attempt's own record lives with its own commit, and the row
holds only the current state. *(Superseded 2026-09-15 by this record's addendum of that date: the
word is `cancelled`, not `stopped`. Marked 2026-10-13.)*

That closes ADR-001's open item on whether a trailer should record what caused a step: yes,
and Orca's reason for it — its coordinator was mistaken for a worker underneath itself because
only the performer was recorded — is the reason here.

### The restart rule is keyed on the performer, never on the step

ADR-002 left open what a restart does with a run that was mid-step. Decided: **a step that was
running when the tool stopped is failed if its performer is the tool or the agent, because its
process is gone; it keeps waiting if its performer is a person, because nothing was lost.** The
failed step carries the sentence *"The tool was stopped before this step finished."* and every
later step is skipped; the project board is not told. Such a run is then resumable under rule 3.
*(Superseded 2026-09-26 by ADR-009, this record's addendum of 2026-09-25: the running step is
`Interrupted`, not failed, and later steps stay `Waiting`, since `Skipped` is no longer written. Marked 2026-10-13.)*

That one rule handles an approval gate, a review round, and any step not yet invented, without
naming any of them. It is what makes the structure generic: the tool never needs to know what a
step is called to handle it. It needs who performs it, how it ended, and what it left behind.

### What a run leaves behind, and who reads it

Three layers of evidence, at three zooms, read from the top down and stopped when enough has
been seen:

| Layer | Holds | Read by | Survives |
| --- | --- | --- | --- |
| **the row** in the run store | what happened: each step, who did it, how it ended, one sentence, times, the attempt, the commit | someone glancing at the fleet | a restart, after #69 |
| **the branch** on GitHub | what was produced: the plan as an empty commit, the edits, the check's verdict, every attempt, every assumption the agent wrote down, each with its trailers | a person or a second agent judging the result | everything, once pushed |
| **the transcript** | why: every word the agent said and every tool it used | a person working out why an agent did something strange | not kept by this tool; the agent host keeps its own copy, findable by the session id |

A second agent reviewing a run — the shape `LESSONS_FROM_OTHERS.md` says works — reads the
first two layers and nothing else: the card, the plan, the diff per step, the assumptions. That
is a complete, self-contained picture. The transcript stays disposable, as ADR-001 rule 1 says.

This is also how the person stays out of the middle. They are needed at two doors: writing the
card and judging the result. Everything between is recorded so that nobody needs to have
watched. When a run fails overnight, the row says which step, the branch says what it produced
up to there, and Resume starts from that point without anyone reconstructing state by hand.

### The boundary: one computer, one person, one instance

Reaffirmed, and used as a filter on this record. Nothing here reasons about a second machine or
a second copy of the tool: the tool already refuses to start beside a running copy of itself,
which keeps the run store at one writer, and pushes on a resumed run only add commits to the
same branch. The reason for pushing is not that other machines could read the branch. It is
that GitHub is where the person already looks, and that the local clone is deletable by design.

**Narrowed 2026-10-07 by ADR-011 and 2026-10-09 by ADR-012; marked 2026-10-12.** Finished runs
are now read from their pull request on any computer, and several people run the tool, each on
their own computer. What this section protects still holds for each run: it has one writer, the
computer that ran it, and one copy of the tool on that computer keeps the runs database at one
writer.

## What is deliberately not here

- **The brief exactly as it was sent to the agent.** Card text can be edited afterwards, so
  "what was the agent told" can drift. Not kept: GitHub keeps an issue's edit history, and the
  plan commit restates the task in the agent's own words.
- **A `Paused` word.** A paused run is one whose current step is stopped, or waiting on a
  person. The picture may say "paused"; the vocabulary does not need the word.
- **Automatic retry.** Still a person's decision, as ADR-001 says. When it is built, three is
  the borrowed ceiling, and `Cause: retry` is already reserved for it.

## The cards

- **Each step ends in a pushed commit the run remembers** — rule 1 and rule 4's row facts and
  trailers, minus the attempt. Small, and runnable at any time.
- **Stop a run that is under way**, #54 — now also commits the agent's leftovers as a marked
  stop, with `Outcome: stopped`, and pushes it. A stop is the end of an attempt, not of the run.
  *(Superseded 2026-09-15 by this record's addendum of that date: `Outcome: cancelled`. Marked 2026-10-13.)*
- **Runs are still there after the tool restarts**, #69 — the restart rule is worded by
  performer, so the approval card never has to undo it.
- **Resume a run from its last checkpoint** — rules 2 and 3, the attempt counter, `Cause`.

## Still open

- **What Discard does with a pushed branch.** Recommended: Discard also deletes the branch on
  GitHub, so that Discard keeps meaning "forget this run entirely" and keeping the evidence
  means not discarding. Not urgent, and not decided.
- **Retry policy**, unchanged from ADR-001.
- **Whether continue-the-session is ever built.** Rule 3 says when to ask.

## Addendum, 2026-09-15 — Cancel, and what Discard undoes

Decided by the owner while reviewing the board. Words are added and one reserved word is
renamed before anything holds it; nothing already built changes.

- **The word is `Cancelled`, not `Stopped`.** A person ending a run on purpose *cancels* it,
  and the button says Cancel. No row holds `Stopped` yet — it was reserved above and in
  `RUN_STORE_DESIGN.md` §5 and never written — so this is a renaming of something unbuilt
  rather than a broken promise about stored words. The step's commit carries
  `Outcome: cancelled`.
- **Cancel does what a stop was going to do~~, and one thing more~~.** It tries to end the agent
  immediately, commits and pushes whatever the agent had done, keeps the working copy, opens no
  pull request~~ — and **moves the project card back to the column it was in when Run was
  pressed**. That column is recorded when the run starts, so a reset needs no guess about which
  column a board calls its first. A card whose column was never recorded is left alone~~.
  **Superseded 2026-09-25 by the owner, in #186:** a card only moves forward on the board, so a
  cancel leaves it where the run put it.
- **A cancelled run is an ending, not a failure.** It stays on the run board, drawn apart from
  red, and resuming it from its checkpoint stays possible.
- **Discard is offered only when a run is not working.** While a run works, the action offered
  is Cancel. This replaces the earlier idea that Discard would stop a run first: two actions
  with two meanings are clearer than one that silently does both.
- **Discard undoes what the run published.** This closes the open item above. An open pull
  request from that run is **closed, never merged**, and its branch is deleted on GitHub; a run
  that opened no pull request has its branch deleted too. The project card goes back to its
  recorded column. **A merged pull request is never touched** — its work is in main, so nothing
  is closed, nothing is deleted and the card is not moved; Discard then only forgets the run
  and releases its working copy. So Discard keeps meaning "forget this run entirely", and
  keeping the evidence means not discarding.
- **Both ask first.** Cancel and Discard each show a confirmation in the browser naming what
  will happen, because both destroy something a person cannot get back with one click.
- **Resuming a run moves its card to In progress**, the same moment a fresh run reports. A
  resumed run is work happening again, and the board should say so.

~~The restart rule is untouched: a run interrupted by the tool stopping is still *failed*, with
its own sentence, because a machine being switched off is not a decision about a run.~~
*Superseded 2026-09-26 by ADR-009: such a run is `Interrupted`. See the next addendum.*

## Addendum, 2026-09-25, extended 2026-09-26 — the database keeps every move (ADR-009)

`ADR-009-step-moves-are-checked-and-recorded.md` narrows this record in five places, with its
details in `STEP_MOVES_SPEC.md`. The rest stands.

- **§2's "the row is an index" and §4's "the row holds only the current state."** The database
  also keeps every move a step makes, in its own append-only table, so a move that writes no
  commit is still recorded. The branch still keeps each attempt's work.
- **§3's "Every step after it goes back to waiting."** Those steps never leave Waiting, because
  `Skipped` is no longer written. Resume moves only the resumed step back: a tool's or an agent's
  step from Failed, Interrupted or Cancelled to Running, and a person's step to Waiting, because
  a person's step never runs.
- **§3's "last good checkpoint".** It is the resumed step's recorded starting point: the commit
  the working copy stood at when that attempt began. It is no longer found from the step before.
  Going back still moves only the files; the branch still only grows.
- **The restart rule's word.** A step the tool's stopping ends — a normal shutdown, a crash, or
  the machine switching off — is **`Interrupted`**, not failed, and so is its run. Everything else
  in the rule stands: only a tool's or an agent's step is ended, a person's step keeps waiting, the
  board is not told, and the step keeps its own sentence. A machine being switched off is neither a
  fault in the work nor a person's decision, so it has a word of its own.
- **A stop while the brief is built, when a pass begins.** It was recorded as an unreadable card. It is
  an interrupt: the next step, if a tool's or an agent's, becomes `Interrupted`; if a person's, it
  is marked reached, and keeps waiting. So is a stop at any time before the next step begins, once
  the run reaches it (#190). *(A run whose process ended in the gap between one step's ending and
  the next step's start is ended at the next start by #194: its next tool's or agent's step becomes
  `Interrupted`, a person's step is marked reached, and it is never started by itself
  (`STEP_MOVES_SPEC.md` §4, C4).)* *(Changed 2026-10-10 by #348, in place and without a mark; marked
  2026-10-13. It read "is still missed by the startup visit, and stays stuck until #194".)*

## Addendum, 2026-10-02 — Resume, as built (#74)

#74 built the resume this record decided in rules 2 and 3, against the moves and the starting point
#190 added and ADR-009 records. Two things are said more exactly; nothing else changes.

- **Rule 3's "without moving the branch" is "never resetting the branch".** Going back restores
  the working copy's *files* to the resumed step's recorded starting point without touching `HEAD`,
  and then writes a **Resume commit** whose tree equals that starting point's. So `HEAD` does move,
  by one ordinary commit on top of what the ended attempt left; what never happens is a reset, a
  forced push, or a rewrite of history. The branch reads starting point → attempt 1's ending →
  Resume → attempt 2, which is exactly rule 3's "history is linear and only ever grows".
- **Rule 4's `Outcome` gains `interrupted`.** The commit that records what an interrupted attempt
  left carries `Outcome: interrupted`, not `failed`: a machine switching off is no fault in the work.
  The end-of-attempt words are now `failed`, `interrupted` and `cancelled`.
- Also from rule 4, now held by the code: an attempt's commit carries `Attempt`, and `Cause` is
  `card` for the first attempt and `person` for a resume. `retry` stays reserved.
