# ADR-008 — Stages are a line, and a loop lives only inside a stage

Decided 2026-09-24 by the owner, in the conversation that also revised
`IMPLEMENTATION_ORDER.md`. Status: **accepted; the cards are named at the bottom.**

> **Its loop rules are replaced by `ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md`
> (2026-10-13): §3, §4, §6's "Who reviews", §7 and the addendum of 2026-10-12.** Read ADR-013 for
> which loops there are, what ends them, when they pause and who reviews. This record still holds
> where a loop may live and how the tool adds its steps (§1, §2, §5). The replaced sections are
> trimmed to a pointer, and their text is in git history. The addenda that card runs wrote here
> were removed on 2026-10-13: agents never write an ADR (`CLAUDE.md`), and what a card built is
> on the card and its pull request.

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
- It never removes or reorders a step. *(An answer at a pause drops the waiting steps its own loop
  added (ADR-004, addendum of 2026-09-27; #268).)*
- It never touches another stage or any position before the current one. *(The Land loop's Resolve and Check go into Delivery, directly before Land; its decision keeps the stage of the step before it: ADR-013 §1, #268, #271.)* Finished work is addressed by position (ADR-003, ADR-007). *(Since #374 a finished step's commit and file are named by its `Id`; the live list still goes by position.)*
- Every inserted step is an ordinary step:
  - it is committed and pushed as it finishes; *(a round's two reviewers once both have ended,
    ADR-013 §5)*
  - a restart or a resume finds it by its position;
  - it copies its agent and model from the step of its kind before it (ADR-006). *(A Review
    step takes the run's pick for its role, journey or second, ADR-013 §4.)*
- Nothing is ever marked Skipped for a loop that ended early, so the board shows only steps that ran or will run.

This narrows the 2026-09-16 sentence. The agent still never changes the list. The tool changes it only as this record lists. **It is not a condition in disguise.** A condition is a branch a person writes, which turns the list's shape into a program. Here the shape of each loop is fixed in code, bounded, and visible as ordinary steps once taken.

### 3. The loops: the whole list

*Replaced 2026-10-13 by ADR-013 §1, §6 and §10.*

### 4. A pause is a person step the tool inserts

*Replaced 2026-10-13 by ADR-013 §4, §6, §7 and §8.*

### 5. A person may be asked between two steps, never inside one

This narrows VISION's *never in the middle*. A person may now be asked in the middle of a run, but only:
- at a Decide step;
- for one of the reasons in §4; *(or a pause outside a loop, ADR-013 §8)* *(or a step whose
  commit held locked files: ADR-010's addendum on locked files, 2026-10-13)* *(Changed 2026-10-14:
  held files are asked in the one pause at the conflict judge's next moment, ADR-014's addendum of
  that date)*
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
- **Who reviews.** *Replaced 2026-10-13 by ADR-013 §4.*

### 7. Review rounds are neither a setting nor a count of steps

*Replaced 2026-10-13 by ADR-013 §1, §3, §4 and §6.*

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

## Addendum, 2026-10-12 — what review automation changes here (milestone 2, #328)

*Replaced 2026-10-13 by ADR-013. What became of each of its six points is the next addendum; its
text is in git history.*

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

*(Withdrawn 2026-12-09 by the owner, #859: point 1's "until each measure and the cost ceiling are
built" and point 2 are withdrawn by ADR-013's addendum of 2026-12-09. No cost ceiling is built, so
no pause for cost exists.)*

*(Changed 2026-10-14 by ADR-013's addendum of that date on posting reviews: point 5's proposal is
settled there. A run's reviews are one comment, posted once it has published, and each finding is
a row linked to the line its own press names.)*

Agents in a run no longer write here (`CLAUDE.md`, Rules). What a card builds is recorded on the
card and its pull request.
