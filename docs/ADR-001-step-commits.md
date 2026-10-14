# ADR-001 — Steps hand off through git commits

Decided 2026-09-06. Status: **accepted, with named gaps.** What is still open is listed at
the bottom, and it is open on purpose rather than forgotten.

This is the first decision record in this repository. It follows the workspace convention
`ADR-NNN-*.md`: later decisions extend or supersede earlier ones, they do not silently
rewrite them.

## The problem

A run is not one agent call. Doing a card means a sequence of steps — read the issue,
change the code, check the change, and in time more than that. Something has to define
what one step hands to the next.

Two kinds of data come out of a step, and they are nothing alike.

The first is the **live churn**: everything the agent says and does while it works. It is
large, it is only interesting while it is happening, and nobody wants it kept forever.

The second is the **result**: what the code looks like now, and what changed to get there.
It is small, it is what the next step actually needs, and it has to survive.

Storing the first is waste. Losing the second breaks the pipeline. They need different
treatment, and where the line falls between them is the design question.

## The decision

**A step ends in a git commit, and that commit is the handoff.**

Every run already works inside its own checked-out copy of the repository, so version
control is present before anyone asks for it. Use it as the record instead of inventing a
second one.

Nine rules follow.

### 1. Live output is streamed and disposable

While a step runs, its output goes to whoever is watching and is not persisted. Losing it
afterwards costs nothing, because the commit holds the part that mattered.

### 2. The commit message carries the human summary

An ordinary subject and body, written to be read by a person reviewing the branch.

**Amended 2026-09-20 by `ADR-007-step-words-live-in-files.md`:** the human summary moves into
the step's own file (`.kncode/runs/<runId>/…`, sealed by the commit); the step's commit message
becomes one subject line and the trailers, with no body. The subject is still written to be read
by a person, and the prose is one `git show` away.

### 3. Structured facts go in commit trailers

Trailers are `Key: value` lines at the bottom of a commit message. This is not a
convention being invented here — git parses them itself:

```
git log -1 <sha> --format='%(trailers:only=true,unfold=true)'
git log -1 <sha> --format='%(trailers:key=Step,valueonly=true)'
git interpret-trailers --trailer 'Step: implement'
```

All three were run against a real commit in this repository on 2026-09-06, on git 2.43.0,
and behave as described.

So structured run data is queryable with git alone: no parser, no sidecar file, no
database. The fields themselves are proposed below and are not settled.

### 4. The next step gets both the tree and the diff

Standing in the working copy tells a step what the code *is*. It does not tell it what
just *changed*. Both matter, and both are one git command away from the previous commit
id. The step is handed both explicitly rather than left to work it out.

### 5. Steps can split into sub-steps, and only the leaves commit

A step that decomposes does no work of its own, so it produces no commit. The steps that
do the work commit. A parent step outputs the diff from where its first child started to
where its last child finished.

**The consequence that makes this work: the recursion is invisible to the next step.** How
a step chose to break itself up is local detail of exactly the same kind as the live
stream. The next step receives one diff either way. The sub-step commits are still there
for anything that wants to look — a reviewer, a failure investigation — but nothing
downstream has to.

Step identifiers are therefore paths: `implement/api-client/error-handling`. History stays
linear; the step structure is a tree encoded inside it.

### 6. Sub-steps run one at a time, in the same working copy

Isolation is per card, not per step. Sub-steps build on each other by definition, so
giving each its own copy would mean merging siblings for no benefit.

Running siblings at the same time is a much larger change than it sounds: it needs
separate working copies and a merge, which reintroduces precisely the reconciliation this
design avoids. Revisit only with evidence that runs are too slow, and treat it as a new
decision rather than a tuning knob.

*Narrowed 2026-10-13 by `ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md` §5, as
that new decision: the Review steps of one review round run side by side. A reviewer only reads,
so no second working copy and no merge arise; the tool commits their words files one after the
other. Every step that edits still runs alone.*

### 7. A step that fails still commits, marked failed

A failure that leaves nothing behind cannot be examined, retried from, or shown to anyone.
Committing it turns "what should we do about this?" into a question with the evidence
already attached.

### 8. The tool commits; the agent never does

This is the existing rule — *the agent edits files and nothing else* — applied to step
structure. An agent may **propose** breaking a step up. Creating the sub-steps and writing
the commits is deterministic code we wrote. That is what makes the history trustworthy
enough for later steps to build on.

**Extended 2026-09-14 by `ADR-003-steps-pushed-and-runs-resumed.md`:** a step ends in a commit
*and a push*, and the tool does both, after every step and whether it succeeded or failed. A
push that fails does not fail the step; the next push carries what the last one could not.
Only the landing step's push stays mandatory, because without it there is no pull request.

### 9. A step can also end by needing an answer

Added 2026-09-07. Two outcomes are not enough. A step that cannot proceed because the task
is ambiguous has neither succeeded nor failed — it is waiting. `Outcome: needs-input` is
that third ending, and the question itself goes in the commit body where a person reads it.
*(Superseded 2026-09-20 by ADR-007 §4 and §6: a step's commit has no body; a step's words, and a
person's, are in the step's own file. Marked 2026-10-13.)*

**No step can reach this state today.** The agent runner launches with the question tool
switched off and every prompt refused rather than waited on, exactly so an unattended run
cannot hang — see `archive/MODULES_DESIGN.md`, module 5. The value is therefore reserved, not
produced. The cost of that choice is that an agent which does not understand a card guesses
instead of asking, and the guess is only caught at review.

It is written down now for the same reason the rest of this format is: the commit shape is
what every later step reads, and adding a value to it afterwards means either rewriting
history or supporting two vocabularies at once. Reserving it costs nothing today.

## The commit shape

Proposed, not settled. An example of what the landing code would write:

*(Marked 2026-10-13. As built, a step commit carries up to twelve trailers, in this order: `Run-Id`, `Step`,
`Step-Id`, `Step-Position`, `Step-Base`, `Card`, `Board-Item`, `Agent`, `Session`, `Attempt`, `Cause`,
`Outcome`. The code's list is `src/backend/KnowledgeNetwork.Orchestration/Runs/StepTrailers.cs`.)*
*(Narrowed 2026-10-13 by ADR-010's addendum on locked files: a step whose commit changed locked
files adds one `Held` trailer per file, before `Outcome`.)*

```
Add board write-back for card #42

Extended the board client to move a card between columns, and wired
it into the landing step.

Run-Id: 7a3f2b91
Step: implement/board-client
Step-Base: f6eba0c
Card: alwaysmiddle/KnowledgeNetwork-Code#42
Board-Item: PVTI_kwHOAn99mM4BdoR7
Agent: claude-code 2.1.263
Outcome: succeeded
```

*(Superseded 2026-09-20 by ADR-007 §4: the body goes; a step's commit is one subject line and the
trailers, and its words are in the step's file. Marked 2026-10-13.)*

What each is for:

| Trailer | Holds |
| --- | --- |
| `Run-Id` | groups every commit belonging to one run |
| `Step` | the step path — top-level name, then any sub-steps |
| `Step-Id` | the step's lasting identity within its run, which a reader matches on (added 2026-10-12 by #374; the identity is #373's) |
| `Step-Position` | where the step stood in the list when the commit was made; nothing finds a step by it (row added 2026-10-12 by #374) |
| `Step-Base` | the commit the enclosing top-level step began at, so its whole diff is computable from any child |
| `Card` | the issue this run is doing |
| `Board-Item` | the project-board handle needed to move the card |
| `Agent` | which agent and version produced it, for when there is more than one |
| `Outcome` | `succeeded`, `failed`, or `needs-input` (rule 9) |

**Added 2026-09-14 by `ADR-003-steps-pushed-and-runs-resumed.md`:** three more trailers —
`Attempt`, which attempt at this step the commit records; `Session`, the agent's session id;
and `Cause`, what caused the attempt: `card`, `person` for a resume, `retry` reserved. `Outcome`
gains the word `stopped`, for a step a person ended on purpose.
*(Superseded 2026-09-15 by ADR-003's addendum of that date: the word is `cancelled`, not `stopped`;
`interrupted` joined it by ADR-003's addendum of 2026-10-02. Marked 2026-10-13.)*

**Trailers are not free-form.** Git only recognises a trailer block if it is the last
paragraph and every line in it parses. A stray blank line, or a body paragraph that
happens to look like `Note: something`, breaks the block. The code that writes these
should build them with `git interpret-trailers` rather than string concatenation.

## What this buys

**The branch becomes the run record.** Which steps ran, in what order, what each changed,
which failed, how deep the decomposition went — all of it is `git log` on the branch that
run worked on.

That makes the run store deferred in `archive/MODULES_DESIGN.md` (module 7) less necessary rather
than more: for step history there is nothing left for it to hold. It survives only for
facts that live outside any one branch — that a run exists at all, and where to find it.

This is the same argument that rejected a workflow engine, one level down. GitHub is
already the durable state machine for issue → branch → pull request → merge. Git is
already the durable state machine for what happened inside a branch. Neither needs a
second copy of itself.

*(Marked 2026-10-12. ADR-011 narrows "the branch becomes the run record": the lasting
record is the pull request's pull ref and description, because the branch may be deleted
when the pull request merges, by the repository's own setting. `VISION.md`'s addendum of
2026-10-04 narrows "rejected a workflow engine": the tool may have one engine of its own,
with rules in its code that no person writes.)*

**The measurements for size guardrails come free.** Because every step is a commit, how
many pieces a card became, how deep it recursed, how many files each piece touched and how
often it retried are all queries over history rather than a new subsystem.

The order there is **show before you limit**: report what a run actually cost, let people
calibrate against real numbers, and only then write rules. A limit invented today would be
a guess about work nobody has watched yet.

The one exception worth building immediately is a hard cap on recursion depth. That is not
a quality judgement, it is a floor: anything that can subdivide can subdivide forever.

## The cost, honestly

**This is part-two machinery arriving during a part-one MVP.** The MVP as `archive/MVP.md` defines
it is one agent, one step, one commit. None of the recursion is needed for that.

It is written down now anyway, because the alternative is worse. The commit format is the
thing every later step reads. Changing it after real runs exist means either rewriting
history or supporting two formats at once. Deciding the shape early is cheap; retrofitting
it is not.

**The build order does not change.** `archive/MODULES_DESIGN.md` still stands as written. This
record says what the landing step writes when it gets there, not that it should be built
sooner. *(Since 2026-10-13 the archive decides nothing: that build order was the MVP's, finished
on 2026-09-11, and `archive/MODULES_DESIGN.md` is its record. Marked 2026-10-13.)*

## Addendum, 2026-09-07 — the five top-level steps

This closes the first item under "Still open". The set was left undecided because there was
nothing to decide it against; there is now. A run has to be **drawable before it happens** —
the point of showing a run as a picture rather than a log is that the steps which have not
started yet are on screen too, so the shape of the work is visible in advance. That is
impossible while the vocabulary is open, so it is settled here.

**The five top-level steps are: prepare, understand, change, check, land.** **Since 2026-09-14
these five are the *default* list rather than the fixed one** — `ADR-004-steps-are-an-editable-list.md`
makes a run's steps a linear list a person edits, chosen from fixed kinds. The table and the
reasoning below still describe the default exactly.

| Step | Who performs it | What it ends with |
| --- | --- | --- |
| **prepare** | the tool | a working copy and a branch, ready to be worked in |
| **understand** | the agent | a plan, and nothing else |
| **change** | the agent | the edits the card asked for |
| **check** | the agent | a build and tests that pass, or a named failure |
| **land** | the tool | a pushed branch, a pull request, and the card moved |

~~Every run has all five, in that order, always.~~ **Superseded 2026-09-14 by ADR-004:** every
run has all of *its own* steps, copied from the workflow the moment it starts, with prepare
always first and land always last. A run that stops early still has the steps it
never reached; they are simply never started, which is itself information a person can see.

**The first and last are deterministic code; the middle three are the agent.** That split is
not a detail, it is the trust boundary this project is built on — the agent edits files and
nothing else, and git and GitHub operations are never agent-decided (rule 8). Because the
split falls exactly on step boundaries, it can be *shown*: a run's picture can say who did
each part without inventing a new concept to carry it.

**Only `change` is expected to decompose.** Rule 5 lets any step split into sub-steps and
nothing here forbids it elsewhere, but in practice `prepare` and `land` are fixed sequences
of git commands, `understand` produces one plan, and `check` runs a command and reacts.
`change` is the one whose size depends on the card.

**`understand` ends in an empty commit.** It changes no files, and rule 1 says the live
stream is disposable, so without a commit the plan would survive only in output nobody
keeps. An empty commit whose message is the plan puts it in the branch, where rule 4 hands
it to the next step for free and a reviewer can read it beside the diff it produced.
*(Superseded 2026-09-20 by ADR-007 §1 and §4: the plan is in the step's own file, which its commit
seals; the message is one subject line and the trailers. Marked 2026-10-13.)*

**`prepare` and `land` commit nothing.** They bracket the work rather than doing it: prepare
creates the base that `Step-Base` names, and land publishes what the others built. A commit
from either would carry no diff and no meaning.

**`prepare` is the one place rule 7 cannot reach.** A prepare that fails has no branch to
commit the failure into. Its failure is recorded by the run instead — which is the minimum
that module 7 of `archive/MODULES_DESIGN.md` has to hold outside any branch, and an argument that
the minimum is not zero.

### Why not more, and why not fewer

Fewer collapses the distinction that matters most. A single "work" step hides the moment the
agent decided what to do, which is the moment most worth catching before code is written.

More stops being readable at a glance. These are meant to be drawn as a row on a card with
several runs visible at once; a row of eleven is a log with extra ceremony.

~~The list is also **not a workflow definition**. Nobody edits it, nothing about it is
configurable, and no file declares it — that is the whole difference from the workflow
engine this project rejected.~~ **Reversed 2026-09-14 by ADR-004:** a person edits the list,
and a table in the run store holds it. What is still not a workflow engine, and still the
whole difference, is that **no step has a condition**. The *kinds* remain a fixed vocabulary,
and a fixed vocabulary can be drawn.

**Hardcoded now, possibly generated later.** The list and who performs each step are written out
on both sides — once in the backend, once in the browser — and that duplication is accepted
rather than solved, because five names nobody may edit are cheaper to repeat than to share. A
direction worth keeping open is deriving the stages from a graph definition instead of declaring
them, so the board draws whatever the graph says; the sibling `KnowledgeNetwork` repository
already drives agents through a LangGraph pipeline, and its shape is the obvious thing to read
before designing one here.

**The line that keeps that from being a reversal.** What this project rejected is a second
*durable state machine* — a checkpoint store competing with GitHub, which already runs
issue → branch → PR → review → merge. Taking the *shape* of a run from a graph does not do that,
and would extend this record. Storing *where a run has got to* in that graph's own persistence
does, and would be a new decision that has to argue against `VISION.md` rather than lean on it.

### Still open within this

Both were answered provisionally on 2026-09-08 — see the addendum below.

- ~~**Whether `check` can send work back to `change`.**~~ ~~It does not; a failed check ends the
  run.~~ **Superseded 2026-09-24 by ADR-008 §3:** a Check that says FAIL is fixed and checked
  again, at most three times, before the run fails. *(Since 2026-10-02 it pauses rather than
  failing, and since 2026-10-13 there is no check loop: a failing Check is answered by the review block's loop, or in Delivery by the Land loop,
  ADR-013 §1.)*
- ~~**What `check` runs** in a repository that does not say.~~ The task brief asks the agent to
  work it out from the repository itself.

## Addendum, 2026-09-08 — what the three agent steps actually do

Written while building them. This closes both questions left open above, **provisionally**: each
is the simplest thing that could work, chosen so that a real run can correct it, rather than a
position argued from first principles.

### What `check` runs

**The task brief asks the agent to work it out.** It is told to look for a solution or project
file, a package manifest, a build script, or instructions in `README` or `CONTRIBUTING`, to build
and then test the part of the repository the change touched, and to reply `PASS` or `FAIL` on the
first line by itself. *Widened 2026-10-03 by #219 to the whole repository and the plan's own
check — see the addendum of that date below.*

The alternative was a configured build command. That would be right for one repository and wrong
for every other, and this tool is pointed at whatever repository a card happens to live in. A
repository that cannot say how it is built is a repository a person would also struggle with.

**A reply that says neither counts as a failure.** An agent that ignored the one instruction it
was given about its answer has not demonstrated a passing build, and reading silence as success
is how a broken change reaches review.

### Whether a failed `check` goes back to `change`

~~**It does not. A failed check ends the run**, leaving a commit marked failed that someone can look
at.~~ **Superseded 2026-09-24 by ADR-008 §3:** a Check that says FAIL goes round a Fix and another
Check, at most three times, and only then fails the run. *(Since 2026-10-02 it pauses rather
than failing, and since 2026-10-13 there is no check loop: a failing Check is answered by the review block's loop, or in Delivery by the Land loop,
ADR-013 §1.)* This matches the retry policy already recorded above — a failed step stops and asks a human —
and the reason is the same: automatic rules should come from watching real failures, not from
guessing which ones are worth retrying.

### What the steps write

All seven proposed trailers are written, with `Board-Item` present only when the card has one and
`Card` only when there is an issue behind it. `Outcome` takes `succeeded` or `failed`;
**`needs-input` stays reserved and unreachable**, exactly as rule 9 says, because the agent
launches with its question tool switched off so an unattended run cannot hang.

Two rules about staging are worth recording, because both exist to stop a step lying about itself:

- **`understand` stages nothing, even when it edited files.** It was told not to edit. Sweeping up
  what it wrote anyway would hide the fact that it disobeyed, and would attribute those files to a
  step that never claimed them. They stay uncommitted and become part of `change`.
- **A `change` that left the working copy untouched is a failed step**, however confidently the
  agent reported success. Only the working copy can answer this: whether a model edits through the
  shell or through the file tools is the model's own habit, so its own account cannot be trusted.

### One thing that had to be discovered

Git's default commit-message cleanup **deletes every line beginning with `#`**. An agent writing
its summary in markdown produces those constantly, so the step commit is written with
`--cleanup=whitespace`. Without it, a step's record would quietly lose its headings.


## Addendum, 2026-09-10 — the human is at the ends; the middle guesses and declares

This closes the question rule 9 left implicit: whether an unattended run should ever be
able to ask. The decision and its reasoning are in `VISION.md` under the addendum of the
same date; the evidence from other tools is in `LESSONS_FROM_OTHERS.md`. What matters for
this record:

- **`needs-input` stays reserved and stays unreachable by design, not by accident.** Rule 9
  called that "the cost of a choice". It is the choice. The platform can still produce a
  run that is waiting on nothing — Claude Code refuses its question tool when run
  unattended, and through its programming interface has been seen to answer the question
  with an empty reply and carry on — so the vocabulary keeps the word. Nothing here
  designs toward producing it.
- **"Ask after, not during" already exists: it is the Assumptions list.** Every agent step's
  brief ends by demanding the guesses it made. That list *is* the mid-run question, asked
  at the end, where a reviewer is. It is therefore part of the contract of the brief, and
  a step that omits it has not finished cleanly.
- **The one gate still on the table sits between `understand` and `change`** — a pause
  where a person approves the plan before code is written. It is a gate at a fixed point,
  which is the shape this project allows; it is not a rule with a condition, which is the
  shape it rejects. Not built until a run has finished end to end.
- **If a waiting step ever resumes, the answer is pinned to the step commit it answers,
  never to "the run".** Orca's mailboxes lacked that pin and delivered answers to restarted
  ghosts of the process that asked. This narrows the last item under "Still open" rather
  than resolving it.
- **When a run ends, everything attached to it ends.** Orca's finished tasks showed "needs
  input" indefinitely because some ways of ending skipped closing their questions. Today
  nothing hangs off a run except its commits, so this costs nothing; it is written down
  for whenever something does.


## Addendum, 2026-10-03 — `check` runs the whole repository and the plan's own check

Changed by #219. Since #199 a writer runs only the narrowest test, so a `check` that tested only
"the part of the repository the change touched" meant the whole suite never ran in a run at all.
The brief now tells the agent to build the whole repository and run its whole test suite, as the
repository describes them. It leaves out only a suite that needs an opt-in flag or a credential,
and names each one it left out on a line of its own.

`check` is also handed the plan, and runs the plan's `Verify:` check — the commands on that line
and the lines under it — once. Its reply gains a `Verify:` line saying whether that check ran and
how it went, and a passing step's sentence carries that line — or "Verify: not reported." when the
reply has no readable one — so a pull request never reads a bare "passed" over a check that was
not run. A check that could not be run here, because it needs a browser, a person or a service, is
said rather than skipped, and does not on its own fail the step.

What stays the same is the principle above: the repository is asked, not configured. The brief
still names no one repository's build, flag or command, and where the repository has a lockfile it
installs dependencies from it without changing it, and names it if it changed anyway.


## Still open

Deliberately unresolved. Each is a decision not yet made, rather than a detail nobody
thought about:

- **Retry policy.** For now a failed step stops and asks a human, which the failed commit
  makes answerable. Automatic rules should come from watching real failures.
- **Parallel sub-steps.** Ruled out for now under rule 6, revisitable with evidence.
  *Narrowed 2026-10-13: a review round's reviewers run side by side (ADR-013 §5); steps that
  edit still do not.*
- **Size guardrails beyond the depth cap.** Measure first.
- **The trailer field names**, and which of them are required rather than optional.
- ~~**Whether a trailer should record what *caused* a step** — the card, a person resuming,
  a retry — as distinct from `Agent`, which records who performed it. Orca recorded the
  performer and not the cause, and its own coordinator was mistaken for a worker underneath
  itself. Cheap to add before real runs exist; added 2026-09-10 to the list, not decided.~~
  **Closed 2026-09-14 by `ADR-003-steps-pushed-and-runs-resumed.md`:** yes — the `Cause`
  trailer, with `card`, `person` and a reserved `retry`.
- ~~**Whether anything outside the branch indexes runs**, and what minimum it would hold.~~
  **Closed 2026-09-11 by `ADR-002-remembering-runs.md`:** yes, something does, and the
  minimum is named there. Rule 1 of this record is untouched — live output stays streamed
  and disposable, and a run's step history stays in its own branch. What is stored outside
  is the index and the few things that live nowhere else.
- ~~**How a `needs-input` step resumes** once one can exist — a fresh session handed the
  question and the answer, or the original session resumed with its memory intact. The
  second keeps more but puts the run's memory in the agent's session store rather than in
  these commits, which cuts against the argument this record is built on.~~ **Closed
  2026-09-14 by `ADR-003-steps-pushed-and-runs-resumed.md`**, for every kind of resume and
  not only this one: a fresh session, started from the last checkpoint commit. The session id
  is recorded so that the second option can be built later if a real failure shows the first
  loses too much; it is not built.
