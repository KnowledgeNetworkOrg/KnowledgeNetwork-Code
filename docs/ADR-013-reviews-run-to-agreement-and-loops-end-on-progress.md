# ADR-013 — Reviews run to agreement, and loops end on progress, not on a count

Decided 2026-10-13 by the owner, as the six decisions of #328 ("Review automation", milestone 2);
part of decision 4 was given on 2026-10-12. Written by hand the same day, as decision 1's cleanup
asked: one fresh record of the loop and review rules, in place of ADR-008's loop sections and their
addenda. **Revised the same day, before any of it was built,** with the owner's answers to an audit
of the first version and to the questions it raised; every change is listed in "Changed after the
audit". What the owner decided
and what the writer settled are kept apart: the writer's choices are listed under "Settled while
writing this record". Status: **accepted. Built by the cards #328 splits into; what is built today
and what waits is in "Built today, and what waits".**

## In short

Today a run's change is reviewed by one agent per round, and each repair loop stops after a fixed
number of tries. This record decides how that changes:

- **A review goes on until two reviewers agree**, the second on a different model, the way the
  owner reviews by hand today. Only the lowest level, Minimal, ends with one. *(Narrowed
  2026-10-23 by #609: the second is preselected on a different model, and a person may pick the
  same one; see §4.)*
- **A person picks how hard the review is,** from five named levels. A level says which findings
  get fixed and how patient the loop is.
- **Review and test are one sealed block,** which a person places but never takes apart. Inside,
  the tests run first and are fixed until they pass, then the reviewers review it all, and the tests
  run again on what they signed off. A failing test is a Must fix finding, and every fix the block
  makes is both tested and reviewed, unless a person or the cost ceiling lets it through, and then
  the pull request names it. *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date;
  a person alone lets it through.)*
- **A merge conflict has its own loop,** at the end of the run in Delivery, apart from the review.
  What it changes is named in the pull request, and reviewed once under Exhaustive.
- **A loop stops when it stops getting anywhere,** not after a fixed number of tries.
- **A run pauses when it has spent its cost ceiling,** and is never failed for it.
  *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; there is no pause for cost.)*
- **A conflict judge watches each run on the side,** records what goes wrong, and may ask the
  person (ADR-014).
- **Each review is posted on the pull request's lines,** as a copy the owner can read there.
  *(Changed 2026-10-14 by the addendum of that date on posting reviews: a run's reviews are
  posted once, as one comment built from the findings ledger, once the run has published.)*

## Words used here

- A **run** takes one card through its steps and opens a pull request. Each **step** is one agent
  session, or one thing the tool does itself.
- A **finding** is one problem a reviewer reports, or one failure a Check reports. A **verdict** is
  the reviewer's one-word summary.
- A **press** is an agent's answer given by pressing a button the tool offers, not by writing a word
  the tool has to find in its reply (ADR-010).
- The **findings ledger** is the tool's own list of findings, each with an ID, the step that raised
  it, its bucket and its status across rounds (#213).
- A **words file** is the step's own reply, saved in the run's record and committed (ADR-007).
- The **journey reviewer** is the reviewer that reviews every round; the **second reviewer** joins
  to sign off (§4).
- The **review block** is the sealed part of a workflow that holds its tests and its reviews; its
  loop is the review loop (§1).
- The **thread** is the loop's earlier replies, oldest first, handed to a step as a file (ADR-008,
  addendum of 2026-09-30).
- A **decision** is a step the tool adds to ask the person a question and wait (ADR-008 §4, now §8
  here). A **pause outside a loop** is a decision no loop adds (§8).
- **Sign-off** is the review round that ends the reviews: both reviewers clean, or Minimal's one.
- The **conflict judge** is an agent that is not one of the run's steps; it reads the run's record
  at fixed moments, records what goes wrong, and may ask the person (ADR-014).
- The **forge** is the site the repository lives on, GitHub today (ADR-012).

## What this replaces, narrows and keeps

**Read this record for the loops.** ADR-008 still holds where a loop may live and how the tool adds
its steps (§1, §2, §5, the rest of §6, and the addenda on step marks and the Delivery rename), as
narrowed below. One form per loop is #268's, and one write per decision is
#194's. Which loops there are, what ends them,
when they pause, what a person answers and who reviews are here.

It **replaces**:

- ADR-008 §3 (the loops), §4 (a pause), §6's "Who reviews", §7 (review rounds), and its addendum of
  2026-10-12. What became of each of that addendum's six points is ADR-008's addendum of
  2026-10-13.
- ADR-008's addendum of 2026-09-30 (the thread) **stays as the detail** of how the thread was
  built. This record restates its rules and wins where they differ. The addenda card runs wrote
  after it, on the check loop's pause (#195), the Land loop as built (#167), the loops in one place
  (#268), a decision's three choices (#305) and one decision in one write (#194), were removed on
  2026-10-13; this record restates what still holds of them.
- ADR-001's notes that a failed Check is fixed and checked again "at most three times": a failing
  Check is answered by the review block's loop, or in Delivery by the Land loop (§1).

It **narrows**, and each passage is marked where it stands:

- **ADR-008 §2:** "it inserts only the kinds that loop names in §3" now names §1 here, and the pauses
  outside a loop are the steps no loop inserts (§8); "committed and pushed as it finishes" waits,
  for a round's two reviewers, until both have ended (§5); "copies its agent and model from the step
  of its kind before it" does not hold for a Review step, which copies from the run's pick for its
  role, journey or second (§4).
- **ADR-008 §5:** "for one of the reasons in §4" also allows the pauses outside a loop (§8), and
  "with one question" becomes one question per reason: per reviewer when both reviewers of a round
  flag (§5), and per reason when several fall between the same two steps (§8).
- **ADR-008 §6:** the thread is handed to the journey reviewer and to each Fix, not to the second
  reviewer (§4).
- **ADR-008's addendum of 2026-09-25:** "a Decide step is an Approve step with a loop" also covers
  the pauses outside a loop, which have none (§8).
- **ADR-009 §6 and its addendum of 2026-09-28:** a step's origin is `Workflow`, `ReviewLoop` or
  `LandLoop`, and a mark for each pause outside a loop; a step added for a failing Check is its
  loop's, and `CheckLoop` is no longer written (§1, §8).
- **ADR-004's addendum of 2026-09-22**, the layer the system fixes, gains the review block: a Check
  and a Review come only together, as one block, at most one per workflow, in the Review stage, in
  the order §1 sets. A person places the block or leaves it out (§1).
- **ADR-010 §1**, "their meanings do not change": a finding now has three buckets, and §2 says what
  the verdicts mean with them. **ADR-010 §8**, the Check's planned button: a Check presses each
  failure as a finding (§1).
- **ADR-001 §6**, sub-steps run one at a time: the reviewers of one round run side by side (§5).
- **ADR-006 §7**, "a review round is a step": a round's reviews are its reviewers' steps, one or two.
- **`STEP_MOVES_SPEC.md`** §1 ("at most one step of a run is ever `Failed`, `Interrupted`,
  `Cancelled` or `Paused`") and §2's start rule: a round's two reviewers start together and may
  end in such a state together (§5). §2's "`Pause` and `Resume` are refused on any step that is not
  a loop's own Decide step" also allows the pauses outside a loop (§8). §3's "the starting point is
  where a retry goes back to" does not hold for a reviewer of a two-reviewer round, which goes back
  to the round's last commit (§5). The spec describes the code, so its text changes with the card
  that builds each.
- **`VISION.md`, addenda of 2026-09-24 and 2026-10-04:** a run is asked between two steps where a
  loop pauses, *or at a pause outside a loop* (§8); and what a person sets may be a pick among
  levels fixed in code, not only a quantity (§3). **Its addendum of 2026-09-14:** "the person edits
  which steps a run has and in what order" holds with the review block as one piece (§1).

It **keeps**:

- the person's list is a line with no conditions; the loops are the tool's own, fixed in code, and
  each is a form that is never read from settings (ADR-004, ADR-008 §1,
  #268). A level is a form too: a person picks one, never writes one;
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
| **Review**, the review block's loop | Review stage | while its Check fails, a Fix and the Check again; once it passes, review rounds to the sign-off, each after the first with a Fix before it; after a sign-off with a Fix since the Check last passed, the Check again | the level's sign-off is reached (§4) and the Check passes on the code signed off, with nothing changed since | a flag; no progress for the level's number of rounds (§6); its Check says `BLOCKED` |
| **Land**, the merge-conflict loop | Delivery, before Land | a Resolve for a conflict, a Fix for a failing Check, then the Check again; under Exhaustive, one review of what it changed (§10) | the trial merge is clean and the Check after the last change passes | a flag; the same files conflict again, or its Check's failures without progress (§6); the Check says `BLOCKED` |

- **There is no check loop.** A Check only reports: it runs the build and the tests and presses each
  failure as a Must fix finding. It never edits. A failure is named by the failing test, or for a
  build error by its file and error code; a FAIL with no failure pressed counts as one unnamed
  failure. The press is the source (ADR-010); #101, the tool running the checks itself, may replace
  it later.
- **Review and test are one sealed block** (the owner, 2026-10-13: "encapsulate, and not let users
  change this, since it's quite involved as a mechanism"). A person places the block in a workflow or
  leaves it out, but never places a Check or a Review on its own, never splits the block and never
  reorders it. A workflow holds at most one, in the Review stage. Stored, it is a Check followed by a
  Review, the two steps the workflow places; its loop adds the rest. The default workflow is Prepare,
  Plan, Edit, the block, Land. How the workflow page shows the block is its card's to design. A
  Review in the plan-review stage, before any Edit, reviews the plan rather than the change: it is
  not part of the block, and stays as it is today, with no loop and the run's Reviewing pick, the
  journey reviewer's.
- **Inside the block, in this order** (the owner's, 2026-10-13):
  1. **Tests first.** The Check runs. While it fails, the loop adds a Fix answering its failures,
     then the Check again, with no review between them.
  2. **Then reviews.** Once the Check passes, the reviewers review, round by round, to the level's
     sign-off (§4). Their first review covers the whole change, every test Fix included: one review,
     not one for each Fix.
  3. **Tests again, if the reviews changed the code.** When a Fix came after the Check last passed,
     the Check runs again on the code signed off. If it fails, the block goes back to 1, and then 2
     reviews the new test Fixes.
  4. **Done** when the Check passes on code the reviewers signed off, with nothing changed between.
     The writer reads this so that a sign-off with no Fix since the Check last passed needs no
     second Check.
- **Why a test Fix is tested before it is reviewed** (the writer's reasoning for the owner's order):
  a Fix done badly in a way the tests catch is caught by the cheaper step, before reviewers are paid
  to read it; a Fix done badly in a way the tests miss, such as one that deletes the failing test, is
  caught by the review that always comes after it. Either way no Fix of the block reaches the pull
  request untested or unreviewed. A review Fix is tested once, at the sign-off, rather than after
  every round, because a test run can take minutes.
- **Continue without resolution ends the part it was asked in, tests or reviews, and the block
  never goes back to that part.** It may be asked at the loop's own decision (no progress, a flag,
  `BLOCKED`) or at the cost ceiling's pause before a step the loop added (§7).
  - **Asked during the tests:** their failures stay open and are named under "Continued without a
    passing check" (§10), and so are the review Fixes after them, which no Check tests. The block
    goes on to its reviews, unless they ended without resolution, and ends at their sign-off
    without running the Check again. So the change is still reviewed. Those failures are no longer
    fixed or counted (§4, §6).
  - **Asked during the reviews:** their open findings are named under "Continued with open
    findings". The block goes on to its Check, unless the tests ended without resolution, if a Fix
    came after the Check last passed, fixes until it passes, and ends; those test Fixes reach the pull request
    unreviewed and are named under "Changed after the last review".
  - **Once both parts have ended without resolution,** the block ends.
- **A workflow saved before the block** is read as holding it: every Check, and every Review outside
  the plan-review stage, wherever they sit, become one block in the Review stage. One that held only
  a Review or only a Check gains the other, so a person who left out tests or reviews gets both;
  extra Reviews or Checks are dropped. The workflow page shows the result before the next run. **A
  run already started** keeps its stored list (ADR-004, addendum of 2026-09-27): its steps' order
  and its check-loop steps finish under the rules it started with, so that code stays until no
  stored run needs it. *(Narrowed 2026-10-23 by the addendum of that date: the condition is met and
  the code is deleted.)* The level (§3) and the count (§6) apply to it as those sections say.
- **The Land loop is its own loop, apart from the review** (the owner's answer, 2026-10-13). The
  review journey runs wholly in the Review stage (decision 4); a merge conflict can only arise at
  Delivery, so it is handled there, by its own rules. Its Resolve opens the merge and edits the
  conflicted files and nothing else. The loop adds a Check after each Resolve and each Fix, as it
  does today, and answers a failing one with its own Fix, which edits what the failures need. Each
  is marked as what it is, so a Fix never runs as a Resolve. The Land loop has no review below Exhaustive, so what its Resolves and Fixes change is
  named in the pull request (§10).
- **A failure the base branch already has** is a Must fix like any other: the Check calls FAIL
  whatever the change touched. A Fix may answer one that lies outside the card "not fixed", with
  why; it stays open, so the loop pauses and the person decides. *(Changed 2026-10-20, addendum
  of that date: a "not fixed" answer leaves the failure open without pausing; the loop's bound
  pauses it.)* **`BLOCKED`**, the Check's third
  answer, is for something outside the code that stops the build or the tests from running at all,
  and pauses at once, with no Fix (#173).
- **The cost ceiling and the conflict judge pause any of them,** and the steps between them too
  (§7, §8, ADR-014).
- **The review loop starts at the block's Check,** the first step the workflow places in it, and
  replaces the loop that starts at a Review step today (ADR-008 §7).
- **The review loop ends on a signed-off review and a passing Check,** so no Fix of it reaches the
  pull request untested or unreviewed, unless a person or the cost ceiling ends it there (§7, §10).
- **The Land merge is git's.** The trial merge runs on the machine and is always aborted; the merge
  is open only inside a Resolve (#167).
- **Every step a loop adds carries that loop and its round** (ADR-008, addendum of 2026-09-25), the
  Land loop's review steps included.

### 2. A finding has three buckets, and the verdict says which is the worst

A reviewer sorts every finding into one of three buckets:

- **Must fix:** wrong, or missing something the card requires. A change that breaks something that
  worked is always Must fix, and so is every failure a Check reports.
- **Optional:** worth fixing. The change is right without it, and better with it.
- **Nit:** minor, such as wording, naming or layout.

**Every finding cites code**, whatever its bucket: the file and line, and the card line it breaks
or the behaviour that goes wrong; a Check's failure cites the test or command that failed. So does
a Fix's "not fixed, because".

The verdict keeps its three words, and now says which bucket is the worst one with anything in it:

- **REVISE:** at least one Must fix.
- **MINOR:** no Must fix, at least one Optional.
- **PASS:** no Must fix and no Optional. Nits may remain.

**The verdict no longer ends the loop on its own.** What ends the reviews is the level's: the
buckets the level fixes are empty of each reviewer's own findings (§3), for every reviewer the round
has; then the block's Check must pass on the code signed off (§1). The verdict is still pressed
(ADR-010) and still shown, on the board and in the pull request.

### 3. A strictness level is a row fixed in code

| | **Exhaustive** | **Strict** | **Balanced** (default) | **Lenient** | **Minimal** |
| --- | --- | --- | --- | --- | --- |
| **What gets fixed** | Must fix, Optional and Nit. Only what is out of scope or impossible to carry out is left, with why | Must fix and Optional; Nits may be left | Must fix and Optional; Nits may be left | Must fix only | Must fix only |
| **Reviewers before the sign-off** | 1 for the first 2 reviews, then 2 | 1 for the first 3 reviews, then 2 | 1 | 1 | 1 |
| **Sign-off** | 2 reviewers agree | 2 reviewers agree | 2 reviewers agree | 2 reviewers agree | the one reviewer finds no Must fix |
| **Rounds without progress before a pause** | 3 | 2 | 1 | 1 | 1 |
| **What the Land loop changes, which no review sees** | reviewed once (§10) | named in the pull request (§10) | named | named | named |

- **A level is a form, like a loop's:** plain data in code. A person picks one by name and never
  writes one, so a new level is a new row added by a card and a record. A level chooses among
  shapes fixed in code (one reviewer or two, a review at Land or none); it never lets a person shape
  a loop.
- **The pick is made in the Run choices,** beside the agent, the model and the effort, and the
  default for new runs is in Settings. The picked name is stored on the run. **The level and the
  three picks (writer, journey reviewer, second reviewer) are fixed for the run's life:** set at the
  start, they never change at a decision, a restart or a Retry. A run stored before levels existed
  reads as Minimal, the closest to today's behaviour: one reviewer, Must fix only. New runs default
  to Balanced.
  *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: the default for new runs is the active
  profile's, which a person may override for their own runs.)*
- **The cost ceiling is not a column.** It is one setting for every level (§7).

### 4. The review journey: rounds, the second reviewer, and the sign-off

- **A round is a Fix and the step or steps after it:** in a test round, the Check again; in a
  review round, the reviews. The block's first round is the Check the workflow placed. Each time the
  Check passes and reviews begin, the first review round has no Fix before it: the Review the
  workflow placed the first time, a Review the loop adds after a return to the tests. The Check that runs
  after a sign-off belongs to the sign-off round. A level's "first 3 reviews" are counted by reviews,
  the workflow's Review first, and test rounds do not count; the stored round numbers, which test
  rounds also use, are not that count.
- **The journey reviewer reviews every round,** a fresh session each time. It is the run's existing
  Reviewing choice: by default the other agent from the writer (#163).
- **The second reviewer is a different model from the journey reviewer.** It is a third pick in the
  Run choices, preselected, with its own agent, model and effort, stored on the run. When no other
  model can run, it is a fresh session of the same one, which the owner's house review rules allow
  ("a separate session counts as another agent"; KnowledgeNetworkThesisDemo's `AGENTS.md`).
  *(Changed 2026-10-14 by PR #445: this repository's own `AGENTS.md` now holds those rules.)* Two
  reviewers are never two copies of one reviewer while another model can run.

  *(Narrowed 2026-10-23 by #609: the second reviewer is preselected on a different model. A person may
  choose the same agent and model as the journey reviewer, which `AGENTS.md` rule 1 counts as another
  reviewer, since a separate session is another agent. The Review step's recorded role, not the
  model, tells the two apart.)*
- **Each Review step records which of the two it is, and takes its agent, model and effort from the
  run's pick for that role,** never from the step before it, so the journey reviewer never inherits
  the second reviewer's model.
- **The second reviewer gets a summary of the history, not the history:** the card, the change,
  and the ledger's findings so far, each with its answer: fixed, or not fixed and why. It does not
  get the thread of earlier replies. Its job is the owner's own rule for a reviewer: check every
  answer against the new code, never against the reply. A fully cold reviewer re-raises settled
  points, and one handed the whole thread tends to agree with it (`REVIEW_EXPANSION_RESEARCH.md`,
  false consensus). The owner kept the summary on 2026-10-13: "the 2nd viewer can just get
  summarized history, unless it adds tangible benefit for full context, which means extra cost".
- **Every reviewer is handed the open findings with their IDs,** the journey reviewer beside its
  thread. So that the count (§6) is one list:
  - a reviewer answers each open finding it raised, by press: still open, fixed, or dropped with
    the reason it accepted;
  - a problem raised again names its existing ID; a new ID is for a new problem only;
  - when two reviewers raise the same problem, the Fix answers one as a duplicate of the other, by
    press, and the tool merges them; until then both count;
  - a Check's failures are answered by the Fix; one it answered "fixed" leaves the count until a
    Check reports it again. The next Check closes the failures it no longer reports, and reopens one
    it reports again by the same name.
- **A round with two reviewers:**
  1. both review, each its own Review step, side by side (§5);
  2. one Fix answers both lists together;
  3. both review again.
- **An objection stands until it is fixed, or until the reviewer that raised it accepts the Fix's
  code-cited reason**, by marking it dropped in the ledger. There is no vote, and neither reviewer
  overrules the other.
- **The sign-off.** Every level but Minimal ends its reviews with both reviewers clean in the same
  round, clean meaning none of the reviewer's own findings open in the level's buckets. When the
  journey reviewer alone comes back clean, the next round is a sign-off round with no Fix before it:
  the second reviewer reviews the same code, and the journey reviewer's clean review counts for that
  round rather than being run again. If the second reviewer is clean too, the reviews are done. If
  not, one Fix answers it, and from then on every round has both, until both are clean. Minimal's
  reviews are done when its one reviewer finds no Must fix. Then the Check runs again, if a Fix came
  after it last passed (§1).
- **Test Fixes made after a sign-off are reviewed by both reviewers,** at every level but Minimal:
  once the Check passes again, the next review round has both, and is signed off when both are
  clean. The Check runs again only if a Fix came after it last passed (§1).
- **Strict and Exhaustive bring the second reviewer in earlier,** from the 4th and the 3rd review,
  whether or not anything is clean yet; from then on every round has both.
- **A Fix fixes what the level fixes** in the lists it answers, and may leave the rest: under
  Exhaustive that is every bucket, Nits included. A Check's failures are always among what it fixes
  (§1 says when one may be left), except those of a tests part that ended without resolution, which
  are named instead (§1). Whatever the person named at a decision is fixed too, whatever its
  bucket (#356). It answers every finding it leaves in a fixed bucket with "not fixed" and the
  code-cited reason.
- **The thread** (ADR-008, addendum of 2026-09-30) stays for the journey reviewer and for each Fix:
  every earlier Review, Fix, Check and decision of the loop, oldest first, final replies only, with
  its ceiling. It is history, not orders: a Fix fixes the lists it answers.
- **A review pauses for a flag from any reviewer or Fix,** from the fixed list of categories
  (`conflict`, `scope`, `ambiguous`, `test-contract`, `adr`, `risky`, `unverifiable`), or for no
  progress (§6). A scope observation that does not block goes into the pull request's description
  under "Noticed outside this card's scope"; the tool files nothing.

### 5. The two reviewers of a round run side by side

This reverses "one after another, never at the same time" (ADR-008's addendum of 2026-10-12, point 4; what became of it is the addendum of 2026-10-13), and is a
decision rather than a setting, as ADR-001 §6 requires.

- **Only steps that read.** ADR-001 §6's reason against steps side by side, separate working copies
  and a merge, does not arise: a reviewer is told never to edit, and the tool writes nothing of its
  own while either runs: no record, no cost row, no ledger row, no post and no change to the pull
  request's description. Every step that edits (Edit, Fix, Resolve) still runs alone, and so does
  the Check. Only the Review steps of one round run together.
- **Starting.** The second Review step of a round starts with the first, as an exception to "a step
  starts once every step before it has ended" (`STEP_MOVES_SPEC.md` §2).
- **Ending: both are recorded together.** A reviewer that has ended keeps what it said, what it
  pressed (its verdict and its findings) and what it cost in memory, and is still `Running` in the
  record, until its partner ends too. Then the tool writes and commits the two words files one after
  the other, in list order, and after that records both endings (succeeded, failed or interrupted),
  their findings, their costs and the round's decision in one write
  (one decision, one write, #194). So two commits never race, and no step is ever recorded
  `Succeeded` without its words committed. A failed reviewer commits as any failed step does
  (ADR-001 §7).
- **Neither sees the other's words.** While a reviewer runs, nothing of its partner's from the same
  round reaches it:
  - it is handed the words of the Fixes since the reviews last ran, test Fixes included; when there
    are none, as in a sign-off round, the last Fix, or the Edit if there was none. Never its
    partner's, though its partner is the agent step just before it in
    the list;
  - its partner's words file is not in the working copy: on a Retry, and in the one-after-the-other
    stopgap below, the tool moves it aside before the reviewer starts and puts it back once the
    reviewer has ended;
  - the run's record file in the working copy leaves out its partner's ending, verdict included,
    until both are recorded.
- **The run's state.** While either reviewer runs, the run is `Working`. Once both are recorded, the
  run's state is that of its first step, in list order, that it cannot move past; the two may both
  hold such a state.
- **The round is judged only when both have succeeded.**
  - **When one does not succeed,** whether it failed, went silent or ran out of the account's
    allowance, the other runs to its end; both are recorded, and the run is `Failed`. A flag the
    other raised waits in its words file. Retry runs again only the reviewers that did not succeed,
    from the round's last commit, with the partner's words moved aside as above: neither reviewer
    edits code, so that is the code both reviewed. This narrows `STEP_MOVES_SPEC.md` §3, where a
    retry goes back to the step's own starting point. Once both have succeeded, the round is judged,
    flags included.
  - **A person's Cancel** cancels both.
  - **When the tool stops** while either runs, both are `Interrupted`, including one that had ended
    but was not yet recorded, and both run again on Retry. What the finished one said is lost; that
    is the cost of one write.
- **Flags.** A flag pauses only once both have ended, never while the other runs. **One decision per
  round**, carrying each reviewer's question, one each, side by side; the person answers once, and
  the answer applies to the round as a single reviewer's flag decision does today. This narrows
  ADR-008 §5's "with one question" to one question per reviewer. *(Narrowed 2026-10-14 by
  ADR-014's addendum of that date: a question the answer leaves unanswered is asked again.)*
- **A step that only reads, but changed files anyway:** when a Review, a Check or a conflict judge
  session has ended (for two reviewers, once both have), the tool looks at the working copy. Any file
  other than the words files that changed is committed apart, as left by that step, or by that round
  when two reviewers ran, and named in the pull request until a later review has seen it (§10). The
  conflict judge records it (ADR-014, `reader-edited`).
- **Until this is built**, the two reviewers of a round run one after the other under the same rules
  for judging the round, one flag decision included. The one that runs second is handed the ledger
  as it stood when the round began, and never has its partner's words in the working copy; when the
  first does not succeed, the second still runs. *(Narrowed by the addendum of 2026-10-22: until
  #417, a reviewer that does not succeed stops the run, and the second does not run.)*

### 6. What stops a loop: progress, not a count

- **A loop counts its open findings:** every open finding, old and new, in the buckets the level
  fixes, from the ledger. Under Balanced and Strict that is Must fix and Optional; under Lenient and
  Minimal, Must fix; under Exhaustive, all three. A Check's failures are Must fix, so they count at
  every level, except one a Fix has answered "fixed" and no Check has reported since (§4), and those of a tests part that ended without resolution
  (§1). With two
  reviewers it is both lists, merged.
- **A round's count is taken once it has ended:** after its Check in a test round, and after its
  reviews in a review round.
- **A round makes progress only when its count is a new low:** lower than every count since the
  count last started. This is the owner's "a new low since the loop last paused". Any other round is
  a round without progress, so a count that goes 5, 6, 5, 6 makes no progress after it first
  reaches 5, and a Fix that closes three findings while the review after it finds three new ones
  makes none either.
- **The count starts again,** forgetting its low:
  - after every pause between the loop's steps that the person answers with Continue with feedback:
    the loop's own, the cost ceiling's or the conflict judge's (§8). The owner said "since the loop
    last paused"; the writer reads a pause outside a loop that falls between the loop's steps as the
    loop pausing; *(Narrowed 2026-10-14 by ADR-014's addendum of that date: not after a pause
    asked again, nor after one that carried only held locked files.)*
  - at the loop's start, its first Check; each time the block moves from its tests to its reviews
    or back; at the first round in which the second reviewer reviews; and in the Land loop at
    every Resolve: what they find is new eyes, tests on newly reviewed code, or a new merge, not a
    step back. So the tests and the reviews each measure their own progress, and a block whose
    tests and reviews keep undoing each other is caught by the cost ceiling, the conflict judge
    (ADR-014, `back-and-forth`) or the person, as a loop that keeps finding new lows is.

  The round that starts it sets the new low, and is not a round without progress; nor is a round
  that ends the loop.
- **The level says how many rounds without progress in a row come before a pause.** A new low sets
  that number back to none, and so does every start of the count.
- **The Land loop counts its Check's failures the same way,** with a patience of 1 at every level.
  It also pauses at the first repeated conflict: a trial merge after a Resolve that names any file
  the trial before that Resolve also named. Git names them. A Resolve that leaves conflict markers
  fails its own step, so a repeat means the base branch moved again and touched the same files: the
  pause says that the base keeps changing under the run, not that the Resolve is stuck.
- **The numbers stay until each measure and the cost ceiling are built.** Today the review loop
  pauses after five Fixes (`Workflow.DefaultMaxFixes`, on the default workflow's Review step), and
  the check and Land loops after three (`LoopRules`). Inside the block, until then, test Fixes keep
  the check loop's three in a row and review Fixes the five, counted across the whole block. Each goes when the measure that replaces it is
  built **and** the cost ceiling (§7) is built, and not before: once they go, a loop that keeps
  finding new lows one finding at a time is stopped only by the ceiling, the conflict judge or the
  person.
  *(Changed 2026-10-13 by the owner: the numbers stay, as the person's settings. A measure or the
  cost ceiling, once built, may stop a loop sooner; neither replaces them. The addendum of that date
  on loop limits.)*
  *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: the numbers have a team default in the
  profile, which a person may override.)*
  *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; the numbers stay as the
  person's settings, and no cost ceiling is to be built.)*
- **`(again)`.** Today a review marks a Must fix that repeats one raised anywhere in the thread
  with `(again)`, and the loop pauses at once. It keeps doing so until the count is built. From
  then, a repeated finding is an open finding in the count, and the level's patience decides.
- **Runs already stored when these are built.** A run stored before the count is built starts its
  count afresh at its first review after the upgrade. A run that already holds check-loop steps when
  the check loop goes finishes them under the old rules. *(Narrowed 2026-10-23 by the addendum of
  that date: the condition is met and the code is deleted.)*

### 7. The cost ceiling pauses between steps, outside any loop

*(Parked 2026-10-13 by the owner: cost is an epic of its own, and this section waits for it. See
the addendum of that date on the cost ceiling.)*

*(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date withdraws this section and
the parking of it. Cost is reported, never acted on.)*

- **One amount, set in Settings, for every level.** The default is not picked yet: it is set from
  a couple of weeks of real runs once the always-kept total exists. Only two runs with costs were
  on record on 2026-10-13, $2.74 and $3.79.
- **It is checked between two steps only,** before an agent's step starts. A step may end past the
  ceiling; no step is ever cut off for cost. **A Retry is the person's own go-ahead:** a retried step
  starts without a ceiling check. The conflict judge's sessions are not steps and are never held
  back, but their cost counts (ADR-014).
- **It pauses the run, and never fails it.** The pause is a pause outside a loop (§8), marked as the
  cost ceiling's, so it carries no loop and no round. It sits directly before the agent step it
  held back.
- **Both Continues grant another ceiling's worth:** the run may then spend up to what it had spent at
  the pause plus the ceiling, so a step that went past the ceiling is not charged twice.
  - **Continue with feedback** carries the words to every later agent step and goes on. It starts
    again the count of the loop whose round it follows or whose step it holds back, if there is
    one (§6).
  - **Continue without resolution** ends a loop only when the step it held back is one that loop
    added, as that loop's own decision would: in the review block, the part that step belongs to
    ends and the block goes on to its other part (§1); outside the block, the loop ends and the run
    goes on toward Land. The pull request
    names what was left, whichever step was held back, under the headings in §10.
  - **A step the workflow placed is never skipped by it.** Before the workflow's own Review or Check,
    or any step outside a loop, Continue without resolution is the same as Continue with feedback
    with no words, so every change is still reviewed and checked at least once.
- **The figures are what the agents report:** Claude Code's `total_cost_usd`, and opencode's
  per-step `cost`, summed. On a subscription they are what the API would charge, a measure of use
  rather than a bill. A step that reported no figure counts as nothing. **The run's page shows how
  many steps reported no figure,** and so does a cost decision, so a ceiling that cannot hold is
  seen before it is needed.
- **The total is kept always.** Today a step's cost is stored only while
  `Diagnostics:RecordRunActivity` is on: on under Development, which `start.cmd` uses, and off in
  the shipped settings. A total that does not depend on that switch is built before the ceiling.
  Each step's spend is also to go into its commit (ADR-011 §6), so it outlives the local record;
  that is #313, not built yet.

### 8. A pause is a decision, with three choices

- **A pause is a decision step the tool adds** (a step of the Approve kind named Decide). The run
  waits as at a gate: nothing is alive, the board is not moved, and the run's page shows why.
- **Two pauses belong to no loop,** and carry no loop and no round, each with a mark of its own:
  the cost ceiling's (§7) and the conflict judge's question (ADR-014). *(The cost ceiling's is
  parked, 2026-10-13: the addendum of that date on the cost ceiling.)* Every other pause is a loop's
  own. A Check is always in a loop, since a person never places one outside the review block (§1).
  *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; there is one pause outside a
  loop, the conflict judge's.)*
  *(Narrowed 2026-10-13 by ADR-010's addendum on locked files: a third decision belongs to no loop,
  after a step whose commit held locked files. Its choices are Allow, Drop and Pause run, and it is
  never one of the reasons below: it comes first and alone, directly after the step.)*
  *(Changed 2026-10-14 by ADR-014's addendum of that date: there is no separate locked-files
  decision. Each held file is one more reason in the one decision below, at the conflict judge's
  next moment, and a decision that leaves a question unanswered is asked again.)*
- **One decision between two steps.** When more than one reason to ask falls between the same two
  steps (a loop's own decision, a pause outside a loop), the tool adds one decision carrying each
  reason; the person answers once, and the answer does for each reason what that reason's own
  decision would. The decision carries the loop and round of the loop's own reason when it has one,
  and the mark of each pause outside a loop among its reasons; the answer is handed to each in turn,
  the loop's first.
- **Its three choices:**
  - **Continue with feedback:** another round, or another ceiling's worth, with the person's words.
    The words reach every later agent step (#153).
    *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; "or another ceiling's
    worth" is withdrawn, so it is another round with the person's words.)*
  - **Continue without resolution:** the loop ends with the problem open, and the pull request's
    description says what was left, under the headings in §10. In the review block it ends the part
    it was asked in, tests or reviews (§1).
  - **Pause run:** the run rests, still live and not ended. Nothing is cancelled; the draft pull
    request stays open. Resume brings the three choices back; Cancel ends the run.
- **The machine never answers a decision,** and the card is never edited at one. To change what the
  card asks, pause the run, cancel it, edit the card and start a new run.

### 9. Reviews are posted on the pull request, as copies

- **The review journey runs wholly in the Review stage,** with the draft pull request open (#144).
  There is no new stage and nothing after Land. The Land loop's review under Exhaustive (§10)
  belongs to the Land loop, not to the journey, and is the one review in Delivery.
- **The tool posts each review on the draft pull request as line comments** once its step is
  recorded (for two reviewers side by side, after the round's one write, §5), while the run goes
  on, signed `<model>-<effort>`. The words are the step's words file. *(Changed 2026-10-14 by
  the addendum of that date on posting reviews: one comment for the whole run, posted once Land
  has published, with no line comments; each review's words are linked from it.)*
- **Where each finding sits** is the posting card's to settle with #213. The proposal, not yet
  accepted, is the line the finding's own press names, never a file and line read out of the prose.
  A finding with no line, or with a line outside the pull request's changes, goes in the review's
  body, since GitHub places line comments only on changed lines. *(Changed 2026-10-14 by the
  addendum of that date on posting reviews: each finding is a row of the comment's table, linked
  to the file and line its own press names, so no line has to be a changed one.)*
- **A post that fails does not fail the run.** It is logged and the run goes on; the pull request's
  description still carries the review (#100). A Review run again by Retry posts again.
  *(Changed 2026-10-14 by the addendum of that date on posting reviews: a failed post holds up
  nothing and is not tried again, and a Retry posts nothing of its own.)*
- **It posts under the person's own forge sign-in,** because the tool has no identity of its own
  (ADR-012 §1). GitHub does not let a pull request's author approve it or request changes on it, so
  the tool never does either, and GitHub's review state is never used.
- **Open objections live in the tool's own record**, the findings ledger, and are never read back
  from GitHub (#147 stays parked).
- **The owner still merges.**

### 10. What reaches the pull request unreviewed, and how it is named

"Reviewed to agreement" is the aim, not a promise (owner, 2026-10-12). Every change the review block
makes is tested and reviewed, a test Fix included (§1). These reach the pull request without a
review after them:

1. a Resolve or a Land-loop Fix, in Delivery, unless the Land loop's review under Exhaustive covered
   it;
2. a Fix of the review block whose review a cost pause's Continue without resolution held back, or
   a test Fix made after the reviews ended without resolution (§1, §7);
3. whatever a person let through with Continue without resolution, at a loop's own decision or a
   pause outside a loop;
4. a file that a Review, a Check or a conflict judge session changed, which the tool commits apart
   (§5), unless a later review saw it.

*(Narrowed 2026-10-14 by ADR-014's addendum of that date: a fifth, a held locked file the person
Dropped after the last review, under "Changed after the last review"; and a reviewer's question
left open when the person ends a pause's asking goes under "Continued with open findings".)*

**The pull request's description names every one of them, at every level,** so the owner knows what
to read before merging. Today it names only the third kind. The headings:

| What was left | Heading |
| --- | --- |
| A Resolve or a Land-loop Fix that no review saw after it, or a held-back Land-loop review | Changed after the last review |
| A Fix of the review block whose review was held back, or a test Fix made after the reviews ended without resolution | Changed after the last review |
| A file a Review, a Check or a judge session changed | Changed after the last review |
| A review loop ended with its reviewers' findings open: at its own decision, or a held-back Fix or sign-off review, or a held-back Fix of the Land loop's review | Continued with open findings |
| A Check that did not pass: `BLOCKED`, no progress, a held-back Check, or a held-back Fix that was to answer a failing Check (in either loop); and the review Fixes after it, which no Check tested | Continued without a passing check |
| A conflict still open: at the Land loop's decision, or a held-back Resolve | Landed with a conflict |
| A question the conflict judge asked, and the answer | Raised by the conflict judge (ADR-014) |

**Under Exhaustive, the Land loop reviews what it changed, once:**

- **When:** once, when the Land loop ends with a clean trial merge and a passing Check after at
  least one Resolve or Fix. The one review covers every Resolve and Fix the loop made.
- **Who and what:** both sign-off reviewers, side by side (§5), handed the card, the change those
  steps made, and what those steps said.
- **Whose steps:** the Land loop's. Its Review steps, its Fix and its Check carry the Land loop and
  its next round, and the Land loop's form owns them, so its flags are read (today a Review in
  Delivery is no loop's; the card changes which steps the form owns). Its Fix is marked as a Fix, so
  it runs without opening a merge.
- **Then:** a review that finds nothing in Exhaustive's buckets moves on. One that finds something
  gets one Fix answering both lists, then a Check, then the trial merge, as every arrival at Land
  has. **Nothing after that is reviewed again;** whatever changes after it is named.
- **Flags:** a flag in this review pauses it. Continue with feedback means a Fix, then a Check, with
  no second review; Continue without resolution is named under "Continued with open findings".
- **What is named:** the Resolves and Fixes the review covered are no longer named; only what came
  after it is.
- **The cost ceiling and the conflict judge** pause this review as they pause any step.

## Built today, and what waits

| Rule | Today, on `main` at `3e834d2` | Waits on |
| --- | --- | --- |
| The loops and their decisions (§1, §8) | review, check and Land loops, ending on fixed numbers | — |
| The verdict is pressed (§2) | read from the reply: its first line, or a line of its own before the findings | #251 |
| Three buckets (§2) | two: Must fix and Optional | #414 |
| Findings with IDs, buckets and answers (§4) | the thread, as text | #213 |
| The review block, tests first; a Check only reports and its failures are findings; the Land loop's Fix told from a Resolve (§1, §6) | Review and Check placed apart, in any order; a check loop; the Check may fix the change itself ("You may fix a mistake in the change"), then a Fix and a Check, three times | #420, to be rewritten and perhaps split, after #213, #251 and #414 |
| Levels and the pick (§3) | none; one reviewer, ends on PASS or MINOR | #415, after #251, #414 and #201 |
| Exhaustive, which fixes Nits (§3) | — | #418, as below |
| The second reviewer and the sign-off (§4) | one reviewer per round | #416, after #213 and #415 |
| Reviewers side by side (§5) | one step at a time | #417, after #416 |
| Progress, not five Fixes (§6) | five Fixes, and `(again)` | #418, after #213, #415 and #416; the five Fixes go only once #412 is built |
| The Land loop's repeat and its count (§6) | three Resolves | #419, to be rewritten, after #420; the three go only once #412 is built |
| An always-kept cost total (§7) | only while a diagnostics switch is on | #411 |
| The cost ceiling (§7) | none | #412, after #411, #413 and the default amount |
| Reviews posted as line comments (§9) | in the description only (#100) | #421, after #213 and #201 |
| Unreviewed changes named, and a reader's edits committed apart (§5, §10) | only the third kind; a reader's edit is swept into the next step's commit | #413 |
| The Land loop's review under Exhaustive (§10) | — | #422, to be rewritten, after #418, #417, #419, #420 and #413. *(Changed 2026-10-31 by #422: both sign-off reviewers read the Land loop's change once, before Land, and one Fix and Check answer them.)* |
| The conflict judge (ADR-014) | none | ADR-014's cards |

*(Changed 2026-10-14 by the addendum of that date on posting reviews: the posting row is one
comment once the run has published, built by #421 after #213, #416 and #201; the conflict judge's
paragraph is built by whichever of #421 and #432 merges second.)*

*(Changed 2026-10-20: the row for §1's block is three cards — the sealed block is #431, a Check
that only reports and presses its failures is #420, the Land loop's Fix told from a Resolve is
#419. #251, #414, #201, #213, #413, #432 and #415 have merged: the pressed verdict, the three
buckets, the effort chosen with the model, findings with IDs, a reader's edits committed apart,
the conflict judge's first card, and the levels with their pick are built.)*

*(Changed 2026-10-22 by the addendum of that date: the second reviewer and the sign-off (§4) are
built by #416, #568, #569 and #570, the two reviewers running one after the other. Reviewers side
by side (§5), and the second running when the first does not succeed, wait on #417.)*

*(Changed 2026-11-01, #552, as milestone 2 closes: every row above is built except three. The
always-kept cost total (#411) and the cost ceiling (#412) are parked with all cost work in #438.
"Progress, not five Fixes" is not built but replaced: the review loop stops only at the person's
limit, and §6's progress measure is not built (the addendum of 2026-10-28, #418). The review
block is #431, the Check that only reports #420, and the Land loop's Fix, its repeat and its
count #419. The levels are #415, and Exhaustive's Nits and the loop's pause #418. The second
reviewer is #416, #568, #569 and #570, and reviewers side by side #417. The posted comment is
#421, the Land loop's review under Exhaustive #422, and the conflict judge #432, #433 and #434.
Levels exist, so the line below no longer applies.)*

*(Changed 2026-12-09 by the owner, #859: the row "The cost ceiling (§7)" is withdrawn, and #412 is
closed as not planned. The always-kept cost total, #411, is a reporting card, not a step toward a
ceiling, so the sentence of the note above that says #411 and #412 are parked no longer holds; the
rest of that note stands.)*

Until a level exists, every run behaves as today.

## Settled while writing this record

The decisions on #328 and the owner's answers to the audit left these details open. The writer
settled them here so the cards can be written, and the owner may change any of them by an addendum.
The edge cases that are judgement calls rather than rules are the conflict judge's first list
instead (ADR-014), so how often each happens is counted rather than argued.

- **The verdict's meaning with Nits** (§2): PASS allows Nits.
- **Exhaustive needs the ledger,** since a Nit cannot be told from a verdict and the tool does not
  read the prose (ADR-010 §5).
- **The level is stored on the run,** fixed for its life with the three picks, and a run from before
  reads as Minimal, the closest to today's behaviour (§3).
- **How rounds are counted** (§4): by reviews, the workflow's own Review first.
- **The sign-off round has no Fix before it,** and the journey reviewer's clean review counts for it;
  "clean" means the reviewer's own findings (§4).
- **Who keeps a finding's ID** (§4): the reviewer that raised it answers it each round; a Fix marks a
  duplicate; a Check's failures are answered by the Fix and closed by the next Check.
- **The review block's details** (§1): at most one per workflow, in the Review stage, stored as a
  Check then a Review; a workflow saved before it reads any Review or Check as the block; a review
  Fix is tested once, at the sign-off, not after every round; a sign-off with no Fix since the Check
  last passed needs no second Check; a plan-review Review stays outside it; Continue without
  resolution ends the part it was asked in and the block goes on to the other; an old workflow
  gains the step it lacked and drops extras; a started run finishes its order and check-loop steps
  under the old rules; a tests part ended without resolution is no longer fixed or counted; test
  Fixes keep the check loop's three and review Fixes the five, across the block, until the count is
  built. The owner gave the
  block and its order; the writer set these.
- **The Land loop answers a failing Check with its own Fix,** reviewed only under Exhaustive and
  otherwise named, with a patience of 1 at every level (§1, §6). The owner made the Land loop a
  process of its own; the writer kept a failing Check there inside it rather than sending it back to
  the review.
- **A failure the base branch already has** is a Must fix that a Fix may answer "not fixed" (§1).
- **A failure is named** by its test, or by its file and error code; the source is the Check's press,
  which #101 may later replace (§1). The first version left the source to #420.
- **Test Fixes made after a sign-off are reviewed by both reviewers** (§4).
- **What starts the count again beyond the owner's "since the loop last paused"** (§6): a pause
  outside a loop between the loop's steps, read as the loop pausing; each move between the block's
  tests and its reviews; the second reviewer's first round; and each Resolve. A round that ends the
  loop is never a round without progress.
- **`(again)` stops pausing on its own once the count is built** (§6).
- **Side by side** (§5): the second reviewer starts with the first; once both end, both words files
  are committed and then both endings recorded in one write, and a tool stop loses a finished
  partner's words; a failure waits for its partner; Retry re-runs only what did not succeed, from
  the round's last commit, with its partner's words moved aside; one decision per round carries each
  reviewer's question.
- **A reader's edits are committed apart and named** (§5, §10), a judge session's included, and
  pinned on the round when two reviewers ran.
- **Neither reviewer is handed its partner's words,** by prompt, file or record (§5).
- **The ceiling never holds back a conflict judge session** (§7).
- **A combined decision's mark,** and the order its answer is handed on (§8).
- **A run that already holds check-loop steps finishes them under the old rules** (§6), so the old
  check-loop code stays until no stored run has one. *(Narrowed 2026-10-23 by the addendum of that
  date: the condition is met and the code is deleted.)*
- **The cost pause** (§7): it sits before the step it held back, never skips a step the workflow
  placed, both Continues grant another ceiling's worth from what was spent at the pause, Continue
  without resolution ends a loop only at a step that loop added, and a Retry is not checked against
  it. *(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date; there is no cost pause.)*
- **One decision between two steps** carries every reason that falls there (§8).
- **A post that fails does not fail the run,** and a Retry posts again (§9). *(Changed
  2026-10-14 by the addendum of that date on posting reviews: a Retry posts nothing of its own.)*
- **The Land loop's review under Exhaustive** (§10): once, by both sign-off reviewers, owned by the
  Land loop; a flag there is answered with a Fix and a Check, never a second review.

## Changed after the audit

An audit of the first version (four read-only agents, 2026-10-13) found gaps. The owner answered
the ones that needed a choice the same day; the writer fixed the rest, listed under "Settled while
writing" where they are choices. Nothing had been built.

**The owner's answers:**

- **Progress is "a new low since the loop last paused"** (§6), not a lower count than the round
  before. The first rule let a count that bounced, such as 5, 6, 5, 6, go round for ever under
  Strict and Exhaustive.
- **"Test failures should count as a must-fix item, therefore we will add another round to the
  loop"** (§1). The Check only reports, and the check loop is gone.
- **"The merge-conflict loop as its own loop … a different process"; "this merge conflict belongs to
  delivery stage"** (§1). Its review under Exhaustive is its own, not the review journey's, so
  decision 4, the whole journey in the Review stage, holds without exception.
- **The fixed numbers stay until the cost ceiling is built too,** and the run's page shows the steps
  that reported no cost (§6, §7).
- **A repeated conflict at Land is described as the base moving,** which is what it measures (§6).
- **A conflict judge watches each run** (ADR-014), and the edge cases that are judgement calls are
  its list.
- **Review and test are one sealed block, tests first** (§1): "encapsulate, and not let users
  change this, since it's quite involved as a mechanism", with the order "check failed -> adds fix->
  check again (passed)-> review". It replaces the first revision's rule that a Check belonged to the
  nearest Review before it, and its pause for a Check outside any loop.
- **The second reviewer keeps a summary of the history** (§4), not the whole thread: "the 2nd
  viewer can just get summarized history, unless it adds tangible benefit for full context, which
  means extra cost".

**Fixed without a choice:** a round had two definitions (§4); a Review step copied its model from the
step before, which with two reviewers is the wrong one (§4); a retried reviewer's starting point
disagreed with `STEP_MOVES_SPEC.md` §3 (§5); the picks were not fixed for the run's life (§3); one
reviewer could see the other's findings or words (§5); a reviewer stopped by silence or allowance
had no rule (§5); a Retry and the ceiling had no rule (§7); an Exhaustive Fix was not told to fix
Nits (§4); a Land-loop Fix would have run as a Resolve, and a reviewed Resolve would still have been
named (§10); the headings for what was left did not cover every held-back step (§10); a line outside
the pull request's changes cannot carry a comment (§9); an old run had no rule for the count (§6).
*(Changed 2026-10-14 by the addendum of that date on posting reviews: no finding is a line comment
any more, so a line outside the changes no longer matters.)*

## What it costs, honestly

- **Every run but Minimal reviews twice at the end,** and Strict and Exhaustive more. That is more
  sessions than today, which the cost ceiling bounds.
- **A failing Check after a sign-off costs a review round** by both reviewers, and a sign-off after a
  Fix costs a test run: the price of no untested or unreviewed fix in the Review stage. Tests and
  reviews that keep undoing each other are bounded only by the cost ceiling, the conflict judge and
  the person. In Delivery,
  the Land loop's Fix is named instead, below Exhaustive.
- **A person can no longer place a Check or a Review alone, or in another order.** A workflow that
  wants tests without reviews has no way to say so for now ("Not now"), and a saved workflow that
  left either out gains it.
- **Two steps running at once** is a new shape for the coordinator, built just before the engine
  redesign (milestone 3) replaces its walk. The owner chose to build it now. *(Changed 2026-10-16
  by the addendum of that date on the engine refactor: it is built on the refactored engine, where
  walking a run's steps is a part of its own, and the redesign comes later, in stages.)*
- **A reviewer or a Check not editing is an instruction, not a lock.** Agents run with their
  permissions bypassed, so it relies on the prompt as every review already does; the tool commits a
  stray edit apart and names it (§5), and the conflict judge records it.
- **A loop's length is still unknown at the start.** It was already; with no fixed count it has no
  upper bound but the cost ceiling, the conflict judge and the person.
- **Pauses still depend on agents,** writing a flag and pressing their findings, until each is a
  button.

## Not now

- **A verifier that can only remove a finding.** Dropped for now; it may return as an Exhaustive
  extra.
- **A level a person writes,** or a level that changes a loop beyond the shapes above.
- **A spending limit per level.**
- **Tests without reviews, or reviews without tests:** the block is both or neither.
- **Running the tests after every review round,** rather than once at the sign-off.
- **The whole thread for the second reviewer,** unless "it adds tangible benefit for full context,
  which means extra cost" (the owner, 2026-10-13); #427 is to find out.
- **Steps that edit, side by side.**
- **Replies on a posted comment's thread when a Fix answers it.** *(Changed 2026-10-14 by the
  addendum of that date on posting reviews: no finding is a comment of its own, so this no longer
  arises.)*
- **Reading other people's pull request comments back into a run** (#147, parked).
- **A limit on how long a paused run waits.**

## Addendum, 2026-10-13 — the cost ceiling is parked

*(Withdrawn 2026-12-09 by the owner, #859: the addendum of that date withdraws this one, and the
ceiling with it.)*

Decided by the owner on 2026-10-13. What a run may spend, and what happens when it reaches that
limit, is a decision that will change as runs are measured. Cost becomes an epic of its own, so §7
is parked as written: nothing in it is built, and #412 waits for that epic.

- **Kept as written, not decided:** §7, the cost ceiling's mark in §8, and every place this record
  says "the cost ceiling" pauses or bounds a run. They are read as the epic's starting point.
- **What follows from §6:** the round numbers stay, as the person's settings (the addendum of that
  date on loop limits). Nothing else in this record waits on the cost epic.
- **ADR-014 is unchanged:** a judge session's cost is still counted, and with no ceiling nothing
  holds one back.

## Addendum, 2026-10-13 — the loop limits are the person's setting

Decided by the owner on 2026-10-13. How far a run goes on its own before it asks is something a
person will want to tune, so the loops' limits become settings. Cost, once its epic is built, is
another dimension on top of them, not their replacement.

- **Three settings, under Runs:** the rounds of review before the run asks (default five,
  `Workflow.DefaultMaxFixes`), the fixes a failing Check gets (default three), and the tries at a
  merge conflict before Land asks (default three). Each is 1 or more.
  *(Narrowed 2026-10-22 by ADR-012's addendum of 2026-10-22: each has a team default in the profile,
  and the person's own setting overrides it. Today's settings become the person's override, so
  nothing changes at first.)*
- **A run keeps the limits it started with.** They are copied onto its steps when it starts, as a
  Review's, a Check's and Land's `MaxFixes`, so a setting changed later never moves the limit under
  a run already going, nor under its Retry. A run stored before the settings reads the old numbers.
  A Review its workflow gives no bound still starts no loop.
- **This changes §6:** the numbers stay. A measure of progress or the cost ceiling (§7, parked)
  may stop a loop sooner once built; neither removes the person's limit.
- **And reverses ADR-008 §7's "the rounds number in Settings goes"**, which this record had already
  replaced as a whole. A loop's shape is still the tool's: a person sets how many rounds, never
  which steps.
- **What stays:** a level (§3) is still picked by name and never written by a person. Its "rounds
  without progress" row counts something else, rounds that made no progress, and stays fixed in
  code. When the check loop goes (§1), the review block's test Fixes take the Check setting and its
  review Fixes the review setting, as §6 has them take today's numbers.

## Addendum, 2026-10-14 — a run's reviews reach the pull request as one comment

Decided by the owner on 2026-10-14. The review of PR #442 had left 21 comments on it, about 13,000
words, and the owner asked that reviews not be posted "into the PR comment threads every turn".
The aim, in the owner's words: "reduce the amount of text without losing much information, and
keep it within the github limit", "much like compression to data management". Offered a way to do
it, that the tool builds one comment from its findings ledger, a table with links to the full
words, and that the conflict judge writes a short paragraph on top, the owner said "I think these
are good directions, let's take them". The same rule for the agents a person runs by hand is rule
2 of `AGENTS.md`. The rest is the writer's, listed at the end. It narrows §9 and "Not now" here,
and ADR-014 §1, §2 and §4. A mark stands beside each passage it changes: here in "In short", §9,
"Built today", "Settled while writing", "Fixed without a choice" and "Not now"; in ADR-014's "In
short", §1, §2, §4, "Built today" and "Settled while writing"; in ADR-008's audit table, point 5;
and in `IMPLEMENTATION_ORDER.md` and `CLAUDE.md`.

**Why this way:**

- **The full words are already kept, whole.** Each step's words file is committed on the run's
  branch (ADR-007). Land's last commit clears them from the branch's tip once it publishes (ADR-007
  §7), so the comment links to each file at the commit that recorded it. Those commits stay in the
  pull request's history, which GitHub has kept so far for every pull request, merged or closed,
  though it promises no time (ADR-011, "What GitHub keeps"). A force-push that rewrites the branch
  can lose them.
- **The short form is already kept too.** The findings ledger (#213) holds each point once, with
  its ID, its bucket, its file and line, who raised it and how it ended, however many rounds
  reworded it. A table drawn from it grows with the points found, not with the rounds.
- **What a person acts on comes from the record, not from an agent.** An agent's summary could call
  an open point fixed, or leave out the one that mattered, and nobody would notice, since the
  comment is there so that people stop reading everything. The judge's paragraph only tells what
  happened, and says it is an agent's.

### When it is posted

- **Once per run, straight after Land publishes:** once the pull request is ready for review,
  whether Land took the draft out of draft, opened it ready, or finished one it adopted (what
  publishing is: ADR-014's addendum of 2026-10-14). Nothing is posted round by round. The one
  comment covers every review of the run: the Review stage's and, under Exhaustive, the Land
  loop's (§10). A plan review, which no loop owns and which presses no findings (#213), is a
  verdict line in item 2 and a link in item 5, not rows of the table.
- **The run records the post:** that it is about to post, before it does, and then the comment's
  address, or that posting failed. A Land run again by Retry, or a restart, posts it only when no
  attempt is recorded; it never posts it twice, and never tries a failed post again. So a stop
  between the two loses the comment, and the description still carries the reviews.
- **What posts nothing:**
  - a run that never publishes: one that failed, was cancelled or was discarded, or that had
    nothing to publish, so Land closed its draft;
  - a run with no review block;
  - a run started before the findings ledger was built, whose reviews were never pressed as
    findings.
- **A held locked file holds the comment too.** Land does not publish while one is unanswered
  (ADR-014's addendum of 2026-10-14), so the comment waits with it.
- **It is a plain comment on the pull request, not a GitHub review:** no line comments, no approval
  and no request for changes. It is posted under the person's own forge sign-in, as before (§9).

### What it holds

In this order, as the closing comment of `AGENTS.md` rule 2 is laid out:

1. **What it is:** the tool's record of the reviews of this card's run, naming the card and the
   run. Then the run's level; a run stored before levels reads as Minimal (§3). Then how the
   reviews ended:
   - signed off, by both reviewers or, at Minimal, by the one;
   - or under the description's headings (§10): "Continued with open findings", or "Continued
     without a passing check".

   It points to the description for what was changed after the last review.
2. **Who reviewed:** each reviewer's `<model>-<effort>` and role, the journey reviewer or the second
   reviewer (§4), then one line per round with each reviewer's verdict. A plan review, when there
   is one, comes first, as one line with its reviewer and verdict. The Land loop's review comes
   last.
3. **The conflict judge's paragraph,** when there is one (below).
4. **A table of every finding in the ledger,** a Check's failures included, one row each:
   - its ID and its bucket;
   - who raised it, and in which round, the Land loop's marked as such;
   - where it is: a link to the file and line its own press names, at the commit its reviewer
     reviewed. A Check's failure names its test or its build error instead, and a path that is not
     in that commit is shown as text;
   - what it says: the first sentence of its words as pressed, cut at 200 characters;
   - how it ended:
     - fixed, with a link to the commit of the Fix that fixed it;
     - dropped, with the reason its reviewer accepted;
     - a duplicate of another ID;
     - left by the person;
     - still open, with the first sentence of the Fix's "not fixed" reason when it gave one;
     - or said fixed by a Fix with no review after it.

   A run whose reviews found nothing says so in place of the table.
5. **Links to the whole words:** each Review's, Fix's and Check's words file, at the commit that
   recorded it, one line per round.

- **Text copied from an agent is made safe.** The tool escapes `|` and line breaks, so a row stays
  one row. It cuts at a word, and closes a code span the cut left open. It keeps `@` and `#` from
  mentioning people or linking issues.
- **Past GitHub's limit of 65,536 characters,** the table is split at whole rows into further
  comments, posted straight after. Each says "part n of N". The first holds items 1 to 3, and the
  last holds item 5.
- **The comment is a copy.** The ledger stays the tool's record of which findings are open, and
  nothing is read back from GitHub (#147 stays parked).

### The conflict judge's paragraph

- **Which sessions write it:** each judge session at the arrival at Land that publishes (ADR-014
  §2), the one that reads the person's answer there included, already reads the whole run. When the
  run will post a comment, each is also asked for one short paragraph on how the reviews went: what
  the reviewers disagreed on and for how many rounds, what each side gave up, and what is still open
  and why. It hands it with a fifth press, `summarize_reviews`, before `done`. When a session
  presses it twice, the last counts.
- **Which one is posted:** the latest paragraph from a session that pressed `done`. A later session
  that fails, or writes none, leaves it standing.
- **When there is none,** the comment says so in one line: the run has no judge pick, it started
  before the judge existed, no session wrote one, or each that wrote one failed before `done`.
- **It is kept on the run,** with its session's record beside the steps (ADR-014 §1), so a Retry
  that does not run that session again still has it. It is not a situation: it is not written to
  the session file, and nothing counts it (ADR-014 §4).
- **It tells; it does not judge.** It is told that the table is the record, to give no finding a
  status other than the table's, and not to review the code (ADR-014, "Not now"). The tool cuts it
  at 1,500 characters and posts it as a quote, made safe as above.
- **It is signed and labelled:** the conflict judge's `<model>-<effort>`, and a line saying that an
  agent wrote it and that the table below is the tool's record.

### When a post fails

- **A post that fails does not fail the run.** Land has already published. The failure is logged
  and recorded on the run, and the post is not tried again. A part that fails stops the parts after
  it, and the parts already posted stay.
- **When the first part fails, only the description reaches the pull request,** as it does for a
  run that never publishes. The description quotes the last review (#100), and lists the findings
  left open when a person continued without resolution (#165). The earlier rounds stay in the run's
  commits.
- **A Retry posts nothing of its own.** A Review it runs again is rows of the one comment, posted
  once the run has published.

### What this changes

- **§9:** reviews are no longer posted as line comments as each step is recorded, while the run
  goes on. One comment is posted once the run publishes. Where each finding sits is settled: a
  linked row at the file and line its own press names, so no line has to be among the pull
  request's changed lines, and GitHub never refuses a whole review over one. "A Review run again
  by Retry posts again" goes.
- **"Not now":** replies on a posted comment's thread no longer arise, as no finding is a comment of
  its own.
- **ADR-014 §1, §2 and §4:** a fifth press, `summarize_reviews`; the sessions at the arrival at
  Land that publishes write the paragraph; and that press is the one not written to the session
  file.
- **Kept:**
  - the person's own sign-in;
  - the tool never approves or requests changes;
  - the comment is a copy, and the ledger is the record;
  - the description's quote of the last review (#100), which this does not shorten;
    *(Changed 2026-11-01 by #748, so that a run's reviews are read in one place, the comment, and
    not a second time in the description: once the comment is posted, the description names each
    reviewer's verdict and links the comment instead of quoting the reviews. Until then, or if the
    post failed or recorded no address, the description still quotes them, so a reader can always
    find the reviews somewhere.)*
  - the owner still merges.

### Built today, and what waits

Nothing of this is built. The description quotes the last review (#100), and nothing is posted.
#421 builds it, after the ledger (#213), each reviewer's role (#416) and a step's own effort (#201).
The judge's paragraph, its press included, is built by whichever of #421 and the judge's first card
(#432) merges second; until then the comment says that no paragraph was written.

### Settled while writing this addendum

- **When:** straight after Land publishes. Not when the Review stage ends, so that one comment also
  covers the Land loop's review under Exhaustive and is there when the owner comes to merge. Not
  just before publishing, as first written: the pull request may not exist yet, and a publish that
  then failed would leave a comment on a run that never published.
- **The post is recorded on the run,** before and after it is made, so it is posted once and a
  failed post is not tried again.
- **An old run's level** is shown as it reads, Minimal (§3).
- **What posts nothing:** a run that never publishes, one with no review block, and one started
  before the ledger.
- **A plain comment, not a GitHub review,** with each finding a linked row, not a line comment.
- **What it holds and in what order,** laid out as `AGENTS.md` rule 2's closing comment, including:
  - its endings, in the description's words;
  - a Check's failures as rows, and a plan review as a verdict line and a link;
  - the Fix's commit, and its "not fixed" reason;
  - the Fix's words among the links;
  - the 200-character and 1,500-character cuts;
  - the made-safe text;
  - the split at whole rows.
- **Links at commits,** since Land clears the words from the branch's tip.
- **The paragraph:**
  - which sessions write it and which one is posted;
  - that it is kept on the run;
  - that it is posted as a quote.
- **The description's quote of the last review stays as it is;** shortening it is a later change.
  *(Changed 2026-11-01 by #748: that later change is made. Once the comment is posted, the
  description points at it instead of quoting the reviews, because the comment already holds every
  finding with a link to the reviewer's words; on #747 the quote was about 8,100 of the
  description's 34,003 characters. A failed or unposted record leaves the quote as it is.)*
- **A Retry posts nothing of its own.**

## Addendum, 2026-10-16 — the engine refactor comes first

Decided by the owner on 2026-10-16. The engine redesign (milestone 3), as one piece of work, was
too ambitious: it is delayed until after milestone 2 and will be done in stages. Before this
record's cards that edit the run engine, an engine refactor splits the engine into parts by job,
in folders by area, and changes no behaviour (#484; `IMPLEMENTATION_ORDER.md`, "Engine refactor").

- **Nothing this record decides changes.** Only when its cards are built, and on what shape of
  engine, changes: they are read against the refactored layout before they run.
- **Two steps running at once** ("What it costs, honestly") is built on the refactored engine, not
  just before a redesign replaces the walk. A mark stands beside that passage.
- **Paths this record names** (`Runs/…`) are left as written, as at the time of the decision.

## Addendum, 2026-10-20 — a failure a Fix leaves open does not pause at once

Decided by the owner: on 2026-10-16 in #477, and confirmed on 2026-10-20 while #420 was
reviewed. §1 says a failure the base branch already has, answered "not fixed" by a Fix, "stays
open, so the loop pauses and the person decides". A flaky test failed a whole run (#477): its Fix
rightly changed nothing, and was failed for it. The owner chose to let the next Check re-run the
failure rather than pause at once.

- **A Fix after a Check may change nothing, if it says why.** "Says why" means its reply is not
  empty. Its step succeeds, and the next Check runs. A failure it answers "not fixed" stays
  open; one it leaves unanswered is recorded as a missed "not fixed" and stays open; neither
  fails the step. A Fix that changes nothing and says nothing still fails.
- **The pause comes from the loop's bound:** the fixes a failing Check gets (the addendum of
  2026-10-13 on loop limits; default three), or, in the review block once #418 is built, the
  level's rounds without progress. A failure that keeps coming back reaches it and pauses there,
  and the person decides, as §1 wants, only later.
- **It holds for every Fix after a Check:** today's check loop, the review block that replaces
  it (§1, §6; #431), and the Land loop's Fix (#419), whose patience of one pauses at the first
  Check that shows no progress.
- **What stays from §1:** every failure is a Must fix, whatever the change touched; BLOCKED
  pauses at once, with no Fix.
- **Added to §1, not changed** (#420): a Check's PASS is refused while it has pressed a failure,
  so a Check either passes or names what fails; a Fix after a Check is handed, answers and is
  held to only the Check's failures. A FAIL that names no failure is one unnamed failure, as §1
  already says; #420 stores it as a press. The Fix may still edit whatever the failures need;
  review findings still open are left for the next Review.

## Addendum, 2026-10-22 — the second reviewer runs after the first, and a failed reviewer stops the run until #417

Decided by the owner on 2026-10-21, when #416 was split into #416, #568, #569 and #570.

- **Until #417, the two reviewers of a round run one after the other,** as §5's last bullet
  already allows. The journey reviewer runs first and the second reviewer after it.
- **Narrowed: when a reviewer does not succeed, the run stops at it,** as at any failed step, and
  when it is the first, the second does not run. Retry runs the failed reviewer again, then any
  that follows it, then judges the round. §5's last bullet said the second still runs; building
  that for reviewers one after the other would change how Retry goes back, how the walk skips a
  step that already succeeded, and how a run's state is read while its partner runs. #417 has to
  change all three for reviewers side by side anyway, so it is built once, there.
  *(Changed 2026-11-01, #552: #417 has built it. The two reviewers run side by side; when one does
  not succeed the other runs to its end and the run is Failed, and Retry runs again only the
  reviewer that did not succeed, as §5 has it.)*
- **"Clean" is read from the verdict and the ledger together** (§2, §4). A reviewer is clean when
  its verdict does not send the loop round at the run's level, none of its own findings is open
  in a bucket the level fixes, and none of the findings it re-raised in this review is. So a
  reviewer that presses PASS while one of its own earlier findings is still open is not clean.
- **The second reviewer's default pick,** when the start names none, follows #416's two passes,
  since §3 says only "preselected": first a model that is neither the writer's nor the journey
  reviewer's, then one that is not the journey reviewer's. When neither finds one, it is the
  journey reviewer's own agent and model, in a fresh session.
- **Both reviewers of a round are handed the same Fixes,** decided by the owner on 2026-10-22
  (§5, "Neither sees the other's words"). A sign-off round's second reviewer is handed the Fixes
  its partner was handed, so "when there are none, as in a sign-off round" there now means a
  round with no Fix before it at all.

## Addendum, 2026-10-23 — the old check loop is deleted

The condition of §1 ("A run already started"), of §6 ("Runs already stored when these are built")
and of "Settled while writing this record" (each now marked Narrowed) — that the old check-loop
code stays until no stored run needs it — is met. The store reads only layout 11 (`RUN_STORE_DESIGN.md` §21), which is newer than the review block, and it
refuses every older database, so no stored run can need the check loop. Its code is deleted, and a
stored row naming its origin is skipped as unreadable.

The same holding applied to the locked-files decision answered Allow or Drop as a whole, stored
before it carried concerns (ADR-014's addendum of 2026-10-14 already moves a held file into the
round's one pause, where a person answers each file). That decision's old code is deleted too, and
a hand-written row of that shape reads as a pause of one concern made from its sentence.

## Addendum, 2026-10-28 — only the person's limit stops the review loop (#418)

§6's progress measure is not built, and the review loop no longer pretends it is. The `(again)` mark is
gone from the review prompt and the reply reader, `ReviewLevelForm.Patience` is gone, and a repeated or
unchanged finding no longer pauses. A repeated finding is simply an open finding: the loop goes round
until a review is clean or the step's own `MaxFixes` is reached. The limits themselves stay the
person's settings, as the addendum of 2026-10-13 says, and the Land loop's repeat rule is untouched
(#419 is its own card).

What the limit's decision says is now filled from the ledger. Its sentence is "`N` rounds of review
did not reach a clean review, and `M` required finding(s) ...", or that no required finding is open
when the count is zero, where required means a bucket the
level fixes (§3) and open means `Open` or `ClaimedFixed`. This replaces the bare sentence in §6 and
applies to the review block and to the older non-block Review alike; the older path counts the finding
the review has just pressed as well as what the run held before it.

## Addendum, 2026-10-28 — Exhaustive's Nit cutoff, and the conflict judge's counts (#418)

§4 gains a cutoff for Exhaustive, the one level that fixes Nits. When an Exhaustive review reaches its
limit with only Nits open and a verdict that does not ask for a revision, another round is as far as it
can get, so the loop passes instead of pausing. Passing is still the sign-off: if a Fix came after the
Check last passed, the Check runs again, as it does after any clean review. The cutoff does not add the
second reviewer's sign-off round: it ends at the Review that reached the limit. The step records that it
ended at the cutoff; the ledger marks every still-open Nit `Left`
with the answer "not fixed: past the Nit cutoff"; and "What the run did" lists those Nits, with their
files and lines, directly after the level line.

The conflict judge is now handed real `openFindings` and `lowestOpenFindings` numbers for a run that
carries the review block. Open counts the required findings still `Open` or `ClaimedFixed`, as
`IsClean` counts them, so a finding a Fix only claimed fixed still counts until the Check or Review
that ends the round closes it; the low is
the lowest such count taken at round ends from the block's first Check, and it starts again after a
`Continue with feedback` at a block decision that is not asked again. A held-files pause, or one asked
again, starts nothing. A run without the block gets neither number: the low is anchored at the block's
first Check. §3's Exhaustive is also offered in the pick now that it has this cutoff.

## Addendum, 2026-10-31 — the Land loop's change is reviewed once before Land (#422)

§10's review is built. Under Exhaustive, once the trial merge before Land is clean, the Land loop's Resolves and Fixes are read once by both sign-off reviewers, running side by side, and then Land follows.

- **When:** once per run, at the clean trial merge, and only when the level reviews the Land change (Exhaustive), the run has the review block, a Land-loop Resolve or Fix succeeded, the Land loop's last Check succeeded, and no Land-loop Review has run. The review's own Fix, and a later Resolve if the base moves again, bring no second review; whatever follows is named in the pull request.
- **Who and where:** the journey reviewer then the second reviewer, both of origin LandLoop in Delivery, directly before Land.
- **Round:** the latest Resolve's, so the review spends none of the Land loop's tries at a conflict.
- **What they are shown:** the Land loop's own steps and their words, not the review block's thread. A Fix's change is its diff. A Resolve's is git's combined diff of its merge commit, plus what the resolution changed compared with each side of the files the trial named, so a resolution that keeps one side whole is shown and is never read as a clean merge. *(Changed 2026-11-01 by #755: each Resolve's block also carries the history of both sides for the files it conflicted in, the newest six commits a side by subject and a count of the rest, and the reviewers are handed the run's earlier findings from the ledger, all of them, as history no button answers. The Resolve itself is handed both, and the Land loop's Fix after this review the earlier findings.)*
- **Then:** both clean goes on to Land; otherwise one Fix answers both lists, then the Land loop's Check and the trial merge. A flag from either reviewer asks the person once. Continue anyway ends the review and the run still tries the trial merge; its open findings are named under Continued with open findings. Nothing after that review is reviewed again.
- **Other levels:** unchanged. No Land review, and the pull request names the Land loop's changes.
- **No review block, no Land review:** such a run has no reviews to extend and posts no comment (the addendum of 2026-10-14).

## Addendum, 2026-12-09 — the cost ceiling is withdrawn (#859)

Decided by the owner on 2026-12-09, with epic #438 reshaped to cost reporting only: there is no ceiling, no pause for cost, and no limit.

§7, the cost ceiling's mark in §8, and every place this record says "the cost ceiling" pauses, bounds or lets a change through are **withdrawn**, not parked.

What bounds a loop is the person's limits (the addendum of 2026-10-13 on loop limits, and of 2026-10-28, #418), the conflict judge and the person. Cost is reported, never acted on.

The conflict judge's sessions were never held back, and now nothing is: ADR-014's addendum of the same date.
