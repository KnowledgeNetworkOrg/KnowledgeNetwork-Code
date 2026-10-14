# ADR-009 — A step's state moves only as a table allows, and every move is recorded

Decided 2026-09-25 by the owner, while reviewing #186 (cancel, #54); the words, the `Interrupted`
state and the starting point added 2026-09-26. Status: **accepted. #190 built it on 2026-09-27, except
§6's step origin, which #193 builds.** *(Marked 2026-10-13: #193 built §6's step origin on
2026-09-30, PR #211.)*

The table, the words, and every way a step ends are in `STEP_MOVES_SPEC.md`. This record decides
that they exist, and why.

This record **narrows**:

- `ADR-003-steps-pushed-and-runs-resumed.md` §2 and §4: *the row is an index … the branch is the
  append-only truth*, and *the row holds only the current state*. The database now also keeps
  every move a step makes. The branch still keeps each attempt's work.
- ADR-003's restart rule: a step the tool's stopping ends is `Interrupted`, not `Failed`.
- ADR-003 rule 3's checkpoint: a retry goes back to the step's recorded starting point.
  *(Changed 2026-10-06 by #307, in place and without a mark: it said "a resume". "Resume" became
  "retry" the same way in the problem, §3, §5, §7 and the cards, for the addendum of 2026-10-06. Marked 2026-10-13.)*
- `ADR-008-loops-live-inside-a-stage.md` §2 and §4: the steps a loop inserts are marked as that
  loop's, instead of being recognised by their kind, stage and name. A Check that goes round is
  `FixRequested`, not `Retried`.
- `RUN_STORE_DESIGN.md` §5 and §7: `Skipped` is no longer written, `Retried` is renamed, and
  `Interrupted` is added.

It **keeps**:

- the list is a line a person authors, and no step has a condition (ADR-004, ADR-008);
- a run's state is read off its steps (`RUN_STORE_DESIGN.md` §2);
- the card and the pull request belong to GitHub.

## The problem

- **The row is flat.** A run's steps are one JSON list, each step with a stage and a state.
  ADR-008's two tiers are not in it.
- **Loops are guessed from the list.**
  - `CheckLoop.FixesBefore` counts Check and Edit pairs backwards.
  - `RunEdits.IsLoopStep` takes any Review, or any Edit in the Review stage.
  - A pause is found by its name, "Decide".

  On a list a person writes, the guesses go wrong (#183 §2 and §4).
- **Nothing checks a move.** The `RunEdits` helpers set a state without reading the one before
  it, so whether a move may happen is decided across `RunCoordinator` by in-memory flags and
  locks. Reviewing #186 found three bugs where a cancel met a step that was changing state.
- **A move that writes no commit leaves no record:** a step starting, a restart failing it, a
  Decide step's answer (#183 §1).
- **Three words say something that did not happen** (`STEP_MOVES_SPEC.md` §4):
  - a Check that went round is `Retried`, though it is never run again;
  - a step the tool's stopping cut off is `Failed`, drawn red, though nothing is known to be wrong
    with its work;
  - a shutdown while the brief is built, when a pass begins, is recorded as the card being
    unreadable.
- **A run the tool stopped between two steps is stuck.** The startup visit looks only for a
  running step, so it finds none. The run reads as waiting, but no step can be answered, and only
  Cancel, then Discard, is offered (`STEP_MOVES_SPEC.md` §4, C4).
- **Where a step started is not recorded.** #74 found its checkpoint from the commit of the step
  before, and had to refuse a retry when that step recorded none.

## The decision

### 1. Stages have rules, and no stored state

- Plan → PlanReview → Implementation → Review → Delivery, never back (ADR-008 §1 and its
  addendum of 2026-09-26).
- The tool adds or drops steps only directly after the step that just finished, before the next
  one starts, and only in that step's stage.
- A stage's state is read off its steps. A step has left Waiting when its state is not Waiting,
  which includes one charged with failure before it began:
  - **Waiting:** none of its steps has left Waiting;
  - **Active:** one has left Waiting, and not all are done;
  - **Done:** all are done.
- The run board keeps its column rule: a run is drawn in the stage of its current step, or of its
  last step once every step is done. That is not always the Active stage — a run waiting at a gate
  that opens its stage sits in a stage that is still Waiting — so the board does not use it.

### 2. A step moves only as one table allows

- The table is `STEP_MOVES_SPEC.md` §2. Anything it does not list is refused.
- **Eight states:** `Waiting`, `Running`, `Succeeded`, `FixRequested`, `Failed`, `Interrupted`,
  `Cancelled`, `Paused`.
- **Twelve events:** `Start`, `Finish`, `RequestFix`, `Fail`, `Interrupt`, `Cancel`, `Answer`,
  `ContinueWithFeedback`, `ContinueWithoutResolution`, `Pause`, `Resume`, `Retry`. *Thirteen, with
  `RunOutOfAllowance`, by the addendum of 2026-10-02 below.*
  *(Changed 2026-10-06 by #307, in place and without a mark: it said seven states, without `Paused`,
  and ten events ending `Continue`, `Accept`, `Resume`, eleven with `RunOutOfAllowance`. Marked 2026-10-13.)*
- **`Retry` and `Resume` are the only moves backwards.** `Retry` returns a tool's or an agent's
  step to `Running`, and a person's step to `Waiting`, since a person's step never runs. `Resume`
  returns a `Paused` decision to `Waiting`, with its three choices back. *(Changed 2026-10-06 by
  #307, in place and without a mark: it said "Resume is the only move backwards". Marked 2026-10-13.)*
  *(Narrowed 2026-10-04 by #167 and 2026-10-10 by #270, addenda below: a Land step retries to
  `Waiting` too, whether or not it started. Marked 2026-10-13.)*
- **The Land step is the only step that cannot be cancelled once it has started.** Publishing
  half of the work is worse than finishing it (#186). It can still be interrupted.
- **Every word is stored**, so `RUN_STORE_DESIGN.md` §5's rules apply to the events as they do to
  the states.

### 3. The words say what happened

Each word was chosen by the owner, on 2026-09-26, after every way a step ends was laid out
(`STEP_MOVES_SPEC.md` §4):

- **`RequestFix` and `FixRequested`**, for a Check that said FAIL while rounds were left. It was
  `Retried`, which says the step ran again; it does not. A Fix and a new Check follow it.
  *(Narrowed 2026-10-02 by ADR-008's addendum of that date, #195: a Check that said FAIL is
  `FixRequested` whenever the run moves past it, to a Fix and another Check or, with no rounds left,
  to a decision; so is one that said BLOCKED (#173, built by #258). Marked 2026-10-13.)*
- **`Interrupt` and `Interrupted`**, for the tool stopping — a normal shutdown, a crash, or the
  machine switching off. Until now that was `Failed`. It differs from a failure in everything a
  person sees: the board is not told, the draft is left open, nothing is known to be wrong with
  the work, and the answer is always to retry. The board reads a step's state, not its moves, so
  only a state of its own keeps it from being drawn as a red failure. A run with an interrupted
  step is itself `Interrupted`.
- **A stop while the brief is built, when a pass begins, is an interrupt,** not an unreadable card: the
  next step, if a tool's or an agent's, moves `Waiting → Interrupted`; a person's step is marked
  reached, as walking to it would have done.
- **Every event is a verb.** `GoRound` and `Restart`, the words first written here, were a
  metaphor and a false description, and are not used.

### 4. One function makes every move

- Every change to a step's state goes through one function, inside the store's write transaction:
  1. read the step's state;
  2. check the move against the table;
  3. write the step and append the move, or refuse.
- **The caller names the event.** It cannot be worked out from the states before and after:
  `Waiting → Succeeded` is an `Answer`, a `ContinueWithFeedback` or a
  `ContinueWithoutResolution`. *(Changed 2026-10-06 by #307, in place and without a mark: it said
  "an `Answer`, a `Continue` or an `Accept`". Marked 2026-10-13.)*
- Two moves that race are settled by the store: one is written, and the other is refused. A
  refused move ends quietly when it lost a race, and is logged as an error otherwise.
- A new run is saved with its first step already running, so `Add` makes that first move too —
  `Waiting → Running` for the prepare step — through the same function, in the transaction that
  writes the new row.
- Ending the agent and waiting for it to exit stays the coordinator's job. The table only says
  which move the record may make next.
- A test walks every state against every event.

### 5. Every move is recorded, with where the step started

- A new append-only table, `StepMoves`, holds one row per move (`RUN_STORE_DESIGN.md` §11).
- A step's previous state is its last move's `FromState`; a step with no moves has never left
  Waiting. **Narrowed 2026-10-11 by #373:** its last move with its `StepId`.
- A Decide step's move names the answer, `ContinueWithFeedback`, `ContinueWithoutResolution` or
  `Pause`, so the choice outlives the process (#183 §1). *(Changed 2026-10-06 by #307, in place and
  without a mark: it said "`Continue` or `Accept`". Marked 2026-10-13.)*
- The step keeps its `State`. It is a copy of its last move's `ToState`, written by the same
  function in the same transaction, and nothing reads the moves to find a step's state.
- **Every attempt of a tool's or an agent's step records its starting point:** the commit the
  working copy stood at when the step moved to `Running`. The step holds its current attempt's
  as `startCommit`; the move that started each attempt holds that attempt's; a move that ends a
  step holds the commit the step ended on, when it made one.
- **The starting point is what a retry goes back to** (`STEP_MOVES_SPEC.md` §3). Going back moves
  the files, never the record or the branch: the moves are only appended to, and the branch only
  grows (ADR-003 rule 3).

### 6. A loop's steps carry their loop

Built by #193, the loop-marks card that follows #190, not by #190. *The card's first name was "loop
marks"; after the rename in the addendum below it is "each step carries its origin".*

- Each step gains two fields:
  - **`Loop`:** `Review`, `Check` or `Land`, the loop that inserted it. Empty for a step on the
    person's list. *Renamed `Origin`, and never empty, by the addendum below.*
  - **`Round`:** which pass of that loop, counted from 1, and restarted by a Continue. *Keeps
    counting across a Continue, by the addendum below.*
- The loops read these instead of guessing:
  - the upper bound is read off the last round;
  - Accept drops only the steps its loop inserted;
  - a pause is an Approve step with a loop, so a person's own step named Decide is not one. *An
    Approve step whose origin is not `Workflow`, by the addendum below.*
- This is a mark on the step, not a new kind, so ADR-008's "no new kind" holds.

**Addendum, 2026-09-28 (owner), before #193 built it.**

- **`Loop` is renamed `Origin`**, of type `RunStepOrigin`: `Workflow`, `ReviewLoop`, `CheckLoop`
  or `LandLoop`. It says where the step came from, which "loop" did not: it read as the loop a
  step belongs to. It is never empty. A step copied from the workflow is `Workflow`, the default,
  so a stored step without the field reads as one. *(Since 2026-10-13 a pause may also be one
  outside a loop, which has no loop, and `CheckLoop` is no longer written: a step added for a
  failing Check is its loop's. ADR-013 §1 and §8, ADR-014.)*
  *(Narrowed 2026-10-13 by ADR-010's addendum on locked files: an origin of its own, `LockedFiles`,
  for the decision the tool inserts after a step that changed locked files. It is not a loop, and it
  is answered by two more events, `Allow` and `Drop`.)*
- **The words follow:** a *workflow step* and an *added step*, not a person's step and a loop
  step. "A person's step" clashed with a step a person performs (`RunPerformer.Person`). A pause
  is an Approve step whose origin is not `Workflow`.
- **A round keeps counting across a Continue** (the owner's answer of 2026-09-27): after a pause
  at round 5, the next round is 6. The bound counts the rounds since the loop's last pause, so a
  Continue still grants a full bound. A pause carries the round it paused in, and 0 when it
  pauses before the loop's first round.
- **A loop reads only its own rounds.** A step another loop added is round 0 to it.
- **Added 2026-09-30, from the audit of #193: a bound counts within one loop instance.** A loop
  instance is found by starting at the step and walking back through steps whose origin is that
  loop, stopping at the first step that is not. A pause met on the walk counts; a pause before the
  step that stopped the walk belongs to an earlier loop and does not. So a workflow step ends the
  walk: a second Review the workflow wrote starts its own loop, and its own count from round 1.
- `LandLoop` is defined now; #167 is the first to set it.

### 7. `Skipped` is no longer written

- It was written only after a failure, a cancel or a restart, to say that the run ended before
  the step. The run's state already says that.
- The page shows a waiting step of an ended run as skipped. The run's record file stops writing
  it too.
- Retry then has one move backwards, not two: the steps after the retried one never left
  Waiting.
- The word is retired. After the fresh start in §8 no row holds it, nor `Retried`.

### 8. The database starts afresh

- Few runs exist, so version 3 drops them rather than copying them. That also makes renaming
  `Retried` free: a renamed word is a stored-data change (`RUN_STORE_DESIGN.md` §5), and no row
  will hold the old one.
- The dropped runs' working copies stay on disk, for a person or #41's sweep to remove. Their
  branches stay on GitHub.

**Addendum, 2026-10-02 (owner), #197.**

*(Changed 2026-10-06 by #307, in place and without a mark: "resumes it" and "Resuming" below were
renamed "retries it" and "Retrying", by the addendum of 2026-10-06. Marked 2026-10-13.)*

- **`Interrupted` now means the work was cut off from outside**, not only that the tool stopped:
  both the tool stopping and the account's usage allowance running out end a step this way.
- **Running out of allowance ends an agent's step `Running → Interrupted` by a new event,
  `RunOutOfAllowance`.** There are now eleven events.
- The board is not told, the draft stays open, the step is drawn apart from red, and a person
  retries it with #74 once the allowance resets.
- **A step the silence watch stops is `Interrupted` by `Interrupt`** *(2026-10-02, #94)*: nothing is
  known to be wrong with the work, and the answer is to retry.
- Retrying without a person is not taken now.
- The "Still open" bullets about how running out of allowance is reported are settled by this
  addendum and are marked so below; they are kept as history.

**Addendum, 2026-10-02 (owner), #200.**

- **§4's "saved with its first step already running" holds only when there is room.** A run asked
  for when the limit of runs at once is reached, when another run is already waiting, or when the
  queue is held is saved with no move at all, and the prepare step's ordinary `Start` begins it
  later. `Add` takes a flag to say so.
- **The table is unchanged.** Only the derived run state gains a word: `Queued`, a run whose prepare
  step has not begun.

**Addendum, 2026-10-04, #167.**

*(Changed 2026-10-06 by #307, in place and without a mark: "resume" below was renamed "retry", by the
addendum of 2026-10-06, and "§1's "Resume returns…"" became "§2's "`Retry` returns…"". Marked 2026-10-13.)*

- **A Land step that never started retries to `Waiting`, not `Running`.** §2's "`Retry` returns a
  tool's or an agent's step to `Running`" holds for a Land that has started; a Land with no started
  time has no starting point to return to. The walk runs the trial merge while Land waits, and a
  Resolve can only be inserted in front of a waiting Land, so a Land whose trial fetch failed must
  not retry as `Running`: it waits, and the ordinary `Start` begins it once the trial is clean.
  **Lifted 2026-10-10 by #270:** a Land that has started retries to `Waiting` too (addendum below).
- **A retry returning a tool's or an agent's step to `Waiting` clears its start time** with its
  starting point, so the step still reads as never started however often it is retried. Otherwise
  the second retry after a failed trial fetch would read the step as started but without a
  starting point, and refuse it.
- **A cancel keeps what a person's step was asking, and a retry puts it back** *(2026-10-06, #305)*.
  The cancel's sentence replaces the step's `Detail`, which at a decision is the reason the loop
  stopped, so the question is held in `AskedWhenCancelled` until a retry returns the step to
  `Waiting`.

**Addendum, 2026-10-06, #268.**

- **§1's "only in that step's stage" has an exception.** The Land loop's Resolve and its Check go
  into Delivery, directly before Land, after a step of another stage. Its pause takes the stage of
  the step before it (#271).
- **§6's "loop instance" rule of 2026-09-30 is widened for a loop that runs inside another.** A
  loop's count walks over the steps of a loop that may run inside it, and counts only its own
  rounds. Only the Land loop has one, the check loop, so its Resolves are counted across the Checks
  and pauses the check loop adds between them (#271).
- **A pause records its answer as a word.** `PauseAnswer` is Continue or Accept, written in the same
  write as the steps the answer adds. `AcceptedOpenFindings` is no longer written, and is read only
  for steps stored before `PauseAnswer` (#272). *(Renamed 2026-10-06 by #305, PR #307:
  `PauseAnswer` is now `RunStep.Decision`, and `AcceptedOpenFindings` is no longer read, addendum
  below. Marked 2026-10-13.)*

**Addendum, 2026-10-06, #305.**

- **The three answers are renamed for what they do.** `Continue` becomes
  `ContinueWithFeedback`, `Accept` becomes `ContinueWithoutResolution`, and a new `Pause` rests the
  run. The old `Stop` — a cancel at the pause — is gone: a cancel is `Cancel` on the run, offered
  beside `Resume` on a paused run.
- **`Paused` is a state, and it is not an ending.** `Waiting → Paused` by `Pause` at a decision;
  `Paused → Waiting` by `Resume`, with the three choices back; `Paused → Cancelled` by `Cancel`.
  `IsEnded` stays Finished, Failed, Interrupted and Cancelled, so a paused run still holds no slot
  and still blocks a new run on its item.
- **`Resume` is renamed `Retry` for an ended run**, which is the only move that brings back a
  Failed, Interrupted or Cancelled run. `Resume` now means only leaving `Paused`; `Retry` now means
  only bringing back an ended one.
- **§5's stored answer is the step's own `Decision`.** `AcceptedOpenFindings`, the fallback for
  runs stored before `PauseAnswer`, is retired along with the rule that an answered decision with no
  word read as `Continue` (#272). The store's layout goes up a version and refuses an older file
  rather than mapping the old words (`RUN_STORE_DESIGN.md` §5 and §6).

**Addendum, 2026-10-08, #194.**

- **One decision, one write.** A step's ending, or a person's answer, is saved in the same write as
  every step it adds or drops. The outside world — the pull request's body, GitHub, the branch —
  catches up afterwards. A run stopped between two steps therefore has the whole list the loop
  chose, not the ending without its steps.
- **A run stopped between two steps is ended at the next start, as C3 is.** A run whose next step is
  a tool's or an agent's is marked `Interrupted` with "The tool stopped before this step began." and
  waits for a person to Retry; it never starts by itself. A run whose next step is a person's is
  marked reached, as walking to it would have, so the person can answer it. The visit never tells
  the board, closes a draft or publishes (`STEP_MOVES_SPEC.md` §4, C4).
- **§1's add-or-drop rule is enforced by the store.** Steps are added or dropped only directly after
  the last step that has left waiting, inside that step's own write; or, when nothing is running and
  the next step has not started, in a write of their own. They sit together there: a change may not
  keep a waiting step while adding on both sides of it, and a move's own changes never touch the
  list at or in front of the moved step. An answer drops only the waiting steps of
  the pause's own loop directly after it, never a step from the person's list or Land. The Land
  loop's Resolve and its decision are the write of their own.
- ~~**A step's recorded history moves with its step.** When a step is inserted in front of one that has
  already moved — a Land step a retry returned to `Waiting`, say — the `StepMoves` positions after the
  insert point shift in the same write, so no move is read as another step's (#280). The
  `StepCosts` positions shift by the same rule, so the two tables never disagree, and a drop that
  would land on a step with recorded history is refused rather than losing it.~~
  **Superseded 2026-10-11 by #373:** nothing is shifted and no drop is refused. Every row names its
  step by the step's `Id`, and a dropped step is kept in `DroppedSteps` (addendum below).
- **Opening a pull request is "find or open".** The number is written down in a later write than the
  one that created the pull request, so a stop in between loses it. Every open looks for an open pull
  request from the run's branch first and adopts it, so a retry does not open a second one while
  the first is still open. A lookup that fails opens nothing. A draft adopted mid-run has its number
  written down before anything else is asked of GitHub; Land saves an adopted number with its
  ending, whether it succeeds or fails.

**Addendum, 2026-10-10, #270.**

- **`Retry` returns a Land step to `Waiting` whether or not it started.** The trial merge is run
  while Land waits, so a Land that had started, failed and is resumed no longer lands as it stands:
  it is tried again, and a base that moved on puts a Resolve in front of it, exactly as for a Land
  reached for the first time. Opening the pull request being "find or open" and marking an
  already-ready pull request ready being a no-op make Land's outside work safe to repeat.
- **A resumed Land may be cancelled, and the cancel closes its pull request.** A retry clears the
  step's start time, so a resumed Land reads exactly as one that never started, and
  `Uncancellable` accepts a cancel. The pull request a failed Land left is almost always a draft, so
  the cancel closes it as any other cancel does. It was already ready only when Land got past
  marking it ready: gh reported a failure after GitHub had made the change, or the tool stopped
  while Land cleared the run record. Nothing was merged either way, and the branch stays.
- **A cancel that may have lost its pull request number looks for one by the run's branch** and
  closes what it finds (owner, 2026-10-11). A run with no review or approve step opens its pull
  request at Land, ready rather than a draft, and gh can fail after GitHub has made it, so the
  number is never written down. A retry that went on would adopt it; a cancel would otherwise
  leave it open. So a cancel with no number looks when the run is past its draft's boundary, or
  has no draft and its Land has run before (at Land, or at a Resolve its trial put in front of
  it); a first Land costs no lookup. What it closes there may be a ready pull request. A lookup
  that fails is said in the step's words, and the cancel still goes ahead: it never refuses.

**Addendum, 2026-10-11, #373.** A run's history is append-only. Every step has an `Id`, given when
it is created and never changed or reused; `StepMoves` and `StepCosts` rows name their step by it,
keep the position the step held when they were written as a fact of that moment, and are never
updated, or deleted while the run exists, which the database refuses. A dropped step leaves the list
and the run keeps it in `DroppedSteps`.

**Addendum, 2026-10-12, #374.** A step's commit and its file are named by the same identity.
Every step commit carries a `Step-Id` trailer beside `Step-Position`, and the words file is
`.kncode/runs/<runId>/<NNN>-<stepname>-<performer>.md` with `NNN` the zero-padded `Id`
(`ADR-007` §2). `Step-Position` stays as where the step stood when the commit was made, but nothing
finds a step by it.

## Considered, and not taken

- **A steps table.** The fresh start would make it free to adopt. A run is still read whole, and
  the moves are the only thing read apart from it, so `RUN_STORE_DESIGN.md` §3's reasons stand.
  **Narrowed 2026-10-11 by #373:** steps now have an identity, and it stays inside the list
  (`RUN_STORE_DESIGN.md` §13 rule 3).
- **Stages as rows with a state of their own.** Every fact about a stage is read off its steps,
  so a stored stage state would be a second copy that could disagree with them.
- **A workflow engine.** The table says whether a move is allowed, never which step comes next
  (`VISION.md`). *(Marked 2026-10-12: `VISION.md`'s addendum of 2026-10-04 since allows one engine
  of the tool's own, which decides what follows an event by rules in its code. The table still
  says only what is allowed.)*
- **An interrupted step that stays `Failed`, with its move saying why.** Fewer states, but the
  board reads states, so it would go on drawing a switched-off machine as a red failure.
- **A separate state for every cause of failure.** The causes that fail a step — the agent, the
  card, GitHub, the allowance — share their consequences and a person's next action, and the line
  between them is not always clear: a refused publish may be the network or a conflict. The
  step's sentence names the cause.

## What it costs, honestly

- **History in the database.** ADR-003 kept the row an index so it could be updated freely. The
  moves are only ever appended, and go with their run on Discard.
- **A second table.** With #77's `Workflows` it is three, the point `RUN_STORE_DESIGN.md` §10
  set for reconsidering Entity Framework.
- **The runs on the board today are lost.**
- **A step's state is kept twice,** on the step and as its last move. One function writing both
  in one transaction is what keeps them equal.
- **Reading the working copy's commit before every start:** one local git call per step.

## Still open

- **Whether a cancel or an answer claims its step in the store before its slow work:** ending the
  agent, or sealing the answer's commit. Today the move is recorded after that work, so #186's
  `Cancelling` flag and `_writing` slot still guard it. A stored in-between state would let them
  go, and a restart would then have to end a claimed step.
- **Endings no mechanism recovers from.** A Check that still fails after its last round, a Fix with
  nothing to answer, and how running out of allowance is reported each need a design session (`STEP_MOVES_SPEC.md` §6). The recovery each other ending has, where
  its record lives and what it costs, is `STEP_MOVES_SPEC.md` §5. *(The allowance part is settled
  by the addendum of 2026-10-02, #197. The A4 part — the failed Check — is settled 2026-10-02 by
  #195: it no longer fails the run but pauses at a Decide. The B7 part — a Fix with nothing to
  answer — is settled 2026-10-08 by #196: the Review or Check that loses its words fails itself,
  so the Fix is never reached and an ordinary retry re-runs that step.)*
- **Resolving an ending without a person.** `STEP_MOVES_SPEC.md` §5 maps which endings could be;
  ADR-003 keeps it a person's decision until a card changes that.
- **Running out of allowance is reported as the card failing,** though the code says it must not
  be (`STEP_MOVES_SPEC.md` §4, B5). *(Settled 2026-10-02 by the addendum above, #197: it ends
  `Interrupted`, and the board is not told.)*
- **A run the tool stopped between two steps stays stuck** (`STEP_MOVES_SPEC.md` §4, C4), when
  the process ends before the run reaches its next step: a crash, the machine going off, or a
  shutdown that exits first. Since #190 a stop the run's work outlives is recorded at the next step
  as C3. *(Settled 2026-10-08 by #194 and the addendum above: one decision is written in one move, so
  the step after the gap is the one the loop chose, and the startup visit ends such a run as C3.)*

## The cards, in order

1. **#190** — the table, the recorded moves and their starting points, the new words, the
   attempt number, the fresh start, and the stage rename. Every run takes the same steps and
   makes the same commits and pull requests; only the words for three endings change.
2. **#193, the step origin** — §6, and switching the guesses to the marks. The one card that
   changes how loops decide, so it is reviewed on its own.
3. **#194, the stuck run** — a loop's added steps written in the same move as the
   ending that decides them, and the startup visit extended to a run stopped between two steps.
   Nothing waits on it.
4. **#74** — retry, going back to the recorded starting point, from `Failed`, `Interrupted` or
   `Cancelled`.
5. **#183 and #167**, which build on the marks and the record.

`IMPLEMENTATION_ORDER.md` holds the same order.

*Re-ordered 2026-09-30, after the wave 1 cards were audited: #200, a cap on concurrent runs, runs
before #74, and #194 follows #183. `IMPLEMENTATION_ORDER.md`, "Revised on 2026-09-30" and items 10
to 17, holds the order now.* *(Both citations of `IMPLEMENTATION_ORDER.md` here mean the version now
at `archive/IMPLEMENTATION_ORDER_2026-10-07.md`. Marked 2026-10-13.)*
