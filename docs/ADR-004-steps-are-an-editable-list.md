# ADR-004 — The steps of a run are a list a person edits

Decided 2026-09-14. Status: **accepted; the cards are named at the bottom.**

This record **reverses** three earlier statements, deliberately and in writing:

- `VISION.md`, addendum 2026-09-11: *what a person may tune is quantity, never shape.*
- `VISION.md`, addendum 2026-09-10: *the five steps stay fixed; no card, repository or
  configuration reorders them.*
- `ADR-001-step-commits.md`, addendum 2026-09-07: *every run has all five, in that order,
  always*, and *the list is not a workflow definition — nobody edits it.*

It **keeps** everything those statements were protecting: no step has a condition; the person
stands at the two ends of a run and never in the middle; GitHub owns task state; and there is
no workflow engine. What changes is only who decides the membership and order of the list.
*(Marked 2026-10-12. "Never in the middle" was narrowed by ADR-008 §5: a person may be asked
between two steps. "No workflow engine" was narrowed by `VISION.md`'s addendum of 2026-10-04: the
tool may have one engine of its own, with rules in its code that no person writes.)*

## The problem

The owner kept coming back to flexible steps, and asked three things at once: whether the
steps to run should be a table that is generated whenever the workflow is tweaked; what the
schema impact of that would be; and whether Entity Framework Core should be adopted from the
start so that migrations and schema generation could follow the tweaks.

Those run two different ideas together, and they have to be separated before either can be
answered.

## Two words that were being run together

A **schema** is the shape of the store: which tables exist and which columns each has.
**Data** is what is written into that shape. When a person adds a review step to their
workflow, that is a new row in a table of step definitions. The table itself does not change,
any more than adding a contact changes the shape of an address book. So "generate the table
whenever the user tweaks the workflow" answers a question that never arises: the table is
created once, and tweaks are rows.

A **migration** is a developer's tool, not a user's. It is a recorded change to the shape,
written when the program's needs change and replayed on the user's file the first time a newer
version of the program opens it. It runs when the program changes, never when the user does
something. No mainstream tool regenerates tables in response to a user's action at runtime,
because a program that rewrites its own tables while running cannot read what it wrote
yesterday. `LESSONS_FROM_OTHERS.md` records that Orca's worst recurring cost was a fixed list
enforced by the database, which forced a table rebuild every time one word was added.
Generating tables per workflow tweak would be that mistake in its most extreme form.

So: **the flexibility is data, the shape is fixed, and neither needs a migration framework to
make user tweaks possible.**

## The decision

### 1. A run's steps are a linear list chosen from fixed kinds

The kinds are: **Prepare, Plan, Edit, Check, Review, Approve, Land.** A workflow is an ordered
list of steps, each of one kind. A person edits that list. No step has a condition, a branch,
or a loop: there is no "if the check fails, go back to edit". ADR-001 put the line exactly
here — *a gate at a fixed point is the shape this project allows; a rule with a condition is
the shape it rejects, because a condition is a workflow engine with the name filed off* — and
this record keeps it.

### 2. A step has a kind and a name, and its position is its identity

The **kind** is the fixed word the engine dispatches on. The **name** is a label a person
chose, free text, shown on the board. Today's five steps map as: Prepare is of kind Prepare,
Understand of kind Plan, Change of kind Edit, Check of kind Check, Land of kind Land. Names may
repeat — two review rounds are two steps named alike — so a step is addressed by its position
in the run's list, never by its name. The run store already keys steps by position; the code
moves to match. **Narrowed 2026-10-11 by #373:** a step is still addressed by its position in the live list; its record (moves, costs, and after #374 its commits and file) is filed by its `Id`. **Narrowed 2026-10-12 by #374:** its commits and file are now filed by its `Id` too.

### 3. Prepare is always first and Land is always last

A run needs a working copy to work in and something to publish what it did; both are the
tool's own steps, and the trust boundary lives at them. Between those two the list is the
person's. ~~Nothing else about the list is fixed.~~ **Narrowed 2026-09-22** by the addendum
of that date: a short set of rules is fixed by the system, and authoring is limited to the rest.

### 4. Only a kind the engine can run may be chosen

Review needs a second agent host, which the MVP excludes. Approve needs the person as a
performer, which no card has built. Both kinds exist in the vocabulary now, so that the words
are decided before any row holds them, and each appears in the editor the day its card lands.

### 5. The definition is a table in the run store, and every run keeps its own copy

*(Narrowed 2026-10-09 by ADR-012 §5; marked 2026-10-12. A workflow is no longer a table: it is a
file in a profile, `.kncode/profiles/<name>/workflow.json`, committed to the repository and
changed by pull request. What stands is that every run copies its list when it starts. #77 is
rewritten to match.)*

One table, `Workflows`, in the same database as runs, holding for a workflow its steps in
order: position, kind, name, performer, and any per-step setting. One workflow to begin with,
called the default. This is the narrowed form of the "shape C" that `RUN_STORE_DESIGN.md`
compared and set aside, and the design said then that it is reachable with a plain create-table
and no rebuild of the runs table. It is the store's first upgrade — `PRAGMA user_version` goes
to 2 — and the small upgrade runner the design deferred arrives with it.

When a run starts it copies the workflow's list into its own row. That snapshot is what makes
editing safe: an old run still shows the steps it actually had, a run in progress keeps the
list it started with, and changing the workflow never touches a row. A run is drawable before
it happens for the same reason it always was — its steps are known the moment it starts.

### 6. Every rule keys on performer and state, never on a kind

Restart, stop and resume (`ADR-003-steps-pushed-and-runs-resumed.md`) decide what to do by who
performs a step and how it ended. None of them names a kind. That is what makes them generic
over lists nobody has written yet.

### 7. The quantity knobs are absorbed

"How many review rounds before a person is required" was the one thing the 2026-09-11 addendum
allowed a person to tune. In a list it is not a number but three Review entries in a row. The
addendum's caution stands in a new form: which lists are actually worth having is to be learned
by editing them, not decided now.

### 8. Entity Framework Core stays out, and the trigger for it is named

EF Core would give a way to record each change to the shape as code and apply it on startup,
and a way to describe tables as C# classes. It would cost a package, a context class, mutable
entity classes standing in for the immutable records this codebase uses everywhere, migration
files, and command-line tooling. `RUN_STORE_DESIGN.md` rejected it for the friction with
immutable records, and that friction is real. For one table with a text column, or two tables
after the workflow table arrives, it is a lot of ceremony to replace a version number and a
handful of add-column statements.

Decided: **not now.** Adopt it by its own card, over the existing file with a baseline
migration, when a situation clearly earns it — a third table, or a relationship between tables
that has to change across versions. With one or two tables that baseline is trivial, so
deferring costs almost nothing. What is ruled out is the stated reason: it will not make user
tweaks easier, because user tweaks never need it.

## What it costs, honestly

The schema impact is near zero: one new field in each step entry, one new table, no change to
any existing column. The cost is code. The engine runs the five steps today as five hardcoded
calls in a fixed order, and the browser draws five hardcoded columns. The engine becomes a loop
over whatever list the run carries, dispatching by kind; the browser draws whatever list it is
given, with columns by kind rather than by name; and the code that finds a step by its name
moves to position. None of that is hard, but it is the actual work, and none of it is in the
database.

One thing the reversed decisions bought is weakened, and it is accepted: **comparability across
runs.** A board where every run has the same five steps is easier to read at a glance than one
where lists differ. Columns by kind keep most of it — a run at its check sits under Check
whichever check it is — and the strip on each run card shows its own list in full.

## Schema and vocabulary

- The step entry in the run's row gains `kind`. The kinds are words, spelled by enum names,
  stored as text, validated by the code and never by the database, and only ever added — the
  same three rules the other stored words follow in `RUN_STORE_DESIGN.md` §5.
- The `Workflows` table is created by the first upgrade. Its shape is decided by the card that
  builds it, within this record.
- No migration touches `Runs`. Older rows without a kind can only exist from before the store's
  first version shipped, and the store is built with the kind in it from its first row.

## The cards

Held under an epic of their own, in this order, each small enough for one run of the tool:

1. **Steps are found by their position, not their name** — the code change §2 requires, with
   no visible effect.
2. **The engine runs whatever list of steps the run carries** — the loop by kind; the five
   steps become the built-in default list rather than five calls.
3. **A workflow table the run copies at start** — §5; the first upgrade of the store.
4. **Edit the workflow from the browser** — a page where the person reorders, adds and removes
   steps between Prepare and Land, from the kinds the engine can run.
5. **The run board draws whatever steps a run has** — columns by kind, strips by list.

Two existing cards become kinds: **Approve the plan before the agent writes code** (#57) is the
Approve kind, and **A second agent reviews a finished pull request** (#59) is the Review kind.
Each is split into runnable cards when its own open questions are answered.

## Still open

- **Whether a card may choose a workflow**, rather than every run using the one default. Not
  yet: one list, edited in place. A per-card choice is a later decision and a reference column
  on the run, which is a direct operation.
- **What a waiting Approve step looks like** on both boards, and how long it may wait. Those
  are #57's questions and stay there.

## Addendum, 2026-09-15 — Who may review, and which word a step shows

Decided by the owner while reviewing the board. Both narrow §2 and §4 rather than reversing
anything.

- **A reviewer may be a second fresh session of the same agent provider.** §4 said "Review
  needs a second agent host, which the MVP excludes". The reason for wanting a second reader
  was independence from the session that wrote the code, and a fresh session with no memory of
  that work already gives it. A different vendor is a stronger form of independence and stays a
  later option, not a requirement. So the kind Review is performed by `Agent`, and Review
  becomes choosable when its card lands rather than when a second host does. **Made reachable
  2026-09-18 by `ADR-006-agent-identity-is-per-step.md`**, which puts the agent and model on the
  step: a different vendor reviewing, or a different agent per stage, is a setting on a step
  rather than a second run.
- **Approve stays unchoosable until its card lands.** ~~Unchanged, and now stated as behaviour: a
  list containing an Approve step is refused at start, in a sentence, because there is no
  performer who could do it.~~ **Made reachable 2026-09-22 by `#145`**: `RunPerformer.Person`
  exists, the start guard is gone, and a run that reaches an Approve step waits there — idle, with
  the card where its owner put it — until a person answers.
- **A step shows its kind's word, and the default list's names are the kind words.** §2 keeps
  the name as a person's free-text label; this decides what a person sees before anyone renames
  anything. The default list is therefore Prepare, Plan, Edit, Check, Land *(since 2026-10-13
  Prepare, Plan, Edit, the review block, Land: ADR-013 §1)*, and the run board's
  headings read "plan" and "edit" where they read "understand" and "change" today. That visible
  rename is accepted deliberately: the word on screen and the word the engine dispatches on
  being the same thing is worth more than the familiarity of the old two. Runs already stored
  keep whatever names they were stored with.

## Addendum, 2026-09-16 — The board's columns are stages, not kinds

Decided by the owner while looking at how a run with review rounds would be drawn. It narrows
how a list is *shown*; nothing about how it runs changes.

- **Five fixed stages: plan, plan-review, implementation, review, land.** They are the run
  board's columns, always all five, in that order. One column per kind was the earlier plan
  (#79 as first written); it made a run with several review rounds bounce between the edit and
  review columns, and it would have grown a column for every kind added.
  *(Superseded 2026-09-26 by ADR-008's addendum of that date (ADR-009): the fifth stage is Delivery,
  `RunStage.Delivery`; the Land step keeps its kind and name. Marked 2026-10-13.)*
- **Every step belongs to one stage, and a stage holds any number of steps.** The list stays
  a list of any length; the columns stay a kanban. A run sits in the stage of its current step,
  and its card's strip still shows every step in order.
- **A step's stage is stored on the step, with a default from its kind and its place.** Prepare
  and Plan default to plan, Approve to plan-review, Review to plan-review before any Edit and to
  review after one, Edit and Check to implementation, Land to land — and a default is never
  earlier than the stage of the step before it, so a fix-up edit after a review stays in review.
  *(Since 2026-10-13 a Check, and a Review after an Edit, sit only in the review block, in the
  review stage; a Review before any Edit still reviews the plan: ADR-013 §1.)*
  Storing it, rather than only deriving it, is what lets a person place a step differently later.
- **Stages never go backwards along a list**, checked at start like "prepare first, land last".
  A run only ever moves left to right on the board.
- **A stage decides where a run is drawn, never what runs next.** This is why it does not break
  §1's rule that no step has a condition.
- **Each run takes a snapshot of the configured workflow, and that snapshot is the run's own
  list to edit; a passed stage is never reopened.** *(Amended 2026-09-27: the snapshot is the
  run's own, but only the tool changes it once the run starts; see that addendum.)* Starting a
  run copies the workflow's list onto the run. From then on the two are separate: editing the workflow changes runs started later, and
  editing a run's list changes that run only — this is how one run's later stages are customised.
  Finished work is addressed by position — each step's commit and transcript carry it, and a
  restart resumes by it — so nothing before the current step may move. *(Narrowed 2026-10-12 by
  #374: a finished step's commit and file are named by its `Id`, so an insert never changes which
  belongs to which step; the live list, and a restart's walk, still go by position.)* A person may
  change a run's list in exactly one way: **while the run is failed or paused, add, remove or reorder steps in
  stages the run has not yet entered.** The stage the run is in and every stage before it are
  locked, so the board never shows a run going back. A check that fails in implementation is
  therefore answered by adding steps under review, not by another implementation step. The same
  checks as at start apply to the edited list: land last, stages never backwards. Neither the
  agent nor the tool ever changes the list — that would be a condition in disguise. Not built;
  recorded so #77 and #78 do not design against it. *The person's way of changing a run's list
  is withdrawn by the addendum of 2026-09-27: a started run's list is the tool's alone.*
- **A node-based picture is the longer-term intent**, stated by the owner, and not scheduled.
  Kanban columns stay the picture for now; nothing here depends on them being columns.

## Addendum, 2026-09-22 — What the system fixes, and what a person authors

Decided by the owner. It narrows §3's "nothing else about the list is fixed": a workflow has two
layers, and a person authors only the second. The aim is a limited authoring scope, not a free
one.

- **Fixed by the system.** Rules in code, which no setting and no edit can change:
  - Prepare is first and Land is last, each exactly once. Every run ends by publishing its work
    into a pull request; no list may stop short of it.
  - A step's performer follows from its kind.
  - Every Approve step is directly followed by an agent step (Plan, Edit, Check or Review). A
    person's answer at a gate is always picked up by an agent and never goes straight to landing
    unread, so an Approve may not be the step before Land and two may not be adjacent.
  - Stages never go backwards, and the list ends in the land stage (addendum of 2026-09-16).
    *(Superseded 2026-09-26 by ADR-008's addendum of that date: the Delivery stage. Marked 2026-10-13.)*
  - Only a kind the engine can run may be chosen (§4).
  - *(Since 2026-10-13, ADR-013 §1: a Check and a Review come only together, as one sealed review
    block, at most one per workflow, in the Review stage, the Check first; a Review of the plan,
    before any Edit, stays outside it.)*

  This layer grows only by an ADR.
- **Authored by a person:** everything else. That is which middle steps there are, their order,
  their names, their stages within the rules above, and each step's agent and model (ADR-006).
- **Review rounds are authored as steps, not set as a number.** §7 already absorbed the quantity
  knob; the Settings rounds number (#102) was a stopgap until the workflow could be stored. The
  stored workflow is shown and later authored on its own page, not in Settings. When it lands
  (#77, #78) the rounds setting and the source that inserts steps for it are removed.
- **The default workflow is the designed one, with three review rounds:** Prepare, Plan, Edit,
  then Review and Fix three times, then Check and Land. The page that shows the workflow comes
  first (#78); a person's edits to it come by a later card, and until then every run uses the
  default.
- **One checker enforces the fixed layer** everywhere a list is accepted: when a workflow is
  saved, when a run starts, and when a failed or paused run's remaining steps are edited
  (addendum of 2026-09-16). *The third is withdrawn by the addendum of 2026-09-27.*
- **The editor only offers what the fixed layer allows.** Fixed steps are drawn as fixed. The
  node-based picture intended for later is another picture of the same list, not a wider
  language: steps connect one after another, with no branches and no loops.

## Addendum, 2026-09-24 — A loop lives inside a stage (ADR-008)

`ADR-008-loops-live-inside-a-stage.md` narrows this record in three places. The rest stands.

- **§1's "no loops" now holds between stages.** The stages are a line, and the list a person
  authors has no conditions. Inside a stage the tool may run a loop, and only the loops ADR-008
  lists: Review → Fix, a failed Check retried, and a merge conflict at Land. *(That list is now
  ADR-013 §1: the review block's loop and the Land loop; there is no check loop. Marked
  2026-10-13.)*
- **The 2026-09-16 sentence "Neither the agent nor the tool ever changes the list"** now reads:
  the agent never does, and the tool does so only by inserting a loop's steps after the current
  step, in the current stage.
- **The 2026-09-22 bullets on review rounds, and §7, are replaced.** Rounds are neither a number in
  Settings nor Review entries in a row. The default workflow is Prepare, Plan, Edit, Review,
  Check, Land, and its Review step carries an upper bound of five. *(Since 2026-10-13: Prepare,
  Plan, Edit, the review block, which tests first, Land; ADR-013 §1.)*

## Addendum, 2026-09-27 — A started run's list belongs to the tool

Decided by the owner. It withdraws the one way the 2026-09-16 addendum let a person change a
run's list. The rest stands.

- **Once a run starts, a person changes none of its steps**: not while it runs, not at a pause,
  and not after it fails. What a person authors is the workflow, before a run copies it (#77,
  #78).
- **Only the tool changes a started run's list, and only as ADR-008 §2 and ADR-009 §1 allow:** a
  loop inserts its steps after the current step, in the current stage, and Accept at a pause
  drops the steps the loop had queued after it. *(Superseded 2026-10-06 by #305 (ADR-008, addendum
  of that date): Accept is now Continue without resolution. Marked 2026-10-13.)*
- **Why:** a person's edits to a live run meet every loop, pause, resume and restart path, in
  combinations nobody can foresee or test. With this rule, every change to a started run's list
  is one the tool made.
- **Not yet true in one place, until #193.** Today the tool tells its own steps from a person's
  by guessing from kind and stage, so on a list with two Reviews, Accept at the first one's pause
  drops the person's second Review (#183 §4). #193 marks every step a loop inserts with its loop
  and round (ADR-009 §6), and Accept then drops only its own loop's steps. Until the workflow can
  be edited (#77, #78) every run uses the default list, where the guess is right.
  *(Built 2026-09-30 by #193, pull request #211: each step carries its origin and round, and the
  loops read them instead of guessing. Marked 2026-10-13.)*
- **What a person does instead:** to change a run's remaining steps, stop it (a failed run has
  already stopped) and start a new run from the workflow. This is the answer ADR-008 §4 already
  gives for changing the card at a pause. *(ADR-008 §4 is now ADR-013 §8: pause the run, cancel it,
  edit the card and start a new run. Marked 2026-10-13.)*
- **Nothing built is removed.** The right was never built. The one checker of the 2026-09-22
  addendum is now required in two places: when a workflow is saved (once #77 and #78 make that
  possible) and when a run starts.
- Answering a person's step, cancelling, resuming (#74) and ending a stuck run (#194) move a
  step's state; they do not change the list, and this rule does not touch them.
