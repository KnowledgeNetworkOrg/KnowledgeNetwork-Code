# ADR-013 — Reviews run to agreement, and loops end on progress, not on a count

Decided 2026-10-13 by the owner, as the six decisions of #328 ("Review automation", milestone 2).
Written by hand the same day, as decision 1's cleanup asked: one fresh record of the loop and
review rules, in place of ADR-008's loop sections and their addenda. Status: **accepted. Built by
the cards #328 splits into; what is built today and what waits is in "Built today, and what
waits".**

## In short

Today a run's change is reviewed by one agent per round, and each repair loop stops after a fixed
number of tries. This record decides how that changes:

- **A review goes on until two reviewers agree**, the second on a different model, the way the
  owner reviews by hand today. Only the lowest level, Minimal, ends with one.
- **A person picks how hard the review is,** from five named levels. A level says which findings
  get fixed and how patient the loop is.
- **A loop stops when it stops getting anywhere,** not after a fixed number of tries.
- **A run pauses when it has spent its cost ceiling,** and is never failed for it.
- **Each review is posted on the pull request's lines,** as a copy the owner can read there.

## Words used here

- A **run** takes one card through its steps and opens a pull request. Each **step** is one agent
  session, or one thing the tool does itself.
- A **finding** is one problem a reviewer reports. A **verdict** is the reviewer's one-word summary.
- A **press** is an agent's answer given by pressing a button the tool offers, not by writing a word
  the tool has to find in its reply (ADR-010).
- The **findings ledger** is the tool's own list of findings, each with an ID, the reviewer that
  raised it, its bucket and its status across rounds (#213).
- A **words file** is the step's own reply, saved in the run's record and committed (ADR-007).
- The **journey reviewer** is the reviewer that reviews every round; the **second reviewer** joins
  to sign off (§4).
- The **thread** is the loop's earlier replies, oldest first, handed to a step as a file (ADR-008,
  addendum of 2026-09-30).
- A **decision** is a step the tool adds to ask the person a question and wait (ADR-008 §4, now §8
  here).
- **Sign-off** is the last review round, the one that ends the loop.
- The **forge** is the site the repository lives on, GitHub today (ADR-012).

## What this replaces, narrows and keeps

**Read this record for the loops.** ADR-008 still holds where a loop may live and how the tool adds
its steps (§1, §2, §5 and the addenda on step marks, the Delivery rename, one form per loop and one
write per decision), as narrowed below. Which loops there are, what ends them, when they pause,
what a person answers and who reviews are here.

It **replaces**:

- ADR-008 §3 (the loops), §4 (a pause), §6's "Who reviews", §7 (review rounds), and its addendum of
  2026-10-12. What became of each of that addendum's six points is ADR-008's addendum of
  2026-10-13.
- ADR-008's addenda of 2026-09-30 (the thread), 2026-10-02 (the check loop's pause), 2026-10-04 (the
  Land loop as built) and 2026-10-06 (#305, a decision's three choices) **stay as the detail** of how
  those rules were built. This record restates their rules and wins where they differ. Each is
  marked so.

It **narrows**, and each passage is marked where it stands:

- **ADR-008 §2:** "it inserts only the kinds that loop names in §3" now names §1 here, and the cost
  ceiling's decision is the one step no loop inserts (§7); "committed and pushed as it finishes"
  waits, for a round's two reviewers, until both have ended (§5); "copies its agent and model from
  the step of its kind before it" copies, for a second reviewer's step, from the run's second
  reviewer pick (§4).
- **ADR-008 §5:** "for one of the reasons in §4" also allows the cost ceiling (§7), and "with one
  question" becomes one question per reviewer when both reviewers of a round flag (§5).
- **ADR-008 §6:** the thread is handed to the journey reviewer and to each Fix, not to the second
  reviewer (§4).
- **ADR-008's addendum of 2026-09-25:** "a Decide step is an Approve step with a loop" also covers
  the cost ceiling's decision, which has no loop (§7).
- **ADR-010 §1**, "their meanings do not change": a finding now has three buckets, and §2 says what
  the verdicts mean with them.
- **ADR-001 §6**, steps run one at a time: the reviewers of one round run side by side (§5).
- **ADR-006 §7**, "a review round is a step": a round is its reviewers' steps.
- **`STEP_MOVES_SPEC.md`** §1 ("at most one step of a run is ever `Failed`, `Interrupted`,
  `Cancelled` or `Paused`") and §2's start rule: a round's two reviewers start together and may
  end in such a state together (§5). The spec describes the code, so its text changes with the card
  that builds this.
- **`VISION.md`, addenda of 2026-09-24 and 2026-10-04:** a run is asked between two steps where a
  loop pauses, *or where the cost ceiling is reached* (§7); and what a person sets may be a pick
  among levels fixed in code, not only a quantity (§3).

It **keeps**:

- the person's list is a line with no conditions; the loops are the tool's own, fixed in code, and
  each is a form that is never read from settings (ADR-004, ADR-008 and its addendum of
  2026-10-06). A level is a form too: a person picks one, never writes one;
- one step is one agent session, and every round is a fresh session (ADR-008 §6);
- a decision arrives as a press, never as a word the tool searches a reply for (ADR-010);
- a person is asked between two steps, never inside one, about finished work, and no machine
  answers a person's question (ADR-008 §5);
- no two agents talk while they work. Two reviewers side by side each read files; neither sees the
  other.

## The problem

- **The loop rules were in too many places.** ADR-008 grew from 171 lines to 502, most of it
  addenda that runs wrote while building, so a reader had to replay a dozen dated changes to learn
  what a loop does today.
- **The loops end on numbers chosen in advance** (five Fixes, three, three). A loop whose every
  review finds something new trips no pause until the number, and a loop that is going well is cut
  off by it.
- **The owner reviews every pull request by hand:** two or more agents, at least one that did not
  write the change, round after round, until no agent has an open objection, each answer checked
  against the new code rather than the reply. The tool runs one reviewer per round.

## The decision

### 1. The loops: the whole list

| Loop | Where | Adds | Ends when | Pauses when |
| --- | --- | --- | --- | --- |
| **Review** | Review stage | a Fix, then the round's Review steps | the level's sign-off is reached (§4) | a flag; no progress for the level's number of rounds (§6) |
| **Check** | wherever the Check sits, Review in the default workflow | a Fix, then a Check; under Exhaustive, one re-review round (§10) | a Check passes | the Check says `BLOCKED` (at once); the same failure again (§6) |
| **Land** | Delivery, before Land | a Resolve, then a Check; under Exhaustive, one re-review round (§10) | the trial merge is clean and the Check passes | the same files conflict again (§6) |

- **The cost ceiling pauses any of them,** and the steps between them too (§7).
- **A review loop starts at every Review step the workflow places in the Review stage,** as the
  default workflow's one Review does today (ADR-008 §7).
- **A review loop always ends on a review,** so no Fix of it goes unreviewed.
- **The Check stays after the review loop,** so the build and tests judge the final code. A failing
  Check after a Resolve is the check loop's, not the Land loop's.
- **The Land merge is git's.** The trial merge runs on the machine and is always aborted; the merge
  is open only inside a Resolve, which edits the conflicted files and nothing else (ADR-008,
  addendum of 2026-10-04).
- **`BLOCKED`** is one of a Check's three answers, with PASS and FAIL. It names a failure outside
  the change, and pauses at once, with no Fix (ADR-008, addendum of 2026-10-02).
- **Every step a loop adds carries that loop and its round** (ADR-008, addendum of 2026-09-25),
  Exhaustive's re-review steps included.

### 2. A finding has three buckets, and the verdict says which is the worst

A reviewer sorts every finding into one of three buckets:

- **Must fix:** wrong, or missing something the card requires. A change that breaks something that
  worked is always Must fix.
- **Optional:** worth fixing. The change is right without it, and better with it.
- **Nit:** minor, such as wording, naming or layout.

**Every objection cites code**: the file and line, and the card line it breaks or the behaviour that
goes wrong. So does a Fix's "not fixed, because".

The verdict keeps its three words, and now says which bucket is the worst one with anything in it:

- **REVISE:** at least one Must fix.
- **MINOR:** no Must fix, at least one Optional.
- **PASS:** no Must fix and no Optional. Nits may remain.

**The verdict no longer ends the loop on its own.** What ends it is the level's: the buckets the
level fixes are empty (§3), for every reviewer the round has. The verdict is still pressed
(ADR-010) and still shown, on the board and in the pull request.

### 3. A strictness level is a row fixed in code

| | **Exhaustive** | **Strict** | **Balanced** (default) | **Lenient** | **Minimal** |
| --- | --- | --- | --- | --- | --- |
| **What gets fixed** | Must fix, Optional and Nit. Only what is out of scope or impossible to carry out is left, with why | Must fix and Optional; Nits may be left | Must fix and Optional; Nits may be left | Must fix only | Must fix only |
| **Reviewers before the sign-off** | 1 for the first 2 reviews, then 2 | 1 for the first 3 reviews, then 2 | 1 | 1 | 1 |
| **Sign-off** | 2 reviewers agree | 2 reviewers agree | 2 reviewers agree | 2 reviewers agree | the one reviewer finds no Must fix |
| **Rounds without progress before a pause** | 3 | 2 | 1 | 1 | 1 |
| **A check-loop Fix or a Resolve, which no review loop sees** | reviewed once more (§10) | named in the pull request (§10) | named | named | named |

- **A level is a form, like a loop's:** plain data in code. A person picks one by name and never
  writes one, so a new level is a new row added by a card and a record. A level chooses among
  shapes fixed in code (one reviewer or two, a re-review or none); it never lets a person shape a
  loop.
- **The pick is made in the Run choices,** beside the agent, the model and the effort, and the
  default for new runs is in Settings. The picked name is stored on the run, so a restart or a Retry
  keeps it. A run stored before levels existed reads as Minimal, the closest to today's behaviour:
  one reviewer, Must fix only. New runs default to Balanced.
- **The cost ceiling is not a column.** It is one setting for every level (§7).

### 4. The review journey: rounds, the second reviewer, and the sign-off

- **A round is a set of reviews and the Fix that answers them.** Rounds are counted by reviews: the
  first review is the Review the workflow placed, and each later round is a Fix, then that round's
  reviews. (In the stored steps the workflow's Review has no round and the loop's first inserted
  round is 1, so "the first 3 reviews" are the workflow's Review and rounds 1 and 2.)
- **The journey reviewer reviews every round,** a fresh session each time. It is the run's existing
  Reviewing choice: by default the other agent from the writer (#163).
- **The second reviewer is a different model from the journey reviewer.** It is a third pick in the
  Run choices, preselected, with its own agent, model and effort, stored on the run and stamped on
  its steps as the other two picks are. When no other model can run, it is a fresh session of the
  same one, which the owner's own review rules allow ("a separate session counts as another
  agent"). Two reviewers are never two copies of one reviewer while
  another model can run. Each Review step records which of the two it is.
- **The second reviewer sees** the card, the change, and the ledger's findings so far, each with its
  answer: fixed, or not fixed and why. It does not get the thread of earlier replies. Its job is the
  owner's own rule for a reviewer: check every answer against the new code, never against the reply.
  A fully cold reviewer re-raises settled points, and one handed the whole thread tends to agree with
  it (`REVIEW_EXPANSION_RESEARCH.md`, false agreement).
- **A round with two reviewers:**
  1. both review, each its own Review step, side by side (§5);
  2. one Fix answers both lists together, duplicates merged through the ledger;
  3. both review again.
- **An objection stands until it is fixed, or until the reviewer that raised it accepts the Fix's
  code-cited reason**, by marking it dropped in the ledger. There is no vote, and neither reviewer
  overrules the other.
- **The sign-off.** Every level but Minimal ends with both reviewers clean in the same round, clean
  meaning no open finding in the level's buckets. When the journey reviewer alone comes back clean,
  the next round is a sign-off round with no Fix before it: the second reviewer reviews the same
  code, and the journey reviewer's clean review counts for that round rather than being run again.
  If the second reviewer is clean too, the loop ends. If not, one Fix answers it, and from then on
  every round has both, until both are clean. Minimal ends when its one reviewer finds no Must fix.
- **Strict and Exhaustive bring the second reviewer in earlier,** from the 4th and the 3rd review,
  whether or not anything is clean yet; from then on every round has both.
- **A Fix fixes what the level fixes** in the lists it answers, and may leave the rest. Whatever the
  person named at a decision is fixed too, whatever its bucket (#356). It answers every finding it
  leaves in a fixed bucket with "not fixed" and the code-cited reason.
- **The thread** (ADR-008, addendum of 2026-09-30) stays for the journey reviewer and for each Fix:
  every earlier Review, Fix and decision of the loop, oldest first, final replies only, with its
  ceiling. It is history, not orders: a Fix fixes the lists it answers.
- **A review pauses for a flag from any reviewer or Fix,** from the fixed list of categories
  (`conflict`, `scope`, `ambiguous`, `test-contract`, `adr`, `risky`, `unverifiable`), or for no
  progress (§6). A scope observation that does not block goes into the pull request's description
  under "Noticed outside this card's scope"; the tool files nothing.

### 5. The two reviewers of a round run side by side

This reverses the addendum of 2026-10-12's "one after another, never at the same time", and is a
decision rather than a setting, as ADR-001 §6 requires.

- **Only steps that read.** ADR-001 §6's reason against steps side by side, separate working copies
  and a merge, does not arise: a reviewer is told never to edit, and the tool writes nothing of its
  own while either runs. Every step that edits (Edit, Fix, Check, Resolve) still runs alone. Only the
  Review steps of one round run together.
- **Starting.** The second Review step of a round starts with the first, as an exception to "a step
  starts once every step before it has ended" (`STEP_MOVES_SPEC.md` §2).
- **Ending: both are recorded together.** A reviewer that has ended keeps what it said in memory, and
  is still `Running` in the record, until its partner ends too. Then the tool writes and commits the
  two words files one after the other, in list order, and after that records both endings
  (succeeded, failed or interrupted) and the round's decision in one write (ADR-008, addendum of
  2026-10-08: one decision, one write). So neither reviewer sees the other's file, two commits never
  race, and no step is ever recorded `Succeeded` without its words committed. A failed reviewer commits as any
  failed step does (ADR-001 §7).
- **The run's state.** While either reviewer runs, the run is `Working`. Once both are recorded, the
  run's state is that of its first step, in list order, that it cannot move past; the two may both
  hold such a state.
- **The round is judged only when both have succeeded.**
  - **When one fails,** the other runs to its end; both are recorded, and the run is `Failed`. A
    flag the other raised waits in its words file. Retry runs again only the reviewers that did not
    succeed, from the round's last commit: neither reviewer edits code, so that is the code both
    reviewed. Once both have succeeded, the round is judged, flags included.
  - **A person's Cancel** cancels both.
  - **When the tool stops** while either runs, both are `Interrupted`, including one that had ended
    but was not yet recorded, and both run again on Retry. What the finished one said is lost; that
    is the cost of one write.
- **Flags.** A flag pauses only once both have ended, never while the other runs. **One decision per
  round**, carrying each reviewer's question, one each, side by side; the person answers once, and
  the answer applies to the round as a single reviewer's flag decision does today. This narrows
  ADR-008 §5's "with one question" to one question per reviewer.
- **Until this is built**, the two reviewers of a round run one after the other under the same rules
  for judging the round.

### 6. What stops a loop: progress, not a count

- **The review loop counts open findings:** every open finding, old and new, in the buckets the
  level fixes, from the ledger. Under Balanced and Strict that is Must fix and Optional; under
  Lenient and Minimal, Must fix; under Exhaustive, all three. With two reviewers it is both lists,
  merged.
- **What a round is compared with.** A round's count is compared with the count after the round
  before it, **when both had the same reviewers**. So:
  - the first review is never compared: it starts the count;
  - the round where the second reviewer first reviews is never compared either: what it finds is new
    eyes, not a step back. It starts a new count, and from then on rounds with both are compared.
- **A compared round that does not lower the count is a round without progress,** and so is one
  that raises it. A Fix that closes three findings and a review that finds three new ones make no
  progress. The level says how many rounds without progress in a row come before a pause. A round
  that makes progress starts that number again, and so does a Continue with feedback.
- **The check loop pauses at the first repeat:** a Check after a Fix fails on any test or build
  error that the Check before that Fix also failed on. A Check that fails only on new things gets
  another Fix. The tool learns which failed from a Check button that names each failure, or from
  running the checks itself (#101), never from reading the Check's prose. ADR-010 §8's planned
  Check button gains that list (#420 decides which source).
- **The Land loop pauses at the first repeat:** a trial merge after a Resolve names any file the
  trial before that Resolve also named. Git names them.
- **Every level gets the same check and Land rule.** The level's patience is for the review loop.
- **The numbers stay until each measure is built.** Today the review loop pauses after five Fixes
  (`Workflow.DefaultMaxFixes`, on the default workflow's Review step), and the check and Land loops
  after three (`LoopRules`). Each goes when the measure that replaces it is built, and not before:
  a loop whose every review finds something new trips nothing else. Once they go, a loop whose
  failures keep changing is stopped only by the cost ceiling or the person.
- **`(again)`.** Today a review marks a Must fix that repeats one raised anywhere in the thread
  with `(again)`, and the loop pauses at once. It keeps doing so until the count is built. From
  then, a repeated finding is an open finding in the count, and the level's patience decides.

### 7. The cost ceiling is the one pause outside a loop

- **One amount, set in Settings, for every level.** The default is not picked yet: it is set from
  a couple of weeks of real runs once the always-kept total exists. Only two runs with costs were
  on record on 2026-10-13, $2.74 and $3.79.
- **It is checked between two steps only,** before an agent's step starts. A step may end past the
  ceiling; no step is ever cut off for cost.
- **It pauses the run, and never fails it.** The pause is an ordinary decision with the three
  choices (§8), marked as the cost ceiling's rather than a loop's, so it carries no loop and no
  round. It sits directly before the agent step it held back.
- **Both Continues grant another ceiling's worth:** the run may then spend up to what it had spent at
  the pause plus the ceiling, so a step that went past the ceiling is not charged twice.
  - **Continue with feedback** carries the words to every later agent step and goes on.
  - **Continue without resolution** ends a loop only when the step it held back is one that loop
    added, as that loop's own decision would, and the run goes on toward Land. **The pull request
    names what was left, whichever step was held back:** a review of a Fix leaves that Fix
    unreviewed (§10); a Check after a Fix lands the change without a passing check; a Resolve lands
    the run with its conflict, each under its existing heading. Any other held-back step, a Fix
    that never ran or a Check after a Resolve, is named under "Changed after the last review" with
    what was not done.
  - **A step the workflow placed is never skipped by it.** Before the workflow's own Review or Check,
    or any step outside a loop, Continue without resolution is the same as Continue with feedback
    with no words, so every change is still reviewed and checked at least once.
- **The figures are what the agents report:** Claude Code's `total_cost_usd`, and opencode's
  per-step `cost`, summed. On a subscription they are what the API would charge, a measure of use
  rather than a bill. A step that reported no figure counts as nothing, and the decision says how
  many there were.
- **The total is kept always.** Today a step's cost is stored only while
  `Diagnostics:RecordRunActivity` is on: on under Development, which `start.cmd` uses, and off in
  the shipped settings. A total that does not depend on that switch is built before the ceiling.
  Each step's spend is also to go into its commit (ADR-011 §6), so it outlives the local record;
  that is #313, not built yet.

### 8. A pause is a decision, with three choices

- **A pause is a decision step the tool adds** (a step of the Approve kind named Decide). The run
  waits as at a gate: nothing is alive, the board is not moved, and the run's page shows why.
- **Its three choices:**
  - **Continue with feedback:** another round, or another ceiling's worth, with the person's words.
    The words reach every later agent step (#153).
  - **Continue without resolution:** the loop ends with the problem open, and the pull request's
    description says what was left: "Continued with open findings", "Continued without a passing
    check", or "Landed with a conflict".
  - **Pause run:** the run rests, still live and not ended. Nothing is cancelled; the draft pull
    request stays open. Resume brings the three choices back; Cancel ends the run.
- **The machine never answers a decision,** and the card is never edited at one. To change what the
  card asks, pause the run, cancel it, edit the card and start a new run.

### 9. Reviews are posted on the pull request, as copies

- **The review journey runs in the Review stage,** with the draft pull request open (#144). There is
  no new stage and nothing after Land. Exhaustive's re-review of a Resolve is the one review in
  Delivery (§10).
- **The tool posts each review on the draft pull request as line comments** once its step has ended,
  while the run goes on, signed `<model>-<effort>`. The words are the step's words file.
- **Where each finding sits** is the posting card's to settle with #213. The proposal, not yet
  accepted, is the line the finding's own press names, never a file and line read out of the prose.
  A finding with no line goes in the review's body.
- **A post that fails does not fail the run.** It is logged and the run goes on; the pull request's
  description still carries the review (#100). A Review run again by Retry posts again.
- **It posts under the person's own forge sign-in,** because the tool has no identity of its own
  (ADR-012 §1). GitHub does not let a pull request's author approve it or request changes on it, so
  the tool never does either, and GitHub's review state is never used.
- **Open objections live in the tool's own record**, the findings ledger, and are never read back
  from GitHub (#147 stays parked).
- **The owner still merges.**

### 10. What reaches the pull request unreviewed

"Reviewed to agreement" is the aim, not a promise (owner, 2026-10-12). These changes reach the pull
request after the review loop has ended, or without its last review:

1. a check-loop Fix that went on to pass;
2. a Resolve that fixed a merge conflict at Land;
3. a review-loop Fix whose review a cost pause's Continue without resolution held back (§7);
4. whatever a person let through with Continue without resolution, at a loop's own decision or at a
   cost pause (§7).

**The pull request's description names every one of them, at every level,** so the owner knows what
to read before merging. Today it names only the fourth kind, under "Continued with open findings",
"Continued without a passing check" and "Landed with a conflict".

**Under Exhaustive, the first two are also reviewed once more**, and only what that re-review's own
Fix changed is then named:

- **When:** once each time the check loop or the Land loop ends with a pass after at least one Fix
  or Resolve. One re-review covers every Fix and Resolve that loop made since the last review.
- **Who and what:** both sign-off reviewers, side by side (§5), handed the card, the change those
  steps made, and what those steps said.
- **Whose steps:** the loop that made the Fixes or Resolves. The re-review's Review steps, its Fix
  and its Check carry that loop and its next round, and that loop's form owns them, so its flags
  are read (today a Review in the Review stage is the review loop's whatever its origin, and one in
  Delivery is no loop's; the card changes which steps each form owns). A check loop's re-review sits
  after its passing Check, in that Check's stage (Review, in the default workflow); a Land loop's
  sits before Land, in Delivery.
- **A check loop running inside the Land loop** gets no re-review of its own: the Land loop's covers
  its Fixes too, so a run gets at most one re-review per loop ending.
- **Then:** a re-review that finds nothing in Exhaustive's buckets moves on. One that finds
  something gets one Fix answering both lists, then a Check. A failing Check there is the check
  loop's as usual, and a Land loop's re-review is followed by the trial merge, as every arrival at
  Land is. **Nothing after that is re-reviewed again,** so it ends; whatever changes after it is
  named in the pull request.
- **Flags and the cost ceiling** pause a re-review as they pause any review.

## Built today, and what waits

| Rule | Today, on `main` at `e08a628` | Waits on |
| --- | --- | --- |
| The three loops and their decisions (§1, §8) | built, ending on fixed numbers | — |
| The verdict is pressed (§2) | read from the reply: its first line, or a line of its own before the findings | #251 |
| Three buckets (§2) | two: Must fix and Optional | #414 |
| Findings with IDs, buckets and answers | the thread, as text | #213 |
| Levels and the pick (§3) | none; one reviewer, ends on PASS or MINOR | #415, after #251, #414 and #201 |
| Exhaustive, which fixes Nits | — | #418, after #213: a Nit cannot be told from a verdict, only from the ledger |
| The second reviewer and the sign-off (§4) | one reviewer per round | #416, after #213 and #415 |
| Reviewers side by side (§5) | one step at a time | #417, after #416 |
| Progress, not five Fixes (§6) | five Fixes, and `(again)` | #418, after #213 and #415 |
| Check repeats, not three (§6) | three | #420, after a decision |
| Land repeats, not three (§6) | three | #419 |
| An always-kept cost total (§7) | only while a diagnostics switch is on | #411 |
| The cost ceiling (§7) | none | #412, after #411 and the default amount |
| Reviews posted as line comments (§9) | in the description only (#100) | #421, after #213 and #201 |
| Unreviewed changes named (§10) | only the fourth kind | #413 |
| Exhaustive's re-review (§10) | — | #422, after #418, #417 and #413 |

Until a level exists, every run behaves as today.

## Settled while writing this record

The decisions on #328 left these details open. They are settled here so the cards can be written,
and the owner may change any of them by an addendum:

- **The verdict's meaning with Nits** (§2): PASS allows Nits.
- **Exhaustive needs the ledger,** since a Nit cannot be told from a verdict and the tool does not
  read the prose (ADR-010 §5).
- **The level is stored on the run,** and a run from before reads as Minimal, the closest to
  today's behaviour (§3).
- **A post that fails does not fail the run,** and a Retry posts again (§9).
- **A step that reported no cost figure counts as nothing** toward the ceiling, and the decision
  says how many there were (§7).
- **The tool writes nothing while a reviewer runs** (§5).
- **How rounds are counted** (§4): by reviews, the workflow's own Review first.
- **The sign-off round has no Fix before it,** and the journey reviewer's clean review counts for it
  (§4).
- **What a round's count is compared with** (§6): the round before it with the same reviewers; the
  first review and a reviewer's first round start a count. **Rounds without progress count in a
  row**, and a round with progress or a Continue with feedback starts again.
- **`(again)` stops pausing on its own once the count is built** (§6).
- **"The same" failure or conflict means any overlap** with the one before the last Fix or Resolve
  (§6).
- **Side by side** (§5): the second reviewer starts with the first; once both end, both words files
  are committed and then both endings recorded in one write, and a tool stop loses a finished
  partner's words; a failure
  waits for its partner; Retry re-runs only what did not succeed; one decision per round carries
  each reviewer's question.
- **The cost pause** (§7): it sits before the step it held back, carries no loop, never skips a
  step the workflow placed, both Continues grant another ceiling's worth from what was spent at the
  pause, and Continue without resolution ends a loop only at a step that loop added, naming what
  was left in the pull request.
- **Exhaustive's re-review** (§10): once per loop ending, by both sign-off reviewers, owned by the
  loop whose change it reviews, and a Land loop's sits in Delivery. **This one departs from decision
  4's "the whole review journey runs in the Review stage":** a Resolve happens in Delivery, so its
  re-review can only sit there.

## What it costs, honestly

- **Every run but Minimal reviews twice at the end,** and Strict and Exhaustive more. That is more
  sessions than today, which the cost ceiling bounds.
- **Two steps running at once** is a new shape for the coordinator, built just before the engine
  redesign (milestone 3) replaces its walk. The owner chose to build it now.
- **A reviewer not editing is an instruction, not a lock.** Agents run with their permissions
  bypassed, so side by side relies on the prompt as every review already does; the tool's own
  writes wait until both have ended.
- **A loop's length is still unknown at the start.** It was already; with no fixed count it has no
  upper bound but the cost ceiling and the person.
- **Pauses still depend on agents pressing,** for flags and findings, until each is a button.

## Not now

- **A verifier that can only remove a finding.** Dropped for now; it may return as an Exhaustive
  extra.
- **A level a person writes,** or a level that changes a loop beyond the shapes above.
- **A spending limit per level.**
- **Steps that edit, side by side.**
- **Replies on a posted comment's thread when a Fix answers it.**
- **Reading other people's pull request comments back into a run** (#147, parked).
- **A limit on how long a paused run waits.**
