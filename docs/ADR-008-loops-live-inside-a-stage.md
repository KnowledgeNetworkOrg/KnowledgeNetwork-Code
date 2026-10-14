# ADR-008 — Stages are a line, and a loop lives only inside a stage

Decided 2026-09-24 by the owner, in the conversation that also revised
`IMPLEMENTATION_ORDER.md`. Status: **accepted; the cards are named at the bottom.**

> **Its loop rules are replaced by `ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md`
> (2026-10-13): §3, §4, §6's "Who reviews", §7 and the addendum of 2026-10-12.** Read ADR-013 for
> which loops there are, what ends them, when they pause and who reviews. This record still holds
> where a loop may live and how the tool adds its steps (§1, §2, §5). The replaced sections are
> marked, not trimmed.

This record **narrows** three earlier statements, deliberately and in writing:

- `ADR-004-steps-are-an-editable-list.md` §1 and its addendum of 2026-09-16:
  - *no conditions, branches or loops*;
  - *neither the agent nor the tool ever changes the list — that would be a condition in
    disguise.*
- `ADR-004`'s addendum of 2026-09-22:
  - *review rounds are authored as steps, not set as a number*;
  - *the default workflow has three review rounds.*

  `ADR-004` §7, which counted review rounds as Review entries in a row, goes with them.
- `VISION.md`, addendum 2026-09-10: *the human stands at the two ends of a run, never in the
  middle.*

It **keeps** what those statements were protecting:
- the list a person authors is a line with no conditions;
- the board never shows a run going back;
- the agent edits files only;
- a machine never answers a human gate;
- no two agents ever talk to each other while they work.

## The problem

- **Review rounds were a number chosen before the run.**
  - #102 adds a fixed count of Review → Fix pairs. Every pair runs even after a clean review, because the list carries no conditions.
  - The last step to run is a Fix that nobody reviews.
  - The count is a guess made before anyone knows how the review will go.
- **A stuck review has nowhere to go.**
  - The reviewer and the fixer can disagree, the card can be ambiguous, or a fix can change what a test promises.
  - More rounds do not help with any of these, and the only way out today is a failed run.
- **A failed Check ends the run.** It ends there even when the failure is a missed `using` that one more attempt would fix.
- **A merge conflict goes unnoticed until the person presses Merge.**

All four have the same shape: *do this again until it is right, but not forever*. ADR-004 banned loops to keep this tool from becoming a workflow engine, and that ban was aimed at loops a *person* writes into a list. These loops are small, fixed, and the tool's own.

## The decision

### 1. Two tiers

- **Tier 1: the stages are a line.** The stages are Plan, PlanReview, Implementation, Review and Land. ADR-004 holds here unchanged (as amended by its addendum of 2026-09-27):
  - the list is authored;
  - no step has a condition;
  - stages never go backwards;
  - ~~a person may edit only the stages a failed or paused run has not entered.~~ *Withdrawn
    2026-09-27: a person changes no step of a started run; only the tool does, by §3's loops
    (ADR-004, addendum of 2026-09-27).*
- **Tier 2: inside a stage, the tool decides.** Loops exist only here.
  - Every loop is defined in code and listed in §3.
  - The list in §3 grows only by an ADR. It belongs to the fixed layer of ADR-004's addendum of 2026-09-22. *(Milestone 2's changes to it are ADR-013, 2026-10-13.)*
  - A person never authors a loop.

### 2. The tool may add steps inside the stage the run is in

A loop shows as steps added while it runs. When a loop goes round again, the tool inserts its steps directly after the current step, in the current stage. The rules:

- It inserts only the kinds that loop names in §3. *(Since 2026-10-13 the list is ADR-013 §1, and
  the pauses outside a loop are the steps no loop inserts, ADR-013 §8.)*
- It never removes or reorders a step.
- It never touches another stage or any position before the current one. Finished work is addressed by position (ADR-003, ADR-007). *(Narrowed 2026-10-12 by #374: a finished step's commit and file are named by its `Id`, which an insert never changes; the live list still goes by position.)*
- Every inserted step is an ordinary step:
  - it is committed and pushed as it finishes; *(a round's two reviewers once both have ended,
    ADR-013 §5)*
  - a restart or a resume finds it by its position;
  - it copies its agent and model from the step of its kind before it (ADR-006). *(A Review
    step takes the run's pick for its role, journey or second, ADR-013 §4.)*
- Nothing is ever marked Skipped for a loop that ended early, so the board shows only steps that ran or will run.

This narrows the 2026-09-16 sentence. The agent still never changes the list. The tool changes it only as this record lists. **It is not a condition in disguise.** A condition is a branch a person writes, which turns the list's shape into a program. Here the shape of each loop is fixed in code, bounded, and visible as ordinary steps once taken.

### 3. The loops: the whole list

*Replaced 2026-10-13 by ADR-013 §1, §6 and §10. Kept as written.*

*(Changed 2026-10-04 by #257, in place and without a mark: the check-loop row's "Then" said "the run
fails". "As written" is the text after that change. Marked 2026-10-13.)*

| Where | Loop | Ends when | At most | Then |
| --- | --- | --- | --- | --- |
| Review | Review → Fix | a review has no Must fix (PASS or MINOR) | 5 Fix steps, set on the Review step | a pause (§4) |
| wherever the Check sits | a Check that says FAIL → Fix → Check | a Check passes | 3 | a pause (§4) |
| Land | a trial merge that conflicts → Resolve → Check | the merge is clean and the Check passes | 3 | a pause (§4) |

- **A review loop always ends on a Review,** so no Fix goes unreviewed.
- **Check stays after the review loop,** so the build and tests judge the final code. A fix made by the Check loop is therefore not reviewed, and that cost is accepted. The Check loop runs in whatever stage its Check sits in, which in the default workflow is Review.
- **Why a failed Check fails the run rather than pausing.** It is a mechanical problem, three tries is enough to say so, and #74's resume continues the run. *(Withdrawn 2026-10-02, #195: #74's resume does not continue a failed Check on its own (A4), so the run pauses at a Decide instead, as the review loop does at its bound.)*
- **A Check that goes round is recorded as `Retried`,** added by #166. It is not succeeded, since it found a broken change, and not failed, since a failed step fails the run and stops landing. The run moves past it as it does past a succeeded step.
- **The numbers.**
  - Three is the automatic-retry ceiling `LESSONS_FROM_OTHERS.md` took from Orca.
  - Five is the owner's upper bound for reviews. It is a ceiling, not a target.
- **The Land merge is git's.**
  - The tool tries merging the base branch in on the machine, not with GitHub's `mergeable`, which can still read "unknown" when asked.
  - The agent only edits the files that conflict.
  - A clean trial merge is abandoned, so no merge commit is added when none is needed.

### 4. A pause is a person step the tool inserts

*Replaced 2026-10-13 by ADR-013 §4, §6, §7 and §8. Kept as written.*

*(Changed 2026-10-04 by #257, in place and without a mark: it said "Only the review loop and the Land
loop pause", had no check-loop bullet, and Accept's pull request got only "the open findings". "As
written" is the text after that change. Marked 2026-10-13.)*

- **Only the review loop, the check loop and the Land loop pause.** A pause is an Approve-kind step named **Decide**, inserted like any loop step. There is no new kind, just as a Fix is an Edit named Fix.
- **The run waits exactly as at a gate (#145):** the step is waiting, the run is idle, and the project board is unmoved. The window on the run's page (#146) shows why the run paused.
- **The review loop pauses for three reasons:**
  1. **A flag.** The reviewer or the fixer ends its reply with `FLAG: <category>: <one question>`. The categories are a fixed list, decided now, because the list of things that can happen is the expensive thing to extend (`LESSONS_FROM_OTHERS.md`, Orca's migration 8):
     - `conflict`
     - `scope`
     - `ambiguous`
     - `test-contract`
     - `adr`
     - `risky`
     - `unverifiable`
  2. **No progress.** The reviewer marks a Must fix that repeats one from the earlier review as `(again)`. *Since #212, "the earlier review" is any earlier entry of the loop's thread (addendum of 2026-09-30).*
  3. **The upper bound** is reached.
- **The check loop pauses** when its three Fixes are used up since its last pause.
- **The Land loop pauses** when its three attempts are used up.
- **The person gives one of three answers:**
  - **Continue**, with their words. The words reach every later agent step (#153), and the count toward the upper bound starts again.
  - **Accept as it is.** The loop ends and the run moves on. The review's open findings, or the failing Check's own words, go into the pull request's description.
  - **Stop.** This is #54's cancel. *Superseded 2026-10-06, #305 by Pause run, which is not a cancel; Continue and Accept are now Continue with feedback and Continue without resolution (last addendum).*
- **The machine never answers a Decide step,** the same as every human gate.
- **The card is never edited at a pause.** To change what the card asks, stop the run, edit the card, and start a new run. *Since 2026-10-06, #305, "stop the run" is pause it, then cancel it, because a paused run still blocks a new run on its item (last addendum).*
- **A scope observation that does not block** goes into the pull request's description under "Noticed outside this card's scope". The tool files nothing.

### 5. A person may be asked between two steps, never inside one

This narrows VISION's *never in the middle*. A person may now be asked in the middle of a run, but only:
- at a Decide step;
- for one of the reasons in §4; *(or a pause outside a loop, ADR-013 §8)* *(or a step whose
  commit held locked files: ADR-010's addendum on locked files, 2026-10-13)*
- about a finished piece of work, with one question. *(One per reason: per reviewer when both
  reviewers of a round flag, and per reason when several fall between two steps, ADR-013 §5 and §8.)*

**What stays:**
- **No agent asks during its session.** The Assumptions list still carries every guess.
- **No machine answers a question.**
- **No two agents talk while they work.** The reviewer and the fixer are fresh sessions that read files. Nothing waits for another process.

**Why Orca's lesson does not apply here.** Orca's cost was a live mailbox between running processes: answers delivered to dead workers, and questions left open after tasks finished. Here nothing is alive while a run waits:
- the pause is a waiting step in the run's own list;
- the answer is a file sealed by a commit (ADR-007);
- the mechanism is the one Approve already uses (#145).

### 6. Every round is a fresh session

- **Each step starts its own agent process and ends it.** No session is resumed across steps.
- **The memory is the run's files and commits,** not a conversation. A fixer reads the review cold, and a reviewer reads the change cold. That is the independence a review exists for. *Since #212, a Fix or Review the loop inserted is also handed the loop's earlier final replies, still as a file and never a session (addendum of 2026-09-30). Since 2026-10-13 the second
  reviewer is handed the findings with their answers instead (ADR-013 §4).*
- **Who reviews.** *(Replaced 2026-10-13 by ADR-013 §4.)* By default the reviewer is the other agent. When the other agent is not available, it is a fresh session of the same one (ADR-006, #163).

### 7. Review rounds are neither a setting nor a count of steps

*Replaced 2026-10-13 by ADR-013 §1, §3, §4 and §6. Kept as written.*

- **The default workflow becomes Prepare, Plan, Edit, Review, Check, Land.** Its Review step carries the upper bound.
- **The rounds number in Settings (#102) goes.** So does the default of three rounds. *(Reversed
  2026-10-13 by ADR-013's addendum on loop limits: the rounds are a setting again, beside the check
  and Land loops' limits, and a run keeps the numbers it started with.)*
- **A Review step a person places is where a loop starts,** not one round among several placed in a row.

## What it costs, honestly

- **A run's list is no longer fully known at start.**
  - Steps appear as loops go round.
  - Every step is still drawn before it runs, and an old run still shows exactly the steps it had.
  - What weakens is guessing a run's length from its first picture.
- **Every run is reviewed.** With the rounds setting gone, review is always on, and a run costs at least one more agent session than it does today by default.
- **Pauses depend on words a model writes.** A model that forgets to write `FLAG:` or `(again)` does not pause, and only the upper bound catches it. That is acceptable for now, and noted for when the rounds are read. *(The upper bound goes once ADR-013 §6's count and §7's cost ceiling are built; the conflict judge, ADR-014, watches for what they miss.)*
- **Land now touches the base branch** before it publishes.

## Not now

- **Editing the card at a pause.** That is a new run.
- **A loop in Plan or PlanReview, and a Plan step handed a review of its plan.** Whether a card's plan is sound is checked on the card, before the run (#95), which moved to the next milestone.
- **A pause anywhere other than the review loop, the check loop and Land.** *(Since 2026-10-13
  there is no check loop, and ADR-013 §8 lists the pauses outside a loop.)*
  *(Changed 2026-10-04 by #257, in place and without a mark: it said "the review loop and Land".
  Marked 2026-10-13.)*
- **Resuming an agent's session across steps.**
- **A limit on how long a paused run waits.** For now it waits until it is answered or discarded (#151).
- **The tool filing a new card for something noticed outside a card's scope.**

## The cards

- #162: each agent's models, and whether it is available.
- #163: the Run flow chooses the agent, the model and the reviewer.
- #164: the review loop.
- #153: a person's answer reaches the next step. The pause's answer travels on it.
- #165: the loop pauses and asks.
- #166: a failed Check is retried.
- #167: Land catches a merge conflict.

The order they run in is in `IMPLEMENTATION_ORDER.md`. *(Now `archive/IMPLEMENTATION_ORDER_2026-10-07.md`,
"The order". Marked 2026-10-13.)*

## Addendum, 2026-09-25, extended 2026-09-26 — a loop's steps carry their loop (ADR-009)

`ADR-009-step-moves-are-checked-and-recorded.md` adds to §2, §3 and §4. The rest stands.

- **Every step the tool inserts carries the loop that inserted it, and its round.** The loops
  read those, not the steps' kind, stage and name. A Decide step is an Approve step with a loop
  *(or, since 2026-10-13, a pause outside a loop, which has none: ADR-013 §8)*,
  so a person's own Approve step named Decide is not a pause. Built by #193, the loop-marks card
  that follows #190 (ADR-009 §6). *Noted 2026-09-30, to match ADR-009 §6's addendum of
  2026-09-28: every step carries an `Origin`, `Workflow` for a step copied from the workflow, and
  only a step a loop inserted also carries a `Round`. A pause is an Approve step whose origin is
  not `Workflow`. "Loop marks" was the card's first name.*
- **§2's "Nothing is ever marked Skipped" now holds for every step,** because `Skipped` is no
  longer written (#190).
- **§3's `Retried` is renamed `FixRequested`,** and the move to it is `RequestFix` (#190). The step
  is never run again: a Fix and a new Check follow it, so the old word said something that did not
  happen. Its meaning, its amber, and the run moving past it are unchanged.

## Addendum, 2026-09-26 — the fifth stage is renamed Delivery (ADR-009)

"Land" named both the stage and the step that publishes. The step keeps its kind and its name;
the stage takes a new one. The five stages are Plan, PlanReview, Implementation, Review and
**Delivery**. #190 built the rename on 2026-09-27, so every use of "the Land stage" here and
elsewhere reads "the Delivery stage", as the code does. The Land loop, which wraps that step, keeps
its name.

The rename rides #190's fresh start (`ADR-009` §8): a step stores its stage as a word, so changing
the word would leave every stored run unreadable, and the fresh start drops them instead.

## Addendum, 2026-09-30 — a review loop reads as one thread (#212)

*ADR-013 (2026-10-13) restates this addendum's rules and wins where they differ; this stays as the
detail of how they were built.*

§6 stands: every round is a fresh session, and the memory is the run's files. What a round is
handed of those files grows.

- **Before:** a repeat Review was handed one earlier review, the most recent, beside the step
  directly before it. A Fix was handed only the review it answers. A reason a fix gave for leaving
  a finding reached one review and was gone the round after.
- **Now:** a Review or a Fix the review loop inserted is handed the loop's **thread**: every
  earlier Review, Fix and pause of the same loop, oldest first, each labelled with its round. The
  tool assembles it from the steps' sealed files and reads the loop off each step's origin and
  round (the addendum of 2026-09-25, extended 2026-09-26). A Review the workflow wrote ends the walk back, so a second loop
  starts a thread of its own.
- **"Reads the change cold" now means:** a fresh session that reads the change itself, handed the
  loop's earlier conclusions — final replies only, never an earlier session's reasoning — and no
  session carried on. The reviewer still judges the diff; the thread says what was raised and
  answered, not whether it holds now.
- **§4's "No progress" widens with it.** A Review marks `(again)` on a Must fix that repeats a
  finding raised anywhere in the thread, not only in the review just before it. So a finding fixed
  in one round that comes back two rounds later pauses the loop as no progress, which is what it is.
- **A thread with nothing new is not handed.** The loop's first Fix after a pause on the workflow's
  own review would get only the pause: its words, if any, it already carries as the person's answer,
  and that the person continued it knows by running. So it gets no thread and keeps the first
  round's prompt.
- **The thread is history, not orders.** A Fix fixes only what the review it answers lists, and
  numbers its reply by that list. What the person said at a later pause, or in the answer handed
  beside the plan, outweighs what they said at an earlier one.
- **§5's "No two agents talk while they work" stands.** They take turns through files; nothing is
  alive between rounds.
- **The thread has a ceiling.** When it is longer than the prompt allows, its oldest entries are
  left out and the prompt says how many, because each later review restates whatever of an older
  one is still open. A person's words at an older pause can be left out too: nobody restates
  them, but their latest answer is always handed whole, beside the plan. #128 found that more
  context can hurt a reviewer; the ceiling is that finding's guard.

A findings ledger — each finding with an ID and a status across rounds — is #213, built only if
findings still go back and forth with the thread in place.

## Addendum, 2026-10-02 — the check loop pauses at its bound (#195)

*ADR-013 (2026-10-13) restates this addendum's rules and wins where they differ; this stays as the
detail of how they were built.*

§3's check-loop row ends in "the run fails". It now ends in "a pause (§4)".

- **A Check that still fails after its last fix does not fail the run.** It pauses at a Decide
  step, exactly as the review loop does at its bound. This reverses decision 6 of 2026-09-24 in
  `IMPLEMENTATION_ORDER.md` *(now `archive/IMPLEMENTATION_ORDER_2026-10-07.md`; marked 2026-10-13)*.
- **Why.** Resume does not continue a failed Check on its own (A4 of `STEP_MOVES_SPEC.md` §6): it
  re-runs the Check on the same files, which fails again, and the rounds still count as spent. So a
  failed Check was a dead end, and pausing gives the person a way on.
- **Continue** is another round of fixes, the bound counting from the pause: up to three more
  Fixes. A pause at round 3 is followed by a Fix and a Check of round 4; a Check of round 6 that
  still fails pauses again. The person's words reach the next Fix as the nearest gate's answer
  (#153), as context and not a wider remit.
- **Accept** lands the change as it is, and the failing Check's words go into the pull request
  description under "Accepted without a passing check". No new state, event or step kind: the
  paused Check is `FixRequested`, not `Failed` and not `Succeeded`, and the field that records the
  Accept is the review pause's own `AcceptedOpenFindings`.
- **Stop** is the review pause's Stop: the Decide is cancelled and the draft closed, and the board
  is not moved, as every cancel (`STEP_MOVES_SPEC.md` §4, D).
- **§4's "Only the review loop and the Land loop pause" now reads "the review loop, the check loop
  and the Land loop".** One pause mechanism serves all three: the same `PauseAt`, `IsPause`,
  `AnswerAsync` and `ResolveDecide`.
- **`STEP_MOVES_SPEC.md` §1's `FixRequested` and `RequestFix` rows.** A Check that said FAIL, when
  the run moved past it — to a Fix and another Check, or to a Decide pause — is `FixRequested` and
  its move is `RequestFix`. Their old wording, "while rounds were left", no longer holds.
- **`STEP_MOVES_SPEC.md`:** §4's A4 is marked no longer reached and a new E3 records the pause; §5's
  A4 row and §6's A4 entry say the pause settles it.
- **A Check that says BLOCKED (#173, 2026-10-02).** The Check has a third answer, `BLOCKED: <why>`,
  for a failure outside the change: the machine refused to run a built file, a tool or SDK is
  missing, or the network cannot be reached. It pauses at once with no Fix, whatever the round,
  because the agent cannot fix the machine and might "fix" code that was fine. **Continue** there
  runs the Check again alone, keeping the pause's round, so the bound counts from the pause; Accept
  and Stop are #195's, unchanged. The verdict is stored on the step, so a restart can tell a blocked
  pause from a failed one.

## Addendum, 2026-10-04 — the Land loop as built (#167)

*ADR-013 (2026-10-13) restates this addendum's rules and wins where they differ; this stays as the
detail of how they were built.*

§3's Land-loop row described the shape only. This records what stands: the trial merge before
Land, the merge open only inside a Resolve, and how a failing Check after a Resolve is taken.

- **The base branch is tried before Land, on the machine.** `RunCoordinator` runs a trial merge
  (`git merge --no-commit --no-ff origin/<base>`) when the walk reaches Land, and always aborts it,
  so a branch that does not need a merge gets no merge commit. This is unchanged from 2026-09-24:
  the check is git's, not GitHub's `mergeable` field, which can still read "unknown" when asked.
- **A conflict is resolved through an agent step called Resolve.** It is an Edit the Land loop
  inserted, named Resolve, and it is handed the conflicted files alone. The agent edits files
  only; the merge itself is git's.
- **The merge is open only inside a Resolve.** The trial before Land always aborts its merge, and
  the Resolve merges the base again at its own start. A merge left open between steps would be
  swept into the next step's commit, and a resume restores files without closing it. Only *when*
  the merge is made changed from 2026-09-24's "the tool keeps the merge in progress": the agent
  still finds the markers in the files.
- **No commit concludes a merge left open.** A cancel or an interrupted agent closes the Resolve's
  merge before its commit, a resume closes it before the commit of what was left behind, and the
  abort falls back to forgetting the merge when git refuses to undo it. So the merge can never be
  swept into a commit that then carries the base branch as an ancestor.
- **A Land that never started is tried again on resume.** The trial's failed fetch ends the step
  before it began, so a resume returns it to Waiting rather than Running; the walk runs the trial
  and can add a Resolve in front of it. A Land that did start still lands as it stands.
  **Lifted 2026-10-10 by #270:** a Land that did start is tried again on resume too.
- **A Resolve that leaves a conflict marker fails its step,** as an Edit that changed nothing
  fails, and its merge is undone; resume runs the Resolve again from a fresh merge. The
  three-Resolve bound counts conflicts found again at Land, because the base moved again, not
  markers left behind.
- **The Check is inserted when a Resolve succeeds,** not together with it, so a Resolve that failed
  is never followed by a Check of code that did not change.
- **A failing Check after a Resolve is the check loop's** (owner, 2026-10-04, option 1): a Fix and
  a Check, up to three, then the check pause. It does not count toward the Land loop's three, and
  `CheckLoop` is not changed. The 2026-09-24 wording that "the Check still fails" counts toward
  the three is withdrawn. *(Since 2026-10-13 there is no check loop: a failing Check after a Resolve
  is answered by the Land loop's own Fix, ADR-013 §1.)*
- **Three Resolves, then a pause.** A conflict after three Resolves pauses at a Decide directly
  before Land, naming the conflicted files. **Continue** inserts one Resolve of the next round and
  the count starts again; **Accept** lands without the base merged in, and the conflict is resolved
  on GitHub; **Stop** is every other pause's Stop.
- **A failing merge later is said in a sentence.** The merge button catches GitHub's "not
  mergeable" refusal and returns "GitHub cannot merge this pull request because it conflicts with
  `<base>`"; any other refusal is still thrown.
- **Land measures only this run's change.** It measures from `git merge-base HEAD origin/<base>`
  rather than the stored base commit, so a base merged in by a Resolve is not counted as this
  run's. `PullRequestWords`'s `git log` line gains `--first-parent` for the same reason.
- **The pull request says when it landed with a conflict**, under "Landed with a conflict", so a
  reader knows the branch conflicts with the base and the conflict is theirs to resolve.
- **`STEP_MOVES_SPEC.md`:** §4 gains E6 and E7, A3 gains a Resolve that left a marker; §5 says a
  resumed Resolve merges the base again and a restore closes any merge left open.

## Addendum, 2026-10-06 — the loops are decided in one place (#268)

§2 and §3 describe the loops one at a time, and the code decided each of them in several places.
`LoopRules` now decides all three, and `RunCoordinator` asks it. What a person sees does not change;
two sentences above are narrowed and one exception is written down.

- **The three loops are decided by `LoopRules`, from one form each.** A form is plain data fixed in
  code: the name its steps carry, its limit, the loops that may run inside it, and the steps whose
  ending it decides. It is never read from settings, because a form a person could write would be
  a rule a person writes. `LoopRules` only decides: it returns a change, and never touches the
  store, git, GitHub or a log. The coordinator keeps every write. The `CheckLoop` class and the
  `PauseAt` named in the addenda above are gone, and an Accept is no longer recorded in
  `AcceptedOpenFindings` but in `PauseAnswer` (ADR-009, addendum of 2026-10-06). *(Renamed
  2026-10-06 by #305, PR #307: `PauseAnswer` is now `RunStep.Decision`, the addendum of that date
  below. Marked 2026-10-13.)*
- **§2's "never removes or reorders a step" is narrowed.** An answer at a pause drops the waiting
  steps its own loop inserted directly after it, as ADR-009 §1 allows. ADR-004's addendum of
  2026-09-27 allowed this for Accept. #268 also does it for Continue at a review pause that a Fix
  raised: the Review that was waiting behind the pause is dropped, and a Fix and a fresh Review of
  the next round are added. The list is the same as inserting a Fix and renumbering that Review
  gave (#271).
- **A loop may add steps before the step it tests,** not only after a step that ended. The Land loop
  does: when the walk reaches Land, its Resolve goes directly before it (#271).
- **A Land that had started, failed and is resumed lands as it stands,** without a fresh trial
  merge. This is a known exception to "a loop before a step is asked every time that step is about
  to start". It stays until #194 makes Land's outside work safe to repeat (#270, owner, 2026-10-05;
  #271). **Lifted 2026-10-10 by #270:** a resumed Land retries to `Waiting` and runs the trial
  again, exactly as a Land reached for the first time does.

## Addendum, 2026-10-06 — a decision's three choices, and a paused run (#305)

*ADR-013 (2026-10-13) restates this addendum's rules and wins where they differ; this stays as the
detail of how they were built.*

§4's words said something different from what the choices do, and one of them cancelled the run
under a name that sounded like stopping the loop. The step a loop inserts is a **decision** in
code, matching its page name "Decide", so a `Paused` run can be read; "Pause" now names the run
resting.

- **The three choices, by what they do:**
  - **Continue with feedback** — what Continue did: the loop runs another round with the person's
    words.
  - **Continue without resolution** — what Accept did: the loop ends with the problem still open,
    and the pull request says what was left unresolved.
  - **Pause run** — the loop stops and the run rests. **It is not a cancel.** Nothing is cancelled
    and the draft pull request stays open.
- **A paused run is still live and not ended.** It shows Resume and Cancel; Resume puts the
  decision back to waiting with the same three choices, and Cancel cancels it. It holds no slot
  under the run limit, still blocks a new run on its item, and Discard refuses it. It survives a
  restart still paused, and the restart sweep never marks it interrupted.
- **A failed, interrupted or cancelled run** stays on its card with **Retry** and **Discard**:
  Retry is the old bring-back of an ended run, returning to the step that ended it. `Resume` now
  means only leaving `Paused`; `Retry` now means only bringing back an ended one. Where earlier
  text says resume for an ended run, it means Retry.
- **No word on the page means cancel except "cancel".** Every "stop run" pill becomes "cancel run".
- **A decision offers its three choices and no Cancel.** A person who wants to end the run pauses
  it first. A closed card cannot answer, so its popup still offers Cancel there.
- **The pull request's headings follow:** "Continued with open findings" and "Continued without a
  passing check", which #165 and #195 called "Accepted…".
- The code names follow: `IsDecision`, `DecisionName`, `AddsADecision`, `RunStep.Decision`,
  `DecideAnswer.ContinueWithFeedback`/`ContinueWithoutResolution`/`Pause`, `StepEvent.Pause`/
  `Resume`/`Retry`, and `RunCoordinator.RetryAsync` (ADR-009, addendum of 2026-10-06).

## Addendum, 2026-10-08 — one decision, one write (#194)

§2 said a loop adds its steps "directly after the current step, in the current stage", but the write
that ended the step and the write that added the loop's steps were separate. A stop between them left
a run whose list was not the one the loop had chosen, so the startup visit could not end it safely.

- **A loop's steps are written with the ending that decides them.** A step's ending, or a person's
  answer, and every step it adds or drops are one write; the pull request's body and the rest of the
  outside world catch up afterwards. This is the save-rule addendum of ADR-009 of the same date.
- **A run stopped between two steps is ended at the next start**, like C3: its next tool's or agent's
  step becomes `Interrupted`, a person's step is marked reached, and it is never started by itself.
  The startup visit sweeps the working copies as before (`STEP_MOVES_SPEC.md` §4, C4). Only a run
  stored by an older build could sit between a step's ending and its loop's steps, and the visit
  cannot always tell (a Review's REVISE is not stored on its step), so such runs are not carried
  over: the store's layout version goes to 7, and an older file is refused until it is deleted
  (`RUN_STORE_DESIGN.md` §16).
- **§3's exception for a resumed Land is narrowed.** A Land that had started still lands as it
  stands, but opening its pull request is "find or open": it adopts an open pull request from the
  run's branch rather than opening a second one while the earlier one is still open. The trial
  merge exception (#270) stays: the card keeps it until after #194, and this addendum does not
  lift it. **Lifted 2026-10-10 by #270:** a resumed Land now retries to `Waiting` and runs the
  trial merge again.

## Addendum, 2026-10-12 — what review automation changes here (milestone 2, #328)

*Replaced 2026-10-13 by ADR-013, which says what became of each point (the addendum below).*

Status: **points 5 and 6 accepted** (owner, 2026-10-12); **points 1 to 4 proposed.** Written on
the owner's word of 2026-10-12, after a review of the standing rules found that milestone 2,
"Review automation", changes rules this record says change only by an ADR. This is that ADR.
Points 1 to 4 are accepted one by one as #328's decisions are made, and each is marked here when
it is; no card of milestone 2 that rests on a point runs before that point is accepted. #328 holds
the numbers and the options. This addendum says which rules give way, and leaves the answers to
#328. The passages a proposed point would narrow are marked when it is accepted, not before.

1. **Fixed round limits give way to measured progress** (#328 decisions 1 and 6). §3's "At most"
   column and §4's "the upper bound is reached" are replaced, for each loop, by a progress rule
   the tool measures:
   - the review loop: the number of open Must fix findings, which needs #213's findings ledger. A
     round that does not lower it counts as a round without progress, and the strictness level
     (point 3) says how many such rounds come before a pause;
   - the check loop: the same check failing the same way twice;
   - the Land loop: the same files conflicting again.

   **The numbers stay until the progress rule is built.** A loop whose every review finds
   something new trips neither a flag nor `(again)`, so §3's limits are what stop it today. The
   loops stay forms fixed in code (the addendum of 2026-10-06, #268); only what ends them changes.
2. **A cost ceiling is a fourth reason to pause** (#328 decision 1). A pause for cost sits in no
   loop, so it narrows more than §4:
   - §4's "Only the review loop, the check loop and the Land loop pause", §5's "for one of the
     reasons in §4", and *Not now*'s "A pause anywhere other than…";
   - §2's "It inserts only the kinds that loop names in §3", and the addendum of 2026-09-25, under
     which a pause is a step a loop inserted and carries that loop and its round. How a cost pause
     is marked, with no loop of its own, is #328's to design;
   - `VISION.md`'s addendum of 2026-09-24 and its addendum of 2026-10-04 ("asked between two steps
     only where a loop pauses").

   The rest of its shape:
   - It is checked **between two steps only, never inside one**, so a step may go past the
     ceiling. A step is never interrupted for cost.
   - It **pauses the run and never fails it.** The decision is the ordinary Decide step, with the
     same three choices (the addendum of 2026-10-06, #305); what Continue does to the ceiling is
     #328's.
   - **It needs a running total that does not depend on a diagnostics switch, built before the
     ceiling.** Today a step's cost is stored while `Diagnostics:RecordRunActivity` is on. That
     switch is off in the shipped `appsettings.json` and on under Development, which `start.cmd`
     uses (`RUN_STORE_DESIGN.md`), so a tool started with `start.cmd` records cost today, but a
     host started outside Development, a packaged release for one, would not. #313 commits each step's own spend (ADR-011 §6); the running total the ceiling compares
     against is added beside it.
3. **A strictness level is a row fixed in code, and a person picks one** (#328 decision 2).
   - A level is a form, like a loop's: plain data in code. A person picks a level by name and
     never writes one, so the addendum of 2026-10-06 (#268)'s "never read from settings" still
     holds for the form itself; only the name picked is a setting. Where the pick lives, Settings,
     a profile (ADR-012 §5) or the run's start, is #328's.
   - This narrows `VISION.md`'s addendum of 2026-10-04, "what a person may set is still a
     quantity": a level is a choice among fixed rows, not a quantity.
   - **A level decides which verdicts end the review loop.** It changes §3's "Ends when", not
     what a verdict means: MINOR still means the review found only Optional findings (the Review
     prompt, `AgentPrompts.Review`; ADR-010 §1 says the meanings do not change). Under a level that
     gives a MINOR's Optional findings a round, MINOR goes round, and ADR-010's "a REVISE goes
     round, anything else moves on" becomes "what goes round is the level's". The Fix in such a
     round has Optional findings to answer, which today's Fix prompt lets it leave alone ("You may
     leave findings under 'Optional' alone", `AgentPrompts.Fix`; #356 is related); what it is told
     is #328's.
   - It also says how many reviewers a round has (point 4) and how many rounds without progress
     come before a pause (point 1).
4. **A panel of reviewers is several Review steps, one after another** (#328 decisions 3 and 5).
   - Each reviewer is its own Review step, inserted by the review loop, so one step stays one
     agent session (§6 above). §6's "Who reviews" widens from one reviewer to the level's panel,
     and ADR-006 §7's "a review round is a step" reads "a round is its reviewers' steps".
   - **They run one after another, never at the same time.** Running steps side by side is a new
     decision, not a setting (ADR-001 §6), and would need its own ADR.
   - **How a round of several reviewers is judged is #328's to decide**: when a round counts as
     clean, how many Fixes answer it, and which reviewers review again. A reviewer with a
     different job, such as a verifier that can only remove a finding (#328 decision 3), may give
     no verdict of its own.
5. **Reviews posted on the pull request are copies, and the tool keeps its own count of open
   objections** (#328 decision 4; accepted, owner, 2026-10-12).
   - The tool, not the agent, posts each review on the pull request, signed `<model>-<effort>`.
     Its words are the step's words file (ADR-007). *Proposed, not part of the acceptance:* the
     line each finding is placed on comes from the finding's own button press (#213), not from
     reading file and line out of the prose, as ADR-010 §5 already rules for the verdict.
   - It posts under the person's own forge sign-in, because the tool has no identity of its own
     (ADR-012 §1). GitHub does not let a pull request's author approve it or request changes on
     it, so the tool never posts an approval or a request for changes, and GitHub's review state
     is never used.
   - **Open objections are tracked in the tool's own record** (#213's ledger) and never read back
     from GitHub. Telling the agents' comments from the person's own by the signature alone is not
     relied on (#147 stays parked).
6. **"Reviewed to agreement" is the aim, not a promise** (accepted, owner, 2026-10-12: best
   effort). §3's accepted cost stands: a fix made by the check loop is not reviewed. Nor is a
   Resolve's conflict fix in the Land loop, nor what a person lets through with "Continue without
   resolution". The pull request's description names each change that reached it unreviewed, so
   the owner knows what to read before merging. Today it names only the third kind, under
   "Continued with open findings", "Continued without a passing check" and "Landed with a
   conflict". A check loop's Fix that went on to pass and a Resolve that succeeded are not named
   anywhere yet; #328's cards add both.

## Addendum, 2026-10-13 — the loop rules move to ADR-013

All six of #328's decisions were made by the owner on 2026-10-12 and 2026-10-13, and the loop
rules were written again as one record, `ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md`,
rather than as a further addendum here. The sections it replaces are marked above. What became of
each point of the addendum of 2026-10-12:

| Point | Outcome | In ADR-013 |
| --- | --- | --- |
| 1. Fixed limits give way to measured progress | accepted, and refined: the count is every open finding in the level's buckets, and a round makes progress only at a new low since the loop last paused; there is no check loop, and a failing Check is answered by the review block's loop or the Land loop, review and test now being one sealed block; the Land loop pauses at the first repeated conflict; the numbers stay until each measure and the cost ceiling are built | §6 |
| 2. A cost ceiling is a fourth reason to pause | accepted; both Continues grant another ceiling's worth; the default amount is set later, from real runs | §7 |
| 3. A strictness level is a row fixed in code | accepted, and changed: a level decides which buckets must be empty, not which verdicts end the loop; five levels, and a third bucket, Nit | §2, §3 |
| 4. A panel is several Review steps | first half accepted (one step per reviewer); "one after another" reversed: a round's reviewers run side by side; how a round is judged is decided; the verifier that could only remove a finding is dropped for now | §4, §5 |
| 5. Reviews on the pull request are copies | stands as accepted on 2026-10-12; where each finding's line comes from is still a proposal, for the posting card (#421) to settle with #213 | §9 |
| 6. Reviewed to agreement is the aim | stands, except under Exhaustive, where the Land loop reviews its Resolves and Fixes once | §10 |

Agents in a run no longer write here (`CLAUDE.md`, Rules). What a card builds is recorded on the
card and its pull request.
