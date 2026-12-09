# Step moves — the words, the table, every way a step ends, and how a run recovers

Written 2026-09-26 while reviewing #191, from the code on `main` at `0c4f40a`. §1 and §2 were
checked again on 2026-10-13 against `main` at `3e834d2` (`RunModels.cs`, `StepMoveTable.cs`):
eight step states and thirteen events. The two more events, `Allow` and `Drop`, that came on
2026-10-13 with the locked-files decision were removed 2026-10-23 (#591), so there are thirteen
again.
`ADR-009-step-moves-are-checked-and-recorded.md` decides that a step's state moves only as a
table allows, that every move is recorded, and that a step records where it started. This file is
that table, and the list of every way a step ends, each traced to the code that makes it. Where the
code and this file disagree, one of them is a bug: find out which before changing either.

#190 built the words, the table and the starting point on 2026-09-27. #74 (retry) is the first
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
| `FixRequested` | a Check said FAIL or BLOCKED and the run moved past it: a Fix and another Check follow, or, once its loop has no rounds left or the Check was BLOCKED, a decision. This step is not run again | yes |
| `Failed` | the step went wrong, or something it needed did | no: the run has ended |
| `Interrupted` | the work was cut off from outside: the tool stopped while the step worked or before it began, the account's allowance ran out, or the tool's silence watch stopped it. Nothing is known to be wrong with the work. The run has ended *(2026-10-02, #197; #94)* | no: the run has ended |
| `Cancelled` | a person ended it | no: the run has ended |
| `Paused` | a person chose Pause run at a decision: the loop stops and the run rests. Nothing is cancelled, and the run has not ended *(2026-10-06, #305)* | no: a Resume moves it |

- **`FixRequested` was `Retried`.** Renamed because the step it marks is never tried again: a new
  step is added after it.
- **`Interrupted` is new.** Until #190 the tool stopping wrote `Failed`, and the board drew a
  machine switching off as a red failure.
- **`Paused` is new** *(2026-10-06, #305)*: a run resting at a decision, still live. It is not an
  ending, so it keeps its place under the run limit *(2026-10-17, #505)* and Discard refuses it;
  `Resume` brings its three choices back.
- **`Skipped` is retired.** A `Waiting` step of an ended run is drawn as skipped; nothing stores it.
- `FixRequested` is drawn amber, and neither it nor `Succeeded` is ever red. `Interrupted`,
  `Cancelled` and `Paused` are drawn apart from red, since none says anything is wrong with the
  work.

### The events

| Event | Means |
| --- | --- |
| `Start` | a tool's or an agent's step begins |
| `Finish` | the step did its job |
| `RequestFix` | a Check said FAIL or BLOCKED, and the run moved past it: a Fix and another Check follow, or a Decide step |
| `Fail` | the step went wrong, or something it needed did |
| `Interrupt` | the tool stopped: shut down, crashed, or the machine went off; or the silence watch stopped an agent's step *(2026-10-02, #94)* |
| `RunOutOfAllowance` | the account's usage allowance ran out while an agent's step worked *(2026-10-02, #197)* |
| `Cancel` | a person ended the run: Cancel on the board (§4, D) |
| `Answer` | a person answered a gate |
| `ContinueWithFeedback`, `ContinueWithoutResolution`, `Pause` | a person answered a decision (a Decide step) *(renamed and added 2026-10-06, #305)* |
| `Resume` | a person resumed a paused run: the decision goes back to waiting *(2026-10-06, #305)* |
| `Retry` | a person retried an ended run (#74) *(renamed from `Resume` 2026-10-06, #305)* |

Every event is a verb, and most lead to the state of the same meaning. The exceptions are plain:
`Start` leads to `Running`, `Retry` back to `Running` or `Waiting`, `Resume` to `Waiting`,
`RunOutOfAllowance` to `Interrupted`, and the answers that end a decision (`ContinueWithFeedback`,
`ContinueWithoutResolution`) to `Succeeded`. *(The `Allow` and `Drop` events were removed
2026-10-23, #591.)*

### The run's own state, derived from its steps

`Working`, `Idle`, `Finished`, `Failed`, `Interrupted`, `Cancelled`, `Paused` and `Queued`
*(`Queued` added 2026-10-02, #200; `Paused` added 2026-10-06, #305)*. `Queued` is a run stored
with no move made, its prepare step not begun. A run is **ended** when it is `Finished`, `Failed`,
`Interrupted` or `Cancelled`; `Queued` and `Paused` are not ended.

The run's state is read in this order *(2026-10-29, #417, ADR-013 §5)*:

- **`Working` while any step is `Running`.** A round's two reviewers are both `Running` together,
  and the run stays working until both have ended.
- **Otherwise the first step in list order that the run cannot move past decides**: `Cancelled`,
  `Interrupted`, `Failed` or `Paused` becomes the run's state. A round's two reviewers may hold an
  ending each — one `Failed` and the other `Interrupted`, say — and the earlier one's state stands.
- **`Finished`** when every step is done, **`Queued`** when the first step still waits, and
  **`Idle`** otherwise.

Until 2026-10-29 a single step of a run could hold such an ending, because the steps after it stayed
`Waiting`; a round of two reviewers is the one exception, and this rule replaces that assumption.

## 2. The table

A step starts only when every step before it is done (`Succeeded` or `FixRequested`). The table
sees one step, so the store checks this itself: `Start`, `Retry` and the answers are refused
while any step before is not done (added 2026-09-27, #190).

**The second Review step of a round is the one exception** *(2026-10-29, #417, ADR-013 §5)*: it
starts while the first Review directly before it is `Running`, because the two run side by side.
Every other step still waits for every step before it, and no other pair of steps starts together.

| From | Event | To | When |
| --- | --- | --- | --- |
| Waiting | `Start` | Running | a tool's or an agent's step begins |
| Waiting | `Answer` | Succeeded | a person answers a gate |
| Waiting | `ContinueWithFeedback`, `ContinueWithoutResolution` | Succeeded | a person answers a decision |
| Waiting | `Pause` | Paused | a person chooses Pause run at a decision *(2026-10-06, #305)* |
| Waiting | `Cancel` | Cancelled | a person cancels at a gate or between two steps. The server takes it at a decision too; an open card's page offers none there, so a person pauses first (D3, D8) *(2026-10-06, #305)* |
| Waiting | `Fail` | Failed | building the brief went wrong, before the step began |
| Waiting | `Interrupt` | Interrupted | the tool had stopped by the time the run reached this step, before it began (§4, C3) |
| Running | `Finish` | Succeeded | the step did its job |
| Running | `RequestFix` | FixRequested | a Check said FAIL or BLOCKED |
| Running | `Fail` | Failed | the step went wrong |
| Running | `Interrupt` | Interrupted | the tool stopped while the step worked, or the silence watch stopped it *(2026-10-02, #94)* |
| Running | `RunOutOfAllowance` | Interrupted | the allowance ran out while an agent's step worked *(2026-10-02, #197)* |
| Running, not the Land step | `Cancel` | Cancelled | a person cancels while the step works |
| Paused | `Resume` | Waiting | a person resumes a paused run, with the three choices back *(2026-10-06, #305)* |
| Paused | `Cancel` | Cancelled | a person cancels a paused run *(2026-10-06, #305)* |
| Failed, Interrupted, Cancelled — a tool's or an agent's step, but Land | `Retry` | Running | #74; the attempt goes up by one |
| Failed, Interrupted, Cancelled — a Land step | `Retry` | Waiting | #74; the trial merge is tried again while it waits, whether or not it started *(2026-10-04, #167; #270)* |
| Failed, Interrupted, Cancelled — a person's step | `Retry` | Waiting | #74; the attempt goes up by one |

Everything else is refused. *(The `Waiting | Allow, Drop | Succeeded` row was removed 2026-10-23,
#591: each held file's answer travels beside the decision's own choice.)*

- **`Retry` and `Resume` are the only moves backwards.** `Succeeded` and `FixRequested` are final.
  `Retry` brings back an ended run; `Resume` leaves `Paused`. Each means one thing *(2026-10-06,
  #305)*.
- **A person's step never runs.** It waits until it is answered, so retrying one puts it back to
  `Waiting`, marked reached, where it can be answered again. No move leaves `Running` on one.
- **A Land step retries to `Waiting`, whether or not it started.** Its trial merge is run by the
  coordinator while it waits, and a Resolve can only be added in front of a waiting Land, so a
  retry must not put Land back to `Running` (2026-10-04, #167; #270). A Land that had started runs
  the trial again, so a base that moved on is caught before it publishes.
- **Pause and Resume move only a decision.** `Pause` and `Resume` are refused on any step that is
  not a Decide step the tool inserted, so a workflow's approve step cannot rest a run *(2026-10-06,
  #305)*.
  *(ADR-013 §8: also the Decide steps of the pauses outside a loop, built by #433 and #443; every
  Approve step the tool inserted, not one from the workflow, is a decision
  (`LoopRules.IsDecision`).)*
- **Every decision takes the same answers** *(2026-10-13; changed 2026-10-23, #591; changed
  2026-10-24, #628)*. Every decision takes `ContinueWithFeedback`, `ContinueWithoutResolution` and
  `Pause`, with each held file's own Allow or Drop travelling beside the choice rather than as an
  event. An outside-written card's Allow or Drop travels beside the choice the same way.
- **Only a person's step is answered, and only a Check asks for a fix.** `Answer`,
  `ContinueWithFeedback`, `ContinueWithoutResolution` and `Pause` move only a person's step, `Start`
  and `Interrupt` never do, and `RequestFix` moves only a Check. The "When" column says so; the
  table refuses the rest (added 2026-09-27, #190). **Only an agent's step runs out of allowance**
  (2026-10-02, #197): the tool's and the person's steps do not spend it.
- **The Land step cannot be cancelled once it has started.** Publishing half of the work is worse
  than finishing it (#186). It can still be interrupted: a machine can switch off mid-publish.
  "The Land step" means that one step, not the Delivery stage; a Resolve or Check a loop inserts
  there is an ordinary step.
- **When one of a round's two reviewers does not succeed, the other runs to its end**
  *(2026-10-29, #417, ADR-013 §5)*. Both are recorded together, in one write, and the run's state
  is the first of their endings in list order. A Check, an Edit, a Fix and a Resolve never run
  beside another step; only the two Review steps of one round do.
- **The tool stopping never moves a person's step.** Nothing was lost. A person's step the run had
  reached stays `Waiting` and can be answered after the restart. One the run was about to reach
  while it built the brief a pass begins with is marked reached (§4, C3), which records a time and moves no state —
  exactly what walking to it would have done (ADR-003, the restart rule). A person's step can still
  end `Failed` before it is reached, when building the brief goes wrong (§4, B2).
- **The caller names the event.** The store reads the step's state and checks the pair. The event
  cannot be worked out from the states before and after: `Waiting → Succeeded` is an `Answer`, a
  `ContinueWithFeedback` or a `ContinueWithoutResolution`.

## 3. Where each step starts

- **Every attempt of a tool's or an agent's step records its starting point:** the commit the
  working copy stood at when the step moved to `Running`, by `Start` or by `Retry`. The step holds
  its current attempt's as `startCommit`; the move that started each attempt holds that attempt's.
- **Some steps have none, and need none.**
  - Prepare: there is no working copy yet.
  - A person's step: it never runs, and nothing changes until its answer is sealed.
  - A step that ended while still `Waiting`: it changed nothing.
- **Every move that ends a step records the commit that attempt ended on**, when it made one. So the
  moves say where the branch stood at every start and every ending. Land makes no commit of its
  own: its `Finish` records the commit the working copy stood at once it had published, usually the
  last step's.
- **The starting point is where a retry goes back to.** #74's first text found it by taking the
  commit of the step before, and refused a retry when that step had recorded none — a commit that
  could not be written, for instance. The recorded point is exact, including after a person's
  answer and after a step a loop inserted.
- **A reviewer of a two-reviewer round goes back to the round's last commit instead**
  *(2026-10-29, #417, ADR-013 §5)*. Neither reviewer edits code, so that commit holds the code both
  reviewed: the later reviewer's recorded commit, or the earlier reviewer's when the later recorded
  none, or the commit both started from when neither recorded one. The partner's words are put back
  before the go-back, and the retry runs only the reviewers that ended without succeeding.
- **Going back moves the files, never the record or the branch.** The moves are only appended to.
  The branch only grows: what the ended attempt left is committed first, then a commit whose files
  equal the starting point (ADR-003 rule 3, #74). Nothing is reset and nothing is force-pushed.

## 4. Every way a step ends

Each row was first traced to `main` at `0c4f40a`; a row added or changed since says so with its date
and card. "Today" is what the code wrote before #190; the moves
are what it writes after. **2026-09-27:** #190 built the moves, so they are what the code writes
now, and "Today" is kept as the history of what they replaced. There are 27 endings with a move *(23 until #251 added B8; 24 until #608 added B9; 25 until #417 added C6 and D9)*
(A4, B7 and D4 no longer reached), one
stop found and ended at the next start (C4, closed by #194), and two cancels that are refused.

### A. The step's work went wrong

- The run's draft pull request is closed, except at Land, and its description is rebuilt after the
  close so it says `failed`. When the run held no draft and the ending wrote a commit, the draft is
  opened first and then closed.
- The project board is told the run failed, **if** the owner has mapped that moment to a column.
  It is unmapped by default.
- The steps after it stay `Waiting`, except a round's other reviewer: when one of a round's two
  reviewers fails, its partner is not left `Waiting` but runs to its end, both are recorded together
  in the round's one write, and the run is `Failed` at the first of them that did not succeed, in
  list order. A flag the partner raised waits in its words file, and a Retry runs again only the
  reviewers that did not succeed, from the round's last commit, with the partner's words put back
  *(2026-10-29, #417, ADR-013 §5)*.
- A1–A4 commit what the agent left with `Outcome: failed`, and push it. A5 has no agent and makes
  no step commit.

| # | What happened | Moves | The sentence on the board |
| --- | --- | --- | --- |
| A1 | The agent reported failure, or exited with an error | Waiting `Start` Running `Fail` Failed | "The *step* step failed: …" |
| A2 | The agent ran past its time limit and was killed | Waiting `Start` Running `Fail` Failed | "The agent was stopped after *n* minutes without finishing." |
| A3 | The agent finished, but its result does not count: a Plan with no plan, an Edit that changed nothing, a Fix that said nothing *(2026-10-16, #477: a Fix after a Check may change nothing too, as a Fix after a Review may, when it says why; before, it failed as an Edit that changed nothing)*, a Check with no PASS, FAIL or BLOCKED *(**Changed 2026-10-20, #420:** a Check fails here when it finished without pressing `submit_check`, with "the check finished without pressing its answer"; the reply is no longer read, and failures it pressed are not recorded)*, a Review with no verdict *(2026-10-02, #217: the verdict may stand on a line of its own anywhere before the findings and outside a code block, not only on the first line; **Changed 2026-10-19, #251:** a Review fails here when its reviewer finished without pressing `submit_verdict`; the reply is no longer read for a verdict, so #217's note describes a reader that is gone.)* *(**Changed 2026-10-23, #616:** a Check or a Review that finished successfully without its answer is asked once more, in the same session, for up to 10 minutes, and fails here only if that ask also ends without the press or does not finish; the step's outcome is the ask's, and its sentence adds "The answer came on a second ask." when the ask supplied the answer. A crash, a cancel, a timeout, an allowance stop and a missing session id are not asked, and a Plan, an Edit or a Fix never is; ADR-010, addendum of that date.)*, a Resolve that left a conflict marker *(2026-10-04, #167)*, a Review or Check whose words could not be written to its file or sealed by a commit *(2026-10-08, #196; before, it succeeded with a note, and the Fix after it failed as B7)*, a Resolve whose commit could not be written *(2026-10-24, #638; before, it succeeded and left its merge open for the next step's commit)* | Waiting `Start` Running `Fail` Failed | "The *step* step failed: " and the reason, such as "the agent finished but changed no files", or "the reviewer finished without giving a verdict". For lost words, the step's own sentence followed by "Its words could not be sealed by a commit, so no later step could read them." (or "…written to its file…"). For a Resolve whose commit was lost, "The resolve step failed: its commit could not be written, so its merge was closed and the resolution was not kept. Retry it to resolve again."; for a clean merge, "The base branch *base* merged without a conflict this time, but the merge could not be committed, so it was closed. Retry it to merge again." |
| A4 | A Check said FAIL, and its loop has no rounds left — **no longer reached since #195 (2026-10-02):** the run stops at a decision (E3) rather than failing | Waiting `Start` Running `Fail` Failed | "The check step failed: " and the Check's first line *(Changed 2026-10-20, #420: the first failure it pressed, or "it named no failure")* |
| A5 | Publishing was refused or went wrong: the push, or the pull request | Waiting `Start` Running `Fail` Failed | "The work could not be published: …", or landing's own sentence. The draft is left open |
| A6 | The trial merge's fetch failed, so Land was never started *(2026-10-04, #167)* | Waiting `Fail` Failed | "Whether this branch conflicts with *base* could not be checked, so nothing was published. …" A retry returns Land to `Waiting` and tries the trial again, whether or not it started *(2026-10-10, #270)* |

### B. The step could not be done at all

The same draft and board consequences as A, except B5, which now has C's consequences (2026-10-02,
#197): the board is not told, and the draft is left open with its description rebuilt as
`interrupted`. Only B3 and B5 commit anything: the agent was started, or reached, and what it left
is committed with `Outcome: failed` — or, for B5, `Outcome: interrupted`. A B3 that opened no draft
opens one first, because its ending pushed a commit.

| # | What happened | Moves | The sentence on the board |
| --- | --- | --- | --- |
| B1 | The working copy could not be made | Running `Fail` Failed — Prepare is already running when a run is created with room to start; a queued run's Prepare is started from Waiting when its turn comes *(2026-10-03, #200)* | git's own explanation, or "Preparing the working copy failed: …" |
| B2 | Building the brief, when a pass begins, threw something unexpected | Waiting `Fail` Failed — charged to the step the run was about to take, which may be a person's step | "The card could not be read: …" |
| B3 | The agent program could not be started | Waiting `Start` Running `Fail` Failed | "The agent could not be started: …" |
| B4 | The list has a kind of step this tool cannot run yet | Waiting `Start` Running `Fail` Failed | "This tool cannot run a step of kind *kind* yet." |
| B5 | The account's usage allowance ran out | Waiting `Start` Running `RunOutOfAllowance` Interrupted *(2026-10-02, #197)* | "Interrupted because the account's allowance ran out. Nothing is wrong with the work; retry the run once the allowance resets." |
| B6 | Anything else the tool did not expect while running the step, or no working copy to run in | Waiting `Start` Running `Fail` Failed | "The *step* step could not be run: …", or "There is no working copy to run in." |
| B7 | A Fix had nothing to answer: the Review or Check before it left no words — **no longer reached since #196 (2026-10-08):** the Review or Check that loses its words fails as A3. The guard stays in the code | Waiting `Start` Running `Fail` Failed | "The review this step answers left no words, so there was nothing to fix. This step did not run." (or "check") |
| B8 | A Review's verdict button could not be offered: the step runner has no button server, or the engine's address is not known yet *(2026-10-19, #251)* | Waiting `Start` Running `Fail` Failed | "The review's verdict button could not be offered, so the review did not run." |
| B9 | A card written by someone outside the repository, and its exact text is not allowed *(2026-10-23, #608; changed 2026-10-24, #628)* | A Drop for the version the run holds: Waiting `Fail` Failed (Running `Fail` Failed on a retry) — charged to the step the run was about to take; no agent starts, and the conflict judge is not asked. A retry that cannot have a pause put before it stops the same way. | "The person chose not to run a card written by someone outside the repository.", or "This card was written by someone outside the repository, and you have not allowed it as it reads now. Run the card again to be asked." |

- **B2 is not a GitHub error.** When GitHub cannot be reached or answers with something unreadable,
  the card reader logs it and the run carries on with the card's title alone. Nothing retries the
  read. B2 is left for what nobody expected — until #190, mostly the tool shutting down (C3).
- **B5 contradicts its own code.** The agent's outcome says running out of allowance "must not be
  reported as the card failing", yet it reaches the board by the same failure report as A. Not
  decided here. **Decided 2026-10-02 (#197): it ends `Interrupted`.**

### C. The tool stopped, or the agent went silent

The board is **not** told: moving a card because a machine switched off is worse than leaving it.
The draft pull request is left open, and its description is rebuilt as `interrupted` at the next
start of the tool. Nothing is committed: what an agent had done stays in the working copy, for #74
to commit before it goes back.

| # | What happened | Moves | Today |
| --- | --- | --- | --- |
| C1 | The tool shut down normally while a step worked: Prepare, an agent's step, or Land | Running `Interrupt` Interrupted, as it shuts down | `Failed`, "The application stopped before the step finished." (or "…before the copy finished.", "…before the work could be published.") |
| C2 | The tool crashed, or the machine went off, while a step worked | Running `Interrupt` Interrupted, found at the next start | `Failed`, "The tool was stopped before this step finished." |
| C3 | The tool stopped while building the brief a pass begins with: after Prepare, or after an answer. **Added 2026-09-27 (#190):** or at any time after the step before ended, once the run reaches the next step — while its starting point is read, or while the pull request was updated or a loop decided | a tool's or an agent's step goes Waiting `Interrupt` Interrupted, "The tool stopped before this step began."; a person's step is marked reached, and no state moves | recorded as B2: `Failed`, "The card could not be read: " followed by the shutdown's own message, and logged as an error |
| C4 | The tool stopped in the gap after one step's ending was written and before the next step began, and the process ended before the run reached the next step: a crash, the machine going off, or a shutdown that exited first | **found at the next start** *(2026-10-08, #194)*: a tool's or an agent's next step goes Waiting `Interrupt` Interrupted, "The tool stopped before this step began."; a person's next step is marked reached, and no state moves | before #194: the run was stuck — it read as waiting, but nothing was running, no person's step could be answered, and only Cancel was offered, then Discard once it was cancelled. Since #194 the run reads `Interrupted` and a person Retries it |
| C5 | The agent sent no event for the stop length, in time the machine was awake *(2026-10-02, #94)* | Running `Interrupt` Interrupted | "No word from the agent for 60 minutes, so this step was stopped." |
| C6 | The tool stopped while a round's two reviewers ran *(2026-10-29, #417)* | Both steps `Running` `Interrupt` Interrupted, in the round's one write. A reviewer that had ended but was not yet recorded is interrupted too; what it said is lost, because nothing was committed for either while both ran | "The application stopped before the step finished." on both. The partner runs to its end only for a failure, a silence or an allowance stop, not for the tool stopping |

- C1 and C2 keep their sentences.
- C3 is safe to end at once. The run reaches a step only after every loop has added its steps —
  the brief is built once per pass, after Prepare and after each answer once the pause's answer has
  been resolved, and a loop decides before the walk moves on — so the step it is charged to is the
  one the run would really have taken next. The work after an answer always begins, even when the
  tool has already stopped, so a pause's answer is resolved first (2026-09-27, #190).
- **C4 is closed by #194 (2026-10-08).** Its window was not small: after a step ended, the tool
  updated the pull request on GitHub before a loop added its next steps, so the step after the gap
  might not have been the one the loop decided on, and ending the run then could have published a
  change whose Check said FAIL or skipped a pause a person was owed. #194 writes a loop's added
  steps in the same move as the ending that decides them ("one decision, one write"), so the list
  after the gap is whole, and then extends the startup visit to a run stopped between two steps. The
  run is ended like C3, not started by itself: an agent's step never spends money unattended.

### D. A person ended it

The card is not moved (#186). The draft pull request is closed, and its description is rebuilt
after the close so it says `cancelled`. A cancel whose ending wrote a commit opens a draft first
when the run held none.

| # | What happened | Moves | The sentence on the board |
| --- | --- | --- | --- |
| D1 | Cancel while an agent's step works | Running `Cancel` Cancelled | "Cancelled by a person before this step finished." The agent is ended first; what it left is committed with `Outcome: cancelled` and pushed |
| D2 | Cancel between two steps | Waiting `Cancel` Cancelled, charged to the step the run was about to take | "Cancelled by a person before this step started." |
| D3 | Cancel at a gate, a decision included | Waiting `Cancel` Cancelled | "Cancelled by a person before this step finished." — reaching the gate recorded a time |
| D4 | Stop at a pause — **no longer reached since #305 (2026-10-06):** the pause now offers Pause run, and Cancel is a separate action on the paused run (D8) | Waiting `Cancel` Cancelled | the same as D3: Stop was a cancel, not an answer |
| D5 | Cancel while Land publishes | refused; no move | "This run has started publishing its work, which is short, so it is left to finish: publishing half of the work would be worse." |
| D6 | Cancel arriving just after the run ended by itself | refused; no move | "This run ended by itself before it could be cancelled." |
| D7 | Cancel while the run waits to start *(2026-10-02, #200)* | Waiting `Cancel` Cancelled, on Prepare | "Cancelled by a person before this step started." |
| D8 | Cancel a paused run *(2026-10-06, #305)* | Paused `Cancel` Cancelled | "Cancelled by a person before this step finished." — reaching the decision recorded a time, so the sentence is D3's. The draft pull request is closed, and its description is rebuilt as `cancelled` |
| D9 | Cancel while a round's two reviewers run *(2026-10-29, #417)* | Both `Running` `Cancel` Cancelled, in the round's one write, with one cancel commit for what they left | "Cancelled by a person before this step finished." on both. After a Retry that runs only one reviewer, a Cancel cancels only that one |

- Prepare cannot be cancelled mid-copy: it works on the tool's own stop signal, so a cancel waits
  for the copy and lands on the next step, as D2.

### A move refused on a run still going

Not an ending of its own, and never expected: the tool asks only for moves the table allows, so a
refusal on a run that has not ended is a bug. **Added 2026-09-27 (#190).** Nothing is moved or
recorded, the refusal is logged as an error, and the run's transcript is closed, since nothing in
this process will move the run again. Where it leaves the run depends on the step:

- a refused `Finish`, `Fail` or `RequestFix` leaves the step `Running`, which the next start
  interrupts as C2;
- a refused `Start` leaves the step `Waiting` and unreached, which the next start ends as C4;

A refusal on a run that has already ended is expected: the move lost a race to a cancel, a failure
or an interrupt, and is logged quietly.

### Not an ending, for contrast

| # | What happened | Moves |
| --- | --- | --- |
| E1 | A Check said FAIL, and its loop has rounds left *(Changed 2026-10-20, #420: "said" means pressed `submit_check` with FAIL; each failure is pressed apart as a Must fix finding, and a FAIL that names none is one unnamed failure)* | Running `RequestFix` FixRequested; a Fix and a new Check are added directly after it |
| E2 | A Review asked for fixes | Running `Finish` Succeeded; the review loop adds a Fix and a new Review after it |
| E3 | A Check said FAIL, and its loop has no rounds left since its last decision *(2026-10-02, #195; Changed 2026-10-20, #420: "said" means pressed)* | Running `RequestFix` FixRequested; a decision is added directly after it |
| E4 | A Check said BLOCKED: something outside the change stopped the build or the tests *(2026-10-02, #173; Changed 2026-10-20, #420: "said" means pressed `submit_check` with BLOCKED, with what stopped it in `because`)* | Running `RequestFix` FixRequested; a decision is added directly after it, with no Fix |
| E5 | The tool stopped while a run waited to start *(2026-10-02, #200)* | none: no step is running, so nothing is interrupted. The run still waits after the restart, or starts at once if a place is free and the queue is not held *(2026-10-17, #505)* |
| E6 | The base branch conflicts when the walk reaches Land, with Resolves left *(2026-10-04, #167)* | none: Land is not started. A Resolve is added directly before Land, and the walk carries on from it |
| E7 | The base branch still conflicts when the walk reaches Land, with no Resolves left since the last decision *(2026-10-04, #167)* | none: Land is not started. A decision is added directly before Land |
| E8 | The tool stopped while a run was `Paused` *(2026-10-06, #305)* | none: no step is running, so nothing is interrupted. The run stays `Paused`, keeps its place under the run limit — after the restart too — and waits for a person's Resume or Cancel *(2026-10-17, #505)* |

## 5. Recovery: what brings a run back, what it leaves behind, what it costs

### The mechanisms

Every ending waits for a person today. What a person can do, and what each leaves on record:

| Mechanism | Built | What it does | Its record, and where | What it costs |
| --- | --- | --- | --- | --- |
| **Retry** | **#74, built 2026-10-02; renamed from Resume 2026-10-06, #305; a round's reviewers since 2026-10-29, #417** | The same run carries on: the ended step goes back to its starting point (§3) and runs again as its next attempt. In a round of two reviewers, every reviewer that did not succeed runs again, from the round's last commit, and the one that succeeded is left alone | **Database:** one `Retry` move for one step, or one write carrying the moves of every reviewer retried, and each attempt one higher. **GitHub:** if the ended attempt left anything uncommitted, a "left behind" commit of it, carrying that attempt's own `Attempt` and `Cause`; then a commit restoring the starting point's files, with the new `Attempt` and `Cause: person`; a push after each. The run's draft pull request is reopened (one already open is left as it is), its description is rebuilt so it says the run is under way again, a run that never had one gets one as a fresh run does once a step before has pushed, and the board is told the run started | Storage is small: one row and at most two commits; the "left behind" commit may add files. **The real cost is the re-run:** the retried step and the steps after it, which never ran, spend their time and the account's allowance |
| **Pause run** | **#305, built 2026-10-06** | At a decision, the loop stops and the run rests: nothing is sealed and nothing is cancelled. The decision moves `Waiting` → `Paused`, its draft pull request stays open, and its working copy is kept | **Database:** one `Pause` move, and the decision's state `Paused`. No working copy is released and nothing is cancelled. **GitHub:** nothing | A paused run keeps its place under the run limit *(2026-10-17, #505)*, but it is still live: it blocks a new run on its item and Discard refuses it until it is cancelled. The run waits for a person's Resume |
| **Resume** | **#305, built 2026-10-06** | A paused run's decision goes back to waiting, with its three choices again | **Database:** one `Resume` move, and the decision's state back to `Waiting`. No pass starts: the run kept its place while paused and keeps it *(2026-10-17, #505)*. **GitHub:** nothing | Nothing is spent: the run waits for a person's answer again |
| **Run again** | yes | A new run of the card, from `main` | **Database:** a new run row with its own moves. **Disk:** a new working copy, checked out from the shared clone of the repository. **GitHub:** a new branch. The old run stays until discarded | The new working copy's checked-out files, a branch on GitHub, and every step run again from the start |
| **Discard** | **#89, built 2026-10-05** | Forgets the run, but only once it has come to rest, and undoes what it published | **Database:** the row and its moves are deleted, and the working copy is removed. **GitHub:** an open pull request is closed unmerged and its branch is deleted; a merged pull request, its branch and its card are left alone; a run with no pull request still has its branch deleted. One comment is left on the card's issue saying a run was discarded and how it ended, when the pull request was closed or the run had none, and not for a merge or a local-only discard. The card is moved back to the column recorded at start, the earliest run's when the card was run again, unless another run of the card is still under way. A run still working, waiting at a person's step, or unwinding from a failure is refused until it is cancelled or has rested, and a discard cut short by the tool stopping keeps the run for after the restart (ADR-003, addendum of 2026-09-15). A pull request whose state cannot be read, or whose close GitHub refuses, also keeps the run, so a second Discard does the whole job; one GitHub says no longer exists counts as closed *(2026-10-18, #513)* | Frees the working copy's disk |
| **Let go of a run whose pull request ended outside the tool** | **#90, built 2026-12-08** | At startup and then at most every five minutes (asked on the board's 30-second poll), a run that has ended and whose pull request is merged is forgotten as the merge button forgets it, and a finished run whose pull request is closed is discarded as Discard does it; a failed, interrupted or cancelled run with a closed pull request is kept | **Database:** the same as Discard's. **GitHub:** the same as Discard's, with no line on the card for a merge, and one line when the pull request was closed | One GraphQL request per repository that has an ended run holding a pull request (at most 50 pull requests each), at most once every five minutes, while a board is open, and one pass at startup; a merged run's cost figures go with its row; frees the working copy's disk |
| **Release an ended run's working copy** | **#91, built 2026-12-08** | At startup, a failed, cancelled or interrupted run, or a finished run that holds no pull request number (one that finished with nothing to publish), that ended at least the set number of days ago has its working copy and local branch released, after its leftovers are committed and pushed and only if GitHub holds the same tip | **Database:** the row stays with its `Directory` cleared. **GitHub:** the branch and any pull request stay, and a commit "Left behind by …" is pushed when the run left work | Retry is gone for that run, Run again remains, and about 250 MB is freed |
| **Retry without a person** | no | The tool retries an ending on its own, up to a ceiling | **Must say who retried.** The branch already reserves `Cause: retry`. `StepMoves` has no column saying who made a move; the card that builds this adds one. That is a version change under `RUN_STORE_DESIGN.md` §5's rules, though not a fresh start | The same as Retry, up to ADR-003's borrowed ceiling of three, spent while nobody watches. Unattended allowance is the cost to cap |

### What #74 does, rewritten against #190

#74's text was written before this design. It was rewritten, and built on 2026-10-02 (#222), to:

- retry a step that is `Interrupted`, as well as `Failed` and `Cancelled`;
- go back to the retried step's own `startCommit`, not the commit of the step before;
- retry a step that ended while still `Waiting` (B2, C3, D2–D4) without restoring anything: it
  changed nothing, so it has no starting point and needs none;
- refuse a step that started but has no `startCommit` (its read failed, #190 item 6), with a sentence;
- refuse a run whose folder holds no `.git`, with "This run's working copy is gone, so run the card
  again.", before any git runs: a clean-up or a hand deletion can leave a folder behind, such as a
  build's `bin` Windows held open *(2026-10-19, #538; before, Retry ran `git status` there and
  failed as "What the run left could not be committed")*. Where the working copies live, and the
  lock that keeps another copy of the tool from sweeping them, is `RUN_STORE_DESIGN.md` §18;
- return a person's step to `Waiting`, not `Running`, with the question it was asking when it was
  cancelled put back as its sentence *(2026-10-06, #305)*, and a Land step to `Waiting` too
  *(2026-10-04, #167; 2026-10-10, #270)*;
- clear a tool's or an agent's step's start time when the retry returns it to `Waiting`, so it still
  reads as never started however often it is retried *(2026-10-04, #167)*;
- take `Attempt` from #190 rather than adding it;
- restore a working copy without leaving a merge open *(2026-10-04, #167)*: `StepCommits.RestoreAsync`
  runs `git merge --quit` after it resets the files, so a retried Resolve merges the base again from
  its starting point rather than carrying the ended attempt's half-merge into the next commit;
- in a round of two reviewers, retry only the reviewers that did not succeed, from the round's last
  commit, with the partner's words put back first *(2026-10-29, #417, ADR-013 §5)*.

### Every ending, and whether it can recover

"Can recover" means a mechanism above brings the run back once its cause has passed. **"Needs a
design session"** means no mechanism does: repeating the same step would end the same way, or the
remedy is outside anything the tool can do.

| # | Recovery | Status | Could it happen without a person later? |
| --- | --- | --- | --- |
| A1, A2, A3 | Retry, when the cause was passing: a crashed, timed-out or wordless agent often succeeds on a second try. A wrong card needs editing, then Run again *(2026-10-23, #616: a Check or Review that only forgot its press is asked once more inside the step, before it fails as A3)* | can recover | perhaps: a retry, capped at the ceiling |
| A4 | Not an ending since #195: the run stops at a decision (E3), and the person continues with feedback, continues without resolution or pauses the run | **settled by #195** (§6) | no |
| A5 | Retry, when the cause was the network or GitHub. A merge conflict is caught before Land by #167's trial (E6/E7) | can recover | perhaps |
| A6 | Retry, when the cause was the network. The Land returns to `Waiting` and the trial runs again rather than publishing unchecked, whether or not it started *(2026-10-04, #167; 2026-10-10, #270)* | can recover | perhaps |
| B1 | Run again: there is no working copy to retry | can recover | perhaps: a new run after a wait |
| B2 | Retry, reading the sentence first | can recover | no: the cause was unexpected |
| B3 | The person fixes the agent's setup outside the tool, then retries | can recover | no: the setup is wrong |
| B4 | Not reached today: the only list is the built-in one, and every kind in it runs. Once #77 lets a person write lists, Run again with a corrected list | can recover, once reachable | no |
| B5 | Retry once the allowance resets; while the queue is held, no other run starts until a person releases it | can recover *(2026-10-02, #197; #200 adds that the queue is held)* | yes: a retry once the window resets |
| B6 | Retry, when the cause was passing | can recover | no |
| B7 | Not reached since #196. A3's Retry re-runs the Review or Check that lost its words | no longer reached *(2026-10-08, #196)* | no |
| B8 | Retry: the address is known once the engine's web server has started *(2026-10-19, #251)* | can recover | perhaps: a retry |
| B9 | Run again on a card written by an outside writer: asked again *(2026-10-24, #628)*; a retry of a Dropped card stops the same way, a retry after an edit says to run the card again | recovers by running the card again | no: the person decides, and a new run asks again |
| C1, C2 on Prepare | Run again: the working copy is recorded only when Prepare succeeds, so there is none to retry | can recover | perhaps: a new run at the next start |
| C1, C2 on any other step; C3 on a tool's or an agent's step | Retry | can recover | **the first candidate:** nothing was wrong with the work, so retrying at the next start is always right |
| C3 on a person's step | Not an ending: the step is marked reached, and the person answers it | — | — |
| C4 | Retry, once the startup visit has ended the run as C3 | **built 2026-10-08, #194** (§4) | the same as C3 |
| C5 *(2026-10-02, #94)* | Retry | can recover | no: a step that went silent once may again |
| C6 *(2026-10-29, #417)* | Retry: both reviewers run again from the round's last commit, because neither had committed | can recover | the same as C3 |
| One reviewer fails, is interrupted or runs out of allowance *(2026-10-29, #417)* | Retry runs the reviewers that did not succeed, and leaves the one that did; the round is judged once both have succeeded | can recover | perhaps: a retry, capped at the ceiling |
| A refused move on a run still going | As C2 or C4, whichever it left (§4) | a bug to fix, not an ending to recover | as C2 or C4 |
| D1–D4, D8 | Retry, or leave it | can recover | **never:** a person decided |
| D7 *(2026-10-02, #200)* | Run again: a run that never started has no working copy to retry | can recover | **never:** a person decided |

**An edge at Land.** Land records the pull request's number in the move that ends it, once landing
returns; since 2026-09-27 (#190) a stop after that is recorded too, pull request and all. A run with
no draft, stopped while landing still worked but after GitHub had created its pull request (C1 or
C2 at Land), leaves a pull request the row does not know about. *(2026-10-08, #194:)* opening a pull
request is "find or open", so a retry adopts it rather than opening a second one. *(2026-10-11,
#270:)* a cancel with no number looks for it by the run's branch and closes it. Discard still goes
by the stored number alone, and deletes the branch.

## 6. Design sessions needed

Each is an ending no mechanism recovers from, or, for B4, one to prevent rather than recover. Each becomes a card, labelled as needing a decision,
when its turn comes. None is in the current milestone's order.

- **A4 — a Check that still fails after its last round (#195).** Retry re-runs the Check against the same
  files, and the loop still counts its rounds as spent, so it fails again. **Decided 2026-10-02: the run stops at a decision (#195).** A Check that
  still fails after its last fix does not fail the run: it stops at a decision, as the review loop
  does at its bound, and the person continues with feedback (another round of fixes, the bound counting from the decision),
  continues without resolution (the failing Check's words go into the pull request description), or pauses the run.
  *(Worded so since #305; the three answers were Continue, Accept and Stop.)*
  `archive/IMPLEMENTATION_ORDER_2026-10-07.md`'s decision 6 of 2026-09-24 assumed #74's resume (now Retry) "continues it"; it does
  not, on its own.
- **B7 — a Fix with nothing to answer (#196).** Retry re-runs the Fix, whose Review or Check still left no
  words. It is reached only when that step's words could not be sealed by a commit, since a Review
  with no words already fails as A3. The question: may a retry go back to an earlier step than the
  one that ended — here, the step whose words are missing? #74 retries only the ended step.
  **Decided 2026-10-02, built by #196 (2026-10-08):** the step that loses its words fails (A3), so
  an ordinary Retry re-runs it. Retry stays one step.
- **B5 — running out of allowance, as the board hears it (#197).** The run recovers by Retry, but it is
  reported as the card failing, which the code's own comment forbids. The question: which moment,
  if any, the board is told, and whether the run should wait for the window instead of ending.
  **Decided 2026-10-02 (#197):** option 1, the step ends `Interrupted` by a `RunOutOfAllowance` move,
  the board is not told, the draft stays open, and a person retries it once the allowance resets.
  Retrying by itself (option 3) is not taken now. Kept here as history (§7).
- **B4, when #77 is designed (tracked there):** whether saving a list with a step of a kind the tool cannot run is
  refused then, so B4 never happens.

## 7. How this file grows

This file is a living catalogue, not a finished list. It grows every time a new way to end is
found — in the code, in a review, or in a real run.

- **A new ending** gets a row in §4, with its moves and the code that makes it, and a row in §5.
- **An ending with no recovery** gets an entry in §6, and a card when its turn comes.
- **A mechanism built** — Retry, an automatic retry, anything new — gets a row in §5's first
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
