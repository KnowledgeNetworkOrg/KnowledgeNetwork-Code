# Step moves — the words, the table, every way a step ends, and how a run recovers

Written 2026-09-26 while reviewing #191, from the code on `main` at `0c4f40a`.
`ADR-009-step-moves-are-checked-and-recorded.md` decides that a step's state moves only as a
table allows, that every move is recorded, and that a step records where it started. This file is
that table, and the list of every way a step ends, each traced to the code that makes it. Where the
code and this file disagree, one of them is a bug: find out which before changing either.

#190 built the words, the table and the starting point on 2026-09-27. #74 (resume) is the first
to read the starting point. Nothing here builds an automatic resolution (§5).

**This is a living catalogue.** Every ending says how a run recovers from it, where that recovery
leaves its record and what it costs (§5), or that it needs a design session (§6). It grows as new
endings are found (§7).

## 1. The words

### A step's states

| State | Means | The run moves past it? |
| --- | --- | --- |
| `Waiting` | not reached yet, or reached and waiting for a person's answer | — |
| `Running` | a tool's or an agent's step is working | — |
| `Succeeded` | the step did its job | yes |
| `FixRequested` | a Check said FAIL or BLOCKED and the run moved past it: a Fix and another Check follow, or, once its loop has no rounds left or the Check was BLOCKED, a Decide pause. This step is not run again | yes |
| `Failed` | the step went wrong, or something it needed did | no: the run has ended |
| `Interrupted` | the work was cut off from outside: the tool stopped while the step worked or before it began, or the account's allowance ran out. Nothing is known to be wrong with the work. The run has ended *(2026-10-02, #197)* | no: the run has ended |
| `Cancelled` | a person ended it | no: the run has ended |

- **`FixRequested` was `Retried`.** Renamed because the step it marks is never tried again: a new
  step is added after it.
- **`Interrupted` is new.** Until #190 the tool stopping wrote `Failed`, and the board drew a
  machine switching off as a red failure.
- **`Skipped` is retired.** A `Waiting` step of an ended run is drawn as skipped; nothing stores it.
- `FixRequested` is drawn amber, and neither it nor `Succeeded` is ever red. `Interrupted` and
  `Cancelled` are drawn apart from red, since neither says anything is wrong with the work.

### The events

| Event | Means |
| --- | --- |
| `Start` | a tool's or an agent's step begins |
| `Finish` | the step did its job |
| `RequestFix` | a Check said FAIL or BLOCKED, and the run moved past it: a Fix and another Check follow, or a Decide pause |
| `Fail` | the step went wrong, or something it needed did |
| `Interrupt` | the tool stopped: shut down, crashed, or the machine went off |
| `RunOutOfAllowance` | the account's usage allowance ran out while an agent's step worked *(2026-10-02, #197)* |
| `Cancel` | a person ended the run: Cancel on the board, or Stop at a pause |
| `Answer` | a person answered a gate |
| `Continue`, `Accept` | a person answered a pause (a Decide step) |
| `Resume` | a person resumed an ended run (#74) |

Every event is a verb, and most lead to the state of the same meaning. The exceptions are plain:
`Start` leads to `Running`, `Resume` back to `Running` or `Waiting`, `RunOutOfAllowance` to
`Interrupted`, and the three answers to `Succeeded`.

### The run's own state, derived from its steps

`Working`, `Idle`, `Finished`, `Failed`, `Interrupted`, `Cancelled` and `Queued` *(`Queued` added
2026-10-02, #200)*. `Queued` is a run stored with no move made, its prepare step not begun; it is
not ended. A run is **ended** when it is `Finished`, `Failed`, `Interrupted` or `Cancelled`. At most
one step of a run is ever `Failed`, `Interrupted` or `Cancelled`, because the steps after it stay
`Waiting`, and the run's state is that step's.

## 2. The table

A step starts only when every step before it is done (`Succeeded` or `FixRequested`). The table
sees one step, so the store checks this itself: `Start`, `Resume` and the three answers are refused
while any step before is not done (added 2026-09-27, #190).

| From | Event | To | When |
| --- | --- | --- | --- |
| Waiting | `Start` | Running | a tool's or an agent's step begins |
| Waiting | `Answer` | Succeeded | a person answers a gate |
| Waiting | `Continue`, `Accept` | Succeeded | a person answers a pause |
| Waiting | `Cancel` | Cancelled | a person cancels at a gate or a pause, or between two steps |
| Waiting | `Fail` | Failed | building the brief went wrong, before the step began |
| Waiting | `Interrupt` | Interrupted | the tool had stopped by the time the run reached this step, before it began (§4, C3) |
| Running | `Finish` | Succeeded | the step did its job |
| Running | `RequestFix` | FixRequested | a Check said FAIL or BLOCKED |
| Running | `Fail` | Failed | the step went wrong |
| Running | `Interrupt` | Interrupted | the tool stopped while the step worked |
| Running | `RunOutOfAllowance` | Interrupted | the allowance ran out while an agent's step worked *(2026-10-02, #197)* |
| Running, not the Land step | `Cancel` | Cancelled | a person cancels while the step works |
| Failed, Interrupted, Cancelled — a tool's or an agent's step | `Resume` | Running | #74; the attempt goes up by one |
| Failed, Interrupted, Cancelled — a Land step that never started | `Resume` | Waiting | #74; the trial merge is tried again while it waits *(2026-10-04, #167)* |
| Failed, Interrupted, Cancelled — a person's step | `Resume` | Waiting | #74; the attempt goes up by one |

Everything else is refused.

- **`Resume` is the only move backwards.** `Succeeded` and `FixRequested` are final.
- **A person's step never runs.** It waits until it is answered, so resuming one puts it back to
  `Waiting`, marked reached, where it can be answered again. No move leaves `Running` on one.
- **A Land step that never started resumes to `Waiting`.** Its trial merge is run by the
  coordinator while it waits, and a Resolve can only be added in front of a waiting Land, so a
  resume must not put a never-started Land back to `Running` (2026-10-04, #167). A Land that did
  start still resumes to `Running` and lands as it stands.
- **Only a person's step is answered, and only a Check asks for a fix.** `Answer`, `Continue` and
  `Accept` move only a person's step, `Start` and `Interrupt` never do, and `RequestFix` moves only
  a Check. The "When" column says so; the table refuses the rest (added 2026-09-27, #190).
  **Only an agent's step runs out of allowance** (2026-10-02, #197): the tool's and the person's
  steps do not spend it.
- **The Land step cannot be cancelled once it has started.** Publishing half of the work is worse
  than finishing it (#186). It can still be interrupted: a machine can switch off mid-publish.
  "The Land step" means that one step, not the Delivery stage; a Resolve or Check a loop inserts
  there is an ordinary step.
- **The tool stopping never moves a person's step.** Nothing was lost. A person's step the run had
  reached stays `Waiting` and can be answered after the restart. One the run was about to reach
  while it built the brief a pass begins with is marked reached (§4, C3), which records a time and moves no state —
  exactly what walking to it would have done (ADR-003, the restart rule). A person's step can still
  end `Failed` before it is reached, when building the brief goes wrong (§4, B2).
- **The caller names the event.** The store reads the step's state and checks the pair. The event
  cannot be worked out from the states before and after: `Waiting → Succeeded` is an `Answer`, a
  `Continue` or an `Accept`.

## 3. Where each step starts

- **Every attempt of a tool's or an agent's step records its starting point:** the commit the
  working copy stood at when the step moved to `Running`, by `Start` or by `Resume`. The step holds
  its current attempt's as `startCommit`; the move that started each attempt holds that attempt's.
- **Some steps have none, and need none.**
  - Prepare: there is no working copy yet.
  - A person's step: it never runs, and nothing changes until its answer is sealed.
  - A step that ended while still `Waiting`: it changed nothing.
- **Every move that ends a step records the commit that attempt ended on**, when it made one. So the
  moves say where the branch stood at every start and every ending. Land makes no commit of its
  own: its `Finish` records the commit the working copy stood at once it had published, usually the
  last step's.
- **The starting point is where a resume goes back to.** #74's first text found it by taking the
  commit of the step before, and refused a resume when that step had recorded none — a commit that
  could not be written, for instance. The recorded point is exact, including after a person's
  answer and after a step a loop inserted.
- **Going back moves the files, never the record or the branch.** The moves are only appended to.
  The branch only grows: what the ended attempt left is committed first, then a commit whose files
  equal the starting point (ADR-003 rule 3, #74). Nothing is reset and nothing is force-pushed.

## 4. Every way a step ends

Each row is traced to `main` at `0c4f40a`. "Today" is what the code wrote before #190; the moves
are what it writes after. **2026-09-27:** #190 built the moves, so they are what the code writes
now, and "Today" is kept as the history of what they replaced. There are 20 endings with a move, one stop that leaves a run stuck with
no move at all (C4), and two cancels that are refused.

### A. The step's work went wrong

- The run's draft pull request is closed, except at Land.
- The project board is told the run failed, **if** the owner has mapped that moment to a column.
  It is unmapped by default.
- The steps after it stay `Waiting`.
- A1–A4 commit what the agent left with `Outcome: failed`, and push it. A5 has no agent and makes
  no step commit.

| # | What happened | Moves | The sentence on the board |
| --- | --- | --- | --- |
| A1 | The agent reported failure, or exited with an error | Waiting `Start` Running `Fail` Failed | "The *step* step failed: …" |
| A2 | The agent ran past its time limit and was killed | Waiting `Start` Running `Fail` Failed | "The agent was stopped after *n* minutes without finishing." |
| A3 | The agent finished, but its result does not count: a Plan with no plan, an Edit that changed nothing, a Fix that said nothing, a Check with no PASS, FAIL or BLOCKED, a Review with no verdict *(2026-10-02, #217: the verdict may stand on a line of its own anywhere before the findings and outside a code block, not only on the first line)*, a Resolve that left a conflict marker *(2026-10-04, #167)* | Waiting `Start` Running `Fail` Failed | "The *step* step failed: " and the reason, such as "the agent finished but changed no files" |
| A4 | A Check said FAIL, and its loop has no rounds left — **no longer reached since #195 (2026-10-02):** the run pauses at a Decide (E3) rather than failing | Waiting `Start` Running `Fail` Failed | "The check step failed: " and the Check's first line |
| A5 | Publishing was refused or went wrong: the push, or the pull request | Waiting `Start` Running `Fail` Failed | "The work could not be published: …", or landing's own sentence. The draft is left open |
| A6 | The trial merge's fetch failed, so Land was never started *(2026-10-04, #167)* | Waiting `Fail` Failed | "Whether this branch conflicts with *base* could not be checked, so nothing was published. …" A resume returns the never-started Land to `Waiting` and tries the trial again |

### B. The step could not be done at all

The same draft and board consequences as A, except B5, which now has C's consequences (2026-10-02,
#197): the board is not told, and the draft is left open. Only B3 and B5 commit anything: the agent
was started, or reached, and what it left is committed with `Outcome: failed` — or, for B5,
`Outcome: interrupted`.

| # | What happened | Moves | The sentence on the board |
| --- | --- | --- | --- |
| B1 | The working copy could not be made | Running `Fail` Failed — Prepare is already running when a run is created with room to start; a queued run's Prepare is started from Waiting when its turn comes *(2026-10-03, #200)* | git's own explanation, or "Preparing the working copy failed: …" |
| B2 | Building the brief, when a pass begins, threw something unexpected | Waiting `Fail` Failed — charged to the step the run was about to take, which may be a person's step | "The card could not be read: …" |
| B3 | The agent program could not be started | Waiting `Start` Running `Fail` Failed | "The agent could not be started: …" |
| B4 | The list has a kind of step this tool cannot run yet | Waiting `Start` Running `Fail` Failed | "This tool cannot run a step of kind *kind* yet." |
| B5 | The account's usage allowance ran out | Waiting `Start` Running `RunOutOfAllowance` Interrupted *(2026-10-02, #197)* | "Interrupted because the account's allowance ran out. Nothing is wrong with the work; resume the run once the allowance resets." |
| B6 | Anything else the tool did not expect while running the step, or no working copy to run in | Waiting `Start` Running `Fail` Failed | "The *step* step could not be run: …", or "There is no working copy to run in." |
| B7 | A Fix had nothing to answer: the Review or Check before it left no words | Waiting `Start` Running `Fail` Failed | "The review this step answers left no words, so there was nothing to fix. This step did not run." (or "check") |

- **B2 is not a GitHub error.** When GitHub cannot be reached or answers with something unreadable,
  the card reader logs it and the run carries on with the card's title alone. Nothing retries the
  read. B2 is left for what nobody expected — until #190, mostly the tool shutting down (C3).
- **B5 contradicts its own code.** The agent's outcome says running out of allowance "must not be
  reported as the card failing", yet it reaches the board by the same failure report as A. Not
  decided here. **Decided 2026-10-02 (#197): it ends `Interrupted`.**

### C. The tool stopped

The board is **not** told: moving a card because a machine switched off is worse than leaving it.
The draft pull request is left open. Nothing is committed: what an agent had done stays in the
working copy, for #74 to commit before it goes back.

| # | What happened | Moves | Today |
| --- | --- | --- | --- |
| C1 | The tool shut down normally while a step worked: Prepare, an agent's step, or Land | Running `Interrupt` Interrupted, as it shuts down | `Failed`, "The application stopped before the step finished." (or "…before the copy finished.", "…before the work could be published.") |
| C2 | The tool crashed, or the machine went off, while a step worked | Running `Interrupt` Interrupted, found at the next start | `Failed`, "The tool was stopped before this step finished." |
| C3 | The tool stopped while building the brief a pass begins with: after Prepare, or after an answer. **Added 2026-09-27 (#190):** or at any time after the step before ended, once the run reaches the next step — while its starting point is read, or while the pull request was updated or a loop decided | a tool's or an agent's step goes Waiting `Interrupt` Interrupted, "The tool stopped before this step began."; a person's step is marked reached, and no state moves | recorded as B2: `Failed`, "The card could not be read: " followed by the shutdown's own message, and logged as an error |
| C4 | The tool stopped in the gap after one step's ending was written and before the next step began, and the process ended before the run reached the next step: a crash, the machine going off, or a shutdown that exited first | **none**, before or after #190 | the run is stuck: it reads as waiting, but nothing is running, no person's step can be answered, and only Cancel is offered, then Discard once it is cancelled |

- C1 and C2 keep their sentences.
- C3 is safe to end at once. The run reaches a step only after every loop has added its steps —
  the brief is built once per pass, after Prepare and after each answer once the pause's answer has
  been resolved, and a loop decides before the walk moves on — so the step it is charged to is the
  one the run would really have taken next. The work after an answer always begins, even when the
  tool has already stopped, so a pause's answer is resolved first (2026-09-27, #190).
- **C4 is a known gap, left as it is by #190.** Its window is not small: after a step ends, the tool
  updates the pull request on GitHub before a loop adds its next steps. A normal shutdown in that
  window is C3 when the run's work reaches the next step before the process exits, but nothing
  waits for it to. Ending such a run at the next start is **not** safe today: the step after the
  gap may not be the one the loop decided on. Interrupting it and resuming would, for instance,
  publish a change whose Check said FAIL, or skip a pause a person was owed. A stuck run publishes
  nothing, so it is left stuck. The stuck-run card, #194 (after #193, the step origin), first writes
  a loop's added steps in the same move as the ending that decides them, so the gap no longer
  exists, then extends the startup visit to a run stopped between two steps.

### D. A person ended it

The card is not moved (#186). The draft pull request is closed.

| # | What happened | Moves | The sentence on the board |
| --- | --- | --- | --- |
| D1 | Cancel while an agent's step works | Running `Cancel` Cancelled | "Cancelled by a person before this step finished." The agent is ended first; what it left is committed with `Outcome: cancelled` and pushed |
| D2 | Cancel between two steps | Waiting `Cancel` Cancelled, charged to the step the run was about to take | "Cancelled by a person before this step started." |
| D3 | Cancel at a gate | Waiting `Cancel` Cancelled | "Cancelled by a person before this step finished." — reaching the gate recorded a time |
| D4 | Stop at a pause | Waiting `Cancel` Cancelled | the same as D3: Stop is a cancel, not an answer |
| D5 | Cancel while Land publishes | refused; no move | "This run has started publishing its work, which is short, so it is left to finish: publishing half of the work would be worse." |
| D6 | Cancel arriving just after the run ended by itself | refused; no move | "This run ended by itself before it could be cancelled." |
| D7 | Cancel while the run waits to start *(2026-10-02, #200)* | Waiting `Cancel` Cancelled, on Prepare | "Cancelled by a person before this step started." |

- Prepare cannot be cancelled mid-copy: it works on the tool's own stop signal, so a cancel waits
  for the copy and lands on the next step, as D2.

### A move refused on a run still going

Not an ending of its own, and never expected: the tool asks only for moves the table allows, so a
refusal on a run that has not ended is a bug. **Added 2026-09-27 (#190).** Nothing is moved or
recorded, the refusal is logged as an error, and the run's transcript is closed, since nothing in
this process will move the run again. Where it leaves the run depends on the step:

- a refused `Finish`, `Fail` or `RequestFix` leaves the step `Running`, which the next start
  interrupts as C2;
- a refused `Start` leaves the step `Waiting` and unreached, stuck as C4 is until #194.

A refusal on a run that has already ended is expected: the move lost a race to a cancel, a failure
or an interrupt, and is logged quietly.

### Not an ending, for contrast

| # | What happened | Moves |
| --- | --- | --- |
| E1 | A Check said FAIL, and its loop has rounds left | Running `RequestFix` FixRequested; a Fix and a new Check are added directly after it |
| E2 | A Review asked for fixes | Running `Finish` Succeeded; the review loop adds a Fix and a new Review after it |
| E3 | A Check said FAIL, and its loop has no rounds left since its last pause *(2026-10-02, #195)* | Running `RequestFix` FixRequested; a Decide pause is added directly after it |
| E4 | A Check said BLOCKED: something outside the change stopped the build or the tests *(2026-10-02, #173)* | Running `RequestFix` FixRequested; a Decide pause is added directly after it, with no Fix |
| E5 | The tool stopped while a run waited to start *(2026-10-02, #200)* | none: no step is running, so nothing is interrupted. The run still waits after the restart, or starts at once if nothing else is working and the queue is not held |
| E6 | The base branch conflicts when the walk reaches Land, with Resolves left *(2026-10-04, #167)* | none: Land is not started. A Resolve is added directly before Land, and the walk carries on from it |
| E7 | The base branch still conflicts when the walk reaches Land, with no Resolves left since the last pause *(2026-10-04, #167)* | none: Land is not started. A Decide pause is added directly before Land |

## 5. Recovery: what brings a run back, what it leaves behind, what it costs

### The mechanisms

Every ending waits for a person today. What a person can do, and what each leaves on record:

| Mechanism | Built | What it does | Its record, and where | What it costs |
| --- | --- | --- | --- | --- |
| **Resume** | **#74, built 2026-10-02** | The same run carries on: the ended step goes back to its starting point (§3) and runs again as its next attempt | **Database:** one `Resume` move, and the step's attempt one higher. **GitHub:** if the ended attempt left anything uncommitted, a "left behind" commit of it, carrying that attempt's own `Attempt` and `Cause`; then a commit restoring the starting point's files, with the new `Attempt` and `Cause: person`; a push after each. The run's draft pull request is reopened (one already open is left as it is), a run that never had one gets one as a fresh run does, and the board is told the run started | Storage is small: one row and at most two commits; the "left behind" commit may add files. **The real cost is the re-run:** the resumed step and the steps after it, which never ran, spend their time and the account's allowance |
| **Run again** | yes | A new run of the card, from `main` | **Database:** a new run row with its own moves. **Disk:** a new working copy, checked out from the shared clone of the repository. **GitHub:** a new branch. The old run stays until discarded | The new working copy's checked-out files, a branch on GitHub, and every step run again from the start |
| **Discard** | **#89, built 2026-10-05** | Forgets the run, but only once it has come to rest, and undoes what it published | **Database:** the row and its moves are deleted, and the working copy is removed. **GitHub:** an open pull request is closed unmerged and its branch is deleted; a merged pull request, its branch and its card are left alone; a run with no pull request still has its branch deleted. The card is moved back to the column recorded at start, the earliest run's when the card was run again, unless another run of the card is still under way. A run still working, waiting at a person's step, or unwinding from a failure is refused until it is cancelled or has rested, and a discard cut short by the tool stopping keeps the run for after the restart (ADR-003, addendum of 2026-09-15) | Frees the working copy's disk |
| **Resume without a person** | no | The tool resumes an ending on its own, up to a ceiling | **Must say who resumed.** The branch already reserves `Cause: retry`. `StepMoves` has no column saying who made a move; the card that builds this adds one. That is a version change under `RUN_STORE_DESIGN.md` §5's rules, though not a fresh start | The same as Resume, up to ADR-003's borrowed ceiling of three, spent while nobody watches. Unattended allowance is the cost to cap |

### What #74 must do, rewritten against #190

#74's text was written before this design, and the verdicts below count on it being rewritten to:

- resume a step that is `Interrupted`, as well as `Failed` and `Cancelled`;
- go back to the resumed step's own `startCommit`, not the commit of the step before;
- resume a step that ended while still `Waiting` (B2, C3, D2–D4) without restoring anything: it
  changed nothing, so it has no starting point and needs none;
- refuse a step that started but has no `startCommit` (its read failed, #190 item 6), with a sentence;
- return a person's step to `Waiting`, not `Running`;
- clear a tool's or an agent's step's start time when the resume returns it to `Waiting`, so it still
  reads as never started however often it is resumed *(2026-10-04, #167)*;
- take `Attempt` from #190 rather than adding it;
- restore a working copy without leaving a merge open *(2026-10-04, #167)*: `StepCommits.RestoreAsync`
  runs `git merge --quit` after it resets the files, so a resumed Resolve merges the base again from
  its starting point rather than carrying the ended attempt's half-merge into the next commit.

### Every ending, and whether it can recover

"Can recover" means a mechanism above brings the run back once its cause has passed. **"Needs a
design session"** means no mechanism does: repeating the same step would end the same way, or the
remedy is outside anything the tool can do.

| # | Recovery | Status | Could it happen without a person later? |
| --- | --- | --- | --- |
| A1, A2, A3 | Resume, when the cause was passing: a crashed, timed-out or wordless agent often succeeds on a second try. A wrong card needs editing, then Run again | can recover | perhaps: a resume, capped at the ceiling |
| A4 | Not an ending since #195: the run pauses (E3), and the person continues, accepts or stops | **settled by #195** (§6) | no |
| A5 | Resume, when the cause was the network or GitHub. A merge conflict is caught before Land by #167's trial (E6/E7) | can recover | perhaps |
| A6 | Resume, when the cause was the network. The never-started Land returns to `Waiting`, so the trial runs again rather than publishing unchecked *(2026-10-04, #167)* | can recover | perhaps |
| B1 | Run again: there is no working copy to resume | can recover | perhaps: a new run after a wait |
| B2 | Resume, reading the sentence first | can recover | no: the cause was unexpected |
| B3 | The person fixes the agent's setup outside the tool, then resumes | can recover | no: the setup is wrong |
| B4 | Not reached today: the only list is the built-in one, and every kind in it runs. Once #77 lets a person write lists, Run again with a corrected list | can recover, once reachable | no |
| B5 | Resume once the allowance resets; while the queue is held, no other run starts until a person releases it | can recover *(2026-10-02, #197; #200 adds that the queue is held)* | yes: a resume once the window resets |
| B6 | Resume, when the cause was passing | can recover | no |
| B7 | Resume re-runs the Fix, whose Review or Check still left no words, and it fails the same way | **needs a design session** (§6) | no |
| C1, C2 on Prepare | Run again: the working copy is recorded only when Prepare succeeds, so there is none to resume | can recover | perhaps: a new run at the next start |
| C1, C2 on any other step; C3 on a tool's or an agent's step | Resume | can recover | **the first candidate:** nothing was wrong with the work, so resuming at the next start is always right |
| C3 on a person's step | Not an ending: the step is marked reached, and the person answers it | — | — |
| C4 | None: the run is stuck, and only Cancel, then Discard, is offered | **designed, not built:** #194 (§4) | once C4 ends like C3, the same as C3 |
| A refused move on a run still going | As C2 or C4, whichever it left (§4) | a bug to fix, not an ending to recover | as C2 or C4 |
| D1–D4 | Resume, or leave it | can recover | **never:** a person decided |
| D7 *(2026-10-02, #200)* | Run again: a run that never started has no working copy to resume | can recover | **never:** a person decided |

**An edge at Land.** Land records the pull request's number in the move that ends it, once landing
returns; since 2026-09-27 (#190) a stop after that is recorded too, pull request and all. A run with
no draft, stopped while landing still worked but after GitHub had created its pull request (C1 or
C2 at Land), leaves a pull request the row does not know about: a resume would try to open a second
one and fail as A5, and Discard could not close it. Rare, and noted rather than designed for.

## 6. Design sessions needed

Each is an ending no mechanism recovers from, or, for B4, one to prevent rather than recover. Each becomes a card, labelled as needing a decision,
when its turn comes. None is in the current milestone's order.

- **A4 — a Check that still fails after its last round (#195).** Resume re-runs the Check against the same
  files, and the loop still counts its rounds as spent, so it fails again. **Decided 2026-10-02: the run pauses (#195).** A Check that
  still fails after its last fix does not fail the run: it pauses at a Decide step, as the review loop
  does at its bound, and the person continues (another round of fixes, the bound counting from the pause),
  accepts (the failing Check's words go into the pull request description), or stops.
  `IMPLEMENTATION_ORDER.md`'s decision 6 of 2026-09-24 assumed #74's resume "continues it"; it does
  not, on its own.
- **B7 — a Fix with nothing to answer (#196).** Resume re-runs the Fix, whose Review or Check still left no
  words. It is reached only when that step's words could not be sealed by a commit, since a Review
  with no words already fails as A3. The question: may a resume go back to an earlier step than the
  one that ended — here, the step whose words are missing? #74 resumes only the ended step.
- **B5 — running out of allowance, as the board hears it (#197).** The run recovers by Resume, but it is
  reported as the card failing, which the code's own comment forbids. The question: which moment,
  if any, the board is told, and whether the run should wait for the window instead of ending.
  **Decided 2026-10-02 (#197):** option 1, the step ends `Interrupted` by a `RunOutOfAllowance` move,
  the board is not told, the draft stays open, and a person resumes it once the allowance resets.
  Resuming by itself (option 3) is not taken now. Kept here as history (§7).
- **B4, when #77 is designed (tracked there):** whether saving a list with a step of a kind the tool cannot run is
  refused then, so B4 never happens.

## 7. How this file grows

This file is a living catalogue, not a finished list. It grows every time a new way to end is
found — in the code, in a review, or in a real run.

- **A new ending** gets a row in §4, with its moves and the code that makes it, and a row in §5.
- **An ending with no recovery** gets an entry in §6, and a card when its turn comes.
- **A mechanism built** — Resume, an automatic resume, anything new — gets a row in §5's first
  table, saying where its record lives and what it costs, and the rows it recovers are updated.
- **Rows are never deleted.** An ending the code no longer makes is marked "no longer reached
  since #N", so the history of why it mattered stays readable.
- **Every change says when.** A row that changes says so with its date and card, as the design
  records do.

## 8. What holds this file to the code

- A test walks every state against every event, and allows exactly §2's rows (#190).
- A store test refuses a step that begins while a step before it is not done (#190).
- Every row of §4 with a move has a test on the coordinator asserting its moves (#190).
- A card that adds an ending, a mechanism or a recovery updates this file in the same pull request.
