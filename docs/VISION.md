# Vision — what this tool is for

Written 2026-09-06. This is **intent, not status.** The first part of it, the MVP, was
built and finished; its record is archived at `archive/MVP.md`. For what works today, see
the repository `README.md`.

## The premise

Three parts, and the tool is the loop they make:

1. **Something visual to orchestrate from** — you dispatch and steer agent work by
   looking at a picture of it. Today that picture is a kanban board.
2. **Something gated to verify with** — an agent's output is not trusted on arrival.
   It passes through checks before it counts. The only working version of this today
   lives in the sibling repository.
3. **Something analytical to see the change with** — after the agent has worked, a
   code analyser turns what it did into a picture of what it touched.

Put plainly: **work goes out as a picture and comes back as a picture.** You start
from a visual surface, the machinery checks the result, and the result returns to you
in a form you can see rather than a diff you have to read. The loop closes when the
third part feeds the first.

That is the whole premise. Everything below is detail about the parts.

## Who this is for, and how big it gets

**Reversed 2026-10-09 by `ADR-012-connectors-not-a-host.md`:** the tool is for a team and for
other people who set it up themselves, each person on their own machine, with no accounts, server
or shared store of its own. The section is kept as the record of the position that reversed.

Added 2026-09-08. **This is a personal instrument, and it stays small.** One person —
whoever owns the board — on one machine. Not a product, not a service, not something
other people install.

That is a scope rule with teeth, and it settles arguments in advance:

- No accounts, no multi-user anything, no hosting, no permissions model. The tool runs
  where its owner runs it and borrows the machine's existing GitHub login.
- **Breadth is never a reason to build.** Supporting a second agent CLI, or plugging
  into somebody else's host, has to earn its place by making *this* person's judgement
  better. Reach is not an argument here.
- Where the choice is between "more capable" and "still small enough to hold in your
  head", small wins.

## The two goals, and the one means

Added 2026-09-08. The three parts are not equals. **Two are the point; one serves
them.**

1. **See the fleet.** Many agent runs at once, as a picture — what is queued, what is
   moving, what is stuck, what has landed, and which one looks unlike the others. Part
   one. The founding observation behind this repository is that the tools which *run*
   agents well still show you one conversation at a time.
2. **Understand what changed.** Judge an agent's work **without years of training as a
   software developer.** Part three, restated with the measure moved: success is not
   that an analyser produced a graph, it is that the person looking at it understood
   what the change does and whether anything about it looks wrong.

**Verification — part two — is a means, not a goal.** A check that runs by itself is
one fewer thing anyone has to judge by eye. That is its entire justification here.

Those two goals also say what a picture is *for*. Judging one change at a time in a
diff viewer is the developer-shaped workflow this tool exists to avoid. Judgement
comes from comparison — this run took four times as long as the others, this one
touched forty files where the rest touched three — so a board of many runs is itself
a visualisation of code change, just at a wider zoom. The fleet view and the
comprehension view are the same instrument at two distances, which is why neither can
be split off and built alone.

## 1. Orchestrate — a picture you drive from

The claim being tested is that agent work should be **dispatched and watched from a
visual surface**, not typed into a prompt and waited on. You should be able to see
what is queued, what is running, what is waiting on you, and what has landed, in one
view — and start work by acting on that view.

Today that surface is a **kanban board**, drawn from a real GitHub project. Kanban was
chosen because the columns already exist in GitHub and map cleanly onto the states
agent work actually has: not started, running, needs a human, done.

**Kanban is the current instance, not the destination.** If a different picture turns
out to fit better — a dependency graph, a timeline, a map of a codebase with work
pinned to regions — that is a change of surface, not a change of premise. What must
survive any such change is the rule underneath it: *GitHub owns the work, this tool
owns the running of it.* The picture is a projection of state GitHub already holds.

This part was the MVP — the first part, working end to end — and it is complete. Its
record is archived at `archive/MVP.md`.

## 2. Verify — gates the work has to pass

An agent finishing is not the same as an agent being right. Between "the agent
stopped" and "this counts", something must build it, test it, review it, and put a
human in front of it. That shaped sequence — build, verify, review, approve, merge —
is the second part.

*(Changed 2026-10-13 by the owner: part two is in progress, built in this repository. See the
addendum of that date on part two.)*
**The only working version of this today is in the sibling repository**, plain
`KnowledgeNetwork`. It holds a Python pipeline that drives Claude Code and Codex
through gated pull requests, and it has already answered questions this repository has
not asked yet: what a gate is allowed to reject, where a human is inserted, what the
agent is forbidden from doing.

That last one already crossed over. The rule that **the agent edits files and nothing
else** — every git and GitHub action being deterministic code we wrote — was reached
there first and is load-bearing here.

**What is undecided:** whether the verification workflow moves into this repository,
is rebuilt here in C#, or stays in the sibling and is called across. Nothing has been
committed to. What *is* settled is that this tool does not grow a second orchestration
runtime alongside the sibling's, and that no workflow *engine* gets added — GitHub's
issue → branch → pull request → review → merge is already a durable state machine, and
a second checkpoint store buys complexity rather than safety.
*(Settled 2026-10-13 by the owner: what was undecided is decided. Verification is built here, in
this tool's own code, as a run's loops; the addendum of that date on part two.)*
*(Narrowed 2026-10-04: the tool may have one engine of its own, which decides what follows an
event inside a run by rules written in its code. GitHub's flow still owns the work, and a
person's workflow is still a list. See the addendum of that date.)*

## 3. See the change — an analyser that draws what moved

When an agent changes code, the honest question is *what did that actually touch?* A
diff answers it in text, at the level of lines. It does not tell you which parts of
the system are now downstream of the change.

This repository already contains the machinery for a better answer: roughly ten
thousand lines of **Roslyn analysers** — the compiler's own understanding of C# —
covering control-flow graphs, class relationships and file dependencies. They are the
one genuinely hard-to-reproduce asset here.

Their job in this vision is to **translate code changes into visuals**: take what an
agent changed and render what it reaches, so that reviewing agent work is something
you look at rather than something you read.

**A caveat recorded 2026-09-08, because the plan otherwise assumes too much of them.**
A call graph answers a *developer's* question. "This method reaches that method" only
helps someone who already knows which method matters, and there is a real gap between
that sentence and "this might break signing in". No compiler closes that gap. So the
analysers are **a source for comprehension, not comprehension itself**, and they are
not the first thing to reach for. Cheaper answers cover most of the real questions:
did the change do what the card asked, did it touch anywhere unexpected, is it bigger
than one card's worth, did it quietly weaken something protective, does it still
build. Where a picture clearly wins is **shape and blast radius at a glance** — "three
files in one corner" against "forty files across everything" is instant as a picture
and slow as a list.

They are **parked**, and parked is the right state for them. The reason for parking
still holds: the shape of the answer should emerge from what agents and reviewers
actually ask for, rather than being designed up front and handed over as a pre-built
graph. That points at analysis reached through queries — "what calls this", "what would
this change touch" — rather than a graph pipeline running ahead of the question.

Two constraints survive from the earlier direction and must not be lost if this wakes:

- **Generated files are compilation inputs, never graph nodes.** Promoting them to
  nodes is what made every downstream edge junk in an earlier attempt.
- The unresolved hard problems are parked with the analysers, not solved: stable node
  identity across versions, approximated versus real-build references, and whether
  nodes are types or members.

## The MVP was part one, and it is complete

**Added 2026-09-18.** The MVP was **the first part, working end to end** — see the board,
run an agent on a card, watch it, land the result. It was built and finished, its last gap
closing on 2026-09-11, and it is no longer the boundary this project is judged against. Its
record — the done-test, the four capabilities and their status — is archived at
`archive/MVP.md`.

Being past the MVP does **not** promote parts two or three. Verification and visualisation
remain **candidates, not a schedule**, and nothing here starts them. Both are improvements
to a loop that now exists, which is a reason to consider them rather than an instruction to
build them. What changed on 2026-09-18 is only that part one is behind us instead of in
front of us.
*(Narrowed 2026-10-13 by the owner: part two is in progress; part three stays a candidate. The
addendum of that date on part two.)*

## What this is not

- **Not a portal joining the three KnowledgeNetwork repositories.** They are
  independent domains that share a name and a pool of ideas. Part two borrowing from
  the sibling is borrowing, not integration, and it does not make either repository
  depend on the other. Noted 2026-09-08: the family resemblance is real — every
  KnowledgeNetwork project is about turning something opaque into something you can
  navigate by looking at it — and that shared *idea* is exactly why the boundary has
  to be stated rather than assumed. Recognising the same problem in two repositories
  is not a reason to join them.
- **Not a return to the code-graph project.** Part three gives the analysers a
  destination; it does not un-park them or restart the direction this repository
  pivoted away from on 2026-09-06.
- **Not a workflow engine.** See part two. *(Narrowed 2026-10-04: not one a person programs.
  The tool's own engine, which decides what follows an event inside a run, is allowed; see the
  addendum of that date.)*
- ~~**Not a product.** Added 2026-09-08. See "Who this is for" above: one person, one
  machine. Anything justified by other people wanting it is out of scope by
  definition.~~ **Reversed 2026-10-09 by ADR-012:** other people may run it, but it is
  still not a hosted service.

## Addendum, 2026-09-10 — the reader is a programmer, and the human stands at the ends

Two decisions, reached after reading how Orca, GitHub Copilot's coding agent, OpenAI's
Codex, Devin and Claude Code itself each handle the moment an agent does not know what
you meant. The evidence is in `LESSONS_FROM_OTHERS.md`. This addendum changes what the
two goals above *mean*; it does not change the premise, the scope rule, or the ordering.

### The second goal is for a programmer, reading a picture beside the code

The second goal above says: judge an agent's work *without years of training as a
software developer*. **That is withdrawn.** The reader is a programmer. What changes for
them is not that the code goes away — it is that they reach the accept-or-reject
decision from a picture and confirm it in the code, instead of rebuilding the picture
in their head from a wall of text.

The measure of success moves with the reader. It is no longer "a non-expert
understood"; it is **the reviewer decided faster, and was surprised less, than the diff
alone would have allowed.** That is a smaller claim, and it is one the person this tool
is for can check on themselves.

The premise line therefore reads with one word changed: work comes back as a picture
*beside* the diff, not instead of it. The diff is the evidence. The picture says where
in it to look.

Why withdraw it: a non-expert who keeps solving a problem becomes an expert in it, and
any notation invented to spare them becomes its own discipline — that is the story of
UML. The guard below is the answer to that worry, and the withdrawal is its premise.

### The human stands at the two ends of a run, never in the middle

There are four things that can happen when an agent does not know what you meant: it
guesses and carries on; it stops and asks a person; it asks another machine; or it
gives up and something retries. Every product studied lets a human be consulted
**before** the run (the card, or a plan to approve) or **after** it (the pull request),
and none of the unattended ones lets the agent ask *during*. The one tool that built a
mid-run channel with a machine answering — Orca — spent three of its last five schema
repairs on that channel.

So the rule, stated for this tool:

- **Before:** the person shapes the work by writing the card. The board's *Ready*
  column is that door.
- **During:** the agent guesses and writes each guess down. The "Assumptions" list
  every agent step is told to end with is that rule made concrete, and it is a
  contract of the task brief rather than decoration.
- **After:** the person judges the finished result at the pull request. The board's
  *In review* column is that door.
- **A second agent, if one ever joins, reviews a finished result.** It never answers a
  live question. That is how Copilot and Codex each use their second agent, and it is
  why "Codex as a reviewer" is the likely second CLI and "Codex as an answerer" is not.

Why the ends and not the middle: nobody is at the keyboard for an unattended run — that
is what unattended means, and a fleet is unattended by definition. A question asked
then either hangs the run, is swallowed into a hidden guess, or needs a machine built
to answer it. A question asked at either end lands where a person already is, and costs
no machinery at all.

The reserved `needs-input` outcome in `ADR-001-step-commits.md` stays reserved. It
exists because the platform can produce that state; it is not something this tool
designs toward.

This also settles what "flexible stages" may mean. ~~**The five steps stay fixed.** No
card, repository or configuration reorders them.~~ **Superseded 2026-09-14 by
`ADR-004-steps-are-an-editable-list.md`:** the steps are a linear list a person edits, chosen
from fixed kinds; what stays fixed is that no step has a condition. The one variable point still on the
table is a pause between *understand* and *change*, where the person approves the plan
before code is written — a gate at one fixed point, as Devin and Claude Code's own plan
mode do. It is not to be built until a run has finished end to end and the plan step's
real output has been read.

### The guard against a new notation becoming a discipline

The caveat recorded under part three on 2026-09-08 still stands in its first half:
cheaper checks come first. Its second half — that a call graph answers a developer's
question and no compiler closes the gap to anyone else — describes a gap that no longer
exists, because the reader is now a developer. What replaces it is a guard with two
rules:

- **Every picture is generated from the code at the moment it is asked for, and none is
  maintained by hand.** UML failed because it was a second description of the system
  that people had to keep in step with the first. A picture nobody writes and everyone
  only reads cannot rot the same way.
- **Every picture is drawn to answer one question: should I accept this change.** A
  general picture of the code is exactly what this repository pivoted away from. The
  pictures that have survived in practice — a commit graph, red and green test results,
  a diff — are all glued to a decision someone had to make anyway.
  *(Noted 2026-12-05.)* `ADR-016-an-ai-reaches-the-tool-through-one-mcp-server.md` keeps this for
  pictures of the code, and adds pictures of what the tool itself holds (runs, steps, cards,
  spending), which need not answer that one question.

People will still have to learn to read the pictures. That is accepted. Programmers
learned to read commit graphs.

### The two views share one reader

The section on the two goals says the fleet view and the change view are one instrument
at two distances. With the same programmer reading both, that is stronger, not weaker:
"this run touched forty files where the others touched three" and "this change reaches
these three corners of the code" are the same kind of fact — the shape of a change — at
two zoom levels. Nothing in this addendum splits them.

## Addendum, 2026-09-11 — local, self-hosted, and seen; and what may be tuned

Two decisions. The first says where this is heading and, more usefully, what it is
*not* competing on. The second settles a question left open when "customisable
workflow" was first raised. Neither changes the premise, the scope rule, or the
ordering of the three parts.

### The destination is local language models and locally hosted setups, driven from a picture

Stated 2026-09-11. This is the differentiation claim, and it is written down so that
future scope arguments have something to be measured against.

**A review gate is not the difference.** It is worth being blunt about this, because
it is the obvious thing to reach for and it is already taken. GitHub's coding agent
takes an issue and opens a draft pull request. GitHub's code review puts an agent on a
finished pull request. Codex reviews its own work the same way. Devin asks a person to
approve a plan before it writes code. A tool whose claim is "it has a review gate" is
claiming something four products already ship, and it would spend its whole life
chasing their release notes — which is exactly the treadmill that stopped
`vibe-kanban`.

*(Noted 2026-10-12.)* This still holds as a claim about what sets the tool apart, and it does
not stop the tool reviewing. The review loop was built under ADR-008, and automating the
owner's own review is milestone 2 of `IMPLEMENTATION_ORDER.md`, because it takes a job off the
owner, not because a review gate is new. ADR-012 adds a second thing no vendor has reason to
copy, beside the local-models position below: "a workflow that crosses vendors, such as one
vendor's agent writing and another's reviewing", run by a local tool with no service of ours to
trust.

What none of them offer is a tool that runs **local models** on **hardware its owner
controls**, watched from **a picture rather than a transcript**. That is the position
this is for. It is not a better version of what they do; it is the case they have no
reason to serve, because their incentives run the other way.

*(Noted 2026-12-05.)* `ADR-016-an-ai-reaches-the-tool-through-one-mcp-server.md` narrows "a
picture rather than a transcript": the picture stays, a conversation is added beside it, and an
AI the person is talking to may change which picture is on the screen. The tool still draws every
picture itself. Whether the conversation later becomes the main screen is not decided.

**Why this is consistent with "not a product", and not a softening of it.** The scope
rule added 2026-09-08 still holds in full: one person, one machine, no accounts, no
hosting, no multi-user anything. Local and self-hosted is not a market position that
smuggles a product back in — it is that same scope rule taken seriously enough to
follow into the model layer. A personal instrument that cannot work without somebody
else's API key is only half a personal instrument. The claim is used here as **a filter
on scope**, not as a reason to build for other people. "Other people would want this"
is still not an argument.

**Reversed 2026-10-09 by `ADR-012-connectors-not-a-host.md`; marked 2026-10-12.** "One
person, one machine" and "not a reason to build for other people" above no longer hold: the
tool is for a team and for other people who set it up themselves, and "other people would want
this" is an argument again, within ADR-012 §1. What still holds is no accounts, no hosting and
no server of the tool's own; each person runs their own copy, and what they share goes through
the forge.

**What it does not mean, and what it does not schedule.** The MVP is still Claude Code
only. Nothing here un-parks that rule or licenses a second agent host, and a local model
is a destination rather than a plan — the same distinction already applied to the parked
analysers. What the claim does is settle arguments in advance: a feature that only makes
sense against a hosted, remote, text-first setup has to justify itself against this, and
"the competitors have it" is not that justification.

**Superseded 2026-09-18 by `ADR-006-agent-identity-is-per-step.md`.** "The MVP is still
Claude Code only" above is no longer true: the tool runs **two agents** — Claude Code, still
the default, and opencode — and the agent and model belong to a step, with a run carrying
only a default. A second agent earned its place the way the scope rule above allows:
comparing runs is how a person judges them, and that needs the difference visible. The rest
still holds — a local model is a destination rather than a plan, this is not a schedule, and
the parked analysers stay parked.

**Narrowed 2026-10-09 by `ADR-012-connectors-not-a-host.md` §7:** a local model is reached
through a coding-agent harness running on the person's computer, never by the tool calling the
model itself.

**The test it gives.** For any proposed piece of work: does this make the local,
self-hosted, looked-at case better? Work that only improves the hosted-and-remote case
is somebody else's work.

### What a person may tune is quantity, never shape

**Reversed in part on 2026-09-14 by `ADR-004-steps-are-an-editable-list.md`.** The order and
membership of a run's steps are now the person's to edit, as a linear list chosen from fixed
kinds. The sentence below that still holds is the last one: a condition is not theirs to add.
The section is kept as the record of the position this reversed.

Stated 2026-09-11, settling what "customisable workflow" was allowed to mean.

The 2026-09-10 addendum already fixed the shape: the five steps stay fixed, nothing
reorders them, and the one variable point on the table is a gate at a fixed position.
`ADR-001-step-commits.md` puts the same rule more sharply — a gate at a fixed point is
the shape this project allows; a rule with a condition is the shape it rejects, because
a condition is a workflow engine with the name filed off.

So what is left to tune is **how many, not what order**:

- **How many agents** work a card.
- **How many rounds** of agent review happen before a person is required. Three is the
  borrowed number, from the automatic-retry ceiling in `LESSONS_FROM_OTHERS.md`, and it
  is borrowed rather than measured.

~~Nothing else. Not the order of the steps, not which step is skipped,~~ not a condition
under which a different path is taken. **The struck part was reversed 2026-09-14; the rest
stands.**

**And which of those knobs is worth exposing is to be learned from running it, not
decided now.** Both numbers are written here as the *category* of thing that may be
tuned. Whether either should actually be a setting — rather than one measured default
nobody is asked about — is an open question, and the honest way to answer it is to run
the tool with fixed numbers and find out where they chafe. Narrowing the choices is
agreed; exactly where to narrow is not yet known, and guessing it is the pre-design this
project moved away from.

## Addendum, 2026-09-14 — the list is the person's, the ends are the person's, the machine is one

Three decisions, reached in one conversation about what a run has to leave behind for a
person to trust it. The records are `ADR-003-steps-pushed-and-runs-resumed.md` and
`ADR-004-steps-are-an-editable-list.md`; this addendum says what they change about intent.

### The steps of a run are a list the person edits

The 2026-09-11 rule — quantity, never shape — is reversed in part. A run's steps are a
**linear list chosen from fixed kinds**: prepare, plan, edit, check, review, approve, land.
The person edits which steps a run has and in what order, between a prepare that is always
first and a land that is always last. What does not change: **no step has a condition.** A
list you can edit is configuration; a step that decides where to go next is a workflow engine,
and that line holds. The human still stands at the two ends and never in the middle.
*(Since 2026-09-27 the person edits the workflow a run copies, never a started run's list; only
the tool changes that — ADR-004's addendum of that date.)*
*(Narrowed 2026-10-04: the line holds for the list a person edits. What follows an event inside a
run is decided by the tool's own engine, by rules in its code; see the addendum of that date.)*
*(Narrowed 2026-10-13: a Check and a Review of the change come only as one sealed review block; the
addendum of that date.)*

Why the reversal is safe for the picture: a run copies its list into its own record the moment
it starts, so every step is still drawn before it runs, and an old run still shows the steps
it actually had. What it weakens is comparability across runs that have different lists; the
board answers that by grouping runs by the *kind* of step they are at.

### Trust comes from what a run leaves behind, read from the top down

The person is needed at two doors, writing the card and judging the result, and a fleet is
unattended between them. So what a run leaves behind is the only account of it, and it is kept
at three depths: the **row** in the run store says what happened, step by step, in one sentence
each; the **branch on GitHub** says what was produced, one pushed commit per step including
every attempt and every assumption the agent wrote down; and the **transcript** says why, and
stays disposable. A person glancing at the fleet reads the first. A person or a second agent
judging a result reads the first two. Nobody needs to have watched.

**Narrowed 2026-10-07 by `ADR-011-a-runs-lasting-record-is-its-pull-request.md`; marked
2026-10-12.** The lasting record is the pull request: its pull ref keeps every step's commit, and
its description says what happened. The row is working memory, let go once the pull request
merges (today when the tool's own merge button merges it; a merge made elsewhere, and a pull
request closed on a finished run, wait for #90). The branch goes by the repository's own
delete-on-merge setting.

Two consequences are now rules. **Every step is pushed as it finishes**, not only the last, so
the branch on GitHub is never more than one step behind. And **a run is retried in place**: a
failure, a cancel or a restart ends an attempt, not the run, and a retry continues the same run from its
last checkpoint on the same branch.

### One computer, one person, one running copy of the tool

Reaffirmed as a filter, and stated more sharply than before: **nothing here is designed for a
second machine.** Reasoning across computers is a different and harder problem, and this
project does not have the resources to design for it now. Any argument that begins "but from
another machine" is out of scope by definition, including as a reason for pushing — the reason
to push is that GitHub is where the person already looks, and that the local copy is
deletable by design.

**Narrowed 2026-10-07 by `ADR-011-a-runs-lasting-record-is-its-pull-request.md`:** the tool is
now internal, and a finished run is read from GitHub on any computer. Each run still has one
writer, the computer that ran it.

**Narrowed again 2026-10-09 by `ADR-012-connectors-not-a-host.md`:** several people now run the
tool, each on their own computer, and what they share goes through the forge.


## Addendum, 2026-09-24 — asked between two steps, never inside one

The 2026-09-10 rule, *the human stands at the two ends of a run, never in the middle*, is
narrowed by `ADR-008-loops-live-inside-a-stage.md`. A run's review loop, and its merge at Land,
may pause at a step the tool inserts and ask the person one question about finished work. *(Also
at a pause outside a loop, and one question per reason: the addendum of 2026-10-13, and ADR-013 §5
and §8.)* The
person continues with an answer, accepts the work as it is, or stops the run. What the rule
protected still holds: no agent asks during its session, no machine answers a question, and no
two agents talk while they work. A paused run waits the way a gate does, with nothing alive, and
the answer is a file sealed by a commit.

## Addendum, 2026-10-04 — one engine decides what follows an event; the person's list stays a list

Asked for by the owner on 2026-10-04, after an audit found that the code deciding what a run does
next had spread across several places, each deciding in its own way. This addendum narrows "not a
workflow engine" in part two, in "What this is not", and in the addendum of 2026-09-14. It does
not change the premise, the scope rule, or the ordering of the three parts.

### The tool may have one engine of its own

Things happen to a run: a step ends with a verdict, a check fails, a person answers a pause, a
person stops or discards the run. After each one, something decides what follows: which steps are
added or dropped, and what else the tool does about it. That was decided in several places, so
every new loop had to be threaded through all of them. It may now be decided in one place: an
engine that is told what happened and answers what follows.

### What still keeps it from being the workflow engine this document rejected

- **Its rules belong to the tool and are written in its code.** A person does not write them, and
  no card, repository or setting adds one. A new rule arrives the way ADR-008's loops did: by a
  decision record and a change to the code. What a person may set is still a quantity *(or a level
  picked by name: the addendum of 2026-10-13)*, such as
  how many rounds a review runs before it pauses (the addendum of 2026-09-11).
- **The person's workflow stays a list.** No step in it has a condition (the addendum of
  2026-09-14). The engine reacts to what happened in a run; it never reads the person's list as a
  program.
- **GitHub still owns the work.** The issue, the branch, the pull request, the review and the
  merge stay where they are. The engine decides what the tool itself does next inside a run, and
  it keeps no record of its own: what it decides is written into the run's record, which already
  exists (ADR-002, ADR-009).

### Built in parts, in one shape, so that it can be drawn

*(Added later the same day, at the owner's request.)* The engine is the whole of what runs a run:
it walks the steps and coordinates the agents, git, GitHub and the board around them. It is made
generic one part at a time. The loops come first (#268); stopping, resuming, discarding and merging
may follow as parts of their own, each on its own card.

Each part is described in one shared shape, as data the engine reads rather than logic spread
through the code, so that in the long term what the engine does can be drawn as a graph: a loop as
its steps and the arrows between them, and a run as one walk through that drawing. This is part
one's picture turned on the tool itself (a graph may serve where the board does not), and part
three's measure applied to it: a person should understand what the tool did to their card without
reading its code. It is a theme this project shares with the other KnowledgeNetwork projects —
what is known is drawn as a graph — and nothing more than a theme: no code is shared.

The drawing is for looking, not for programming. The person's list stays a straight line in it,
and the engine's loops are the tool's own arrows beside it. Nothing in the drawing is something a
person edits, and the three rules above still hold. Drawing it is not scheduled; this records the
direction, so that each part is built in a shape that allows it.

### What this does not decide

This permits the engine; it does not design it. Which events it answers, how it gathers its
rules, and what a stop or a discard sets off are decided in its own record. The human still
stands at the two ends of a run, and is asked between two steps only where a loop pauses (the
addendum of 2026-09-24). *(Or at a pause outside a loop: the addendum of
2026-10-13.)*

## Addendum, 2026-10-13 — pauses outside a loop, a level picked by name, and a sealed review block

`ADR-013-reviews-run-to-agreement-and-loops-end-on-progress.md` (#328, milestone 2) and
`ADR-014-a-conflict-judge-watches-each-run.md` narrow three sentences above, and nothing else:

- **"Asked between two steps only where a loop pauses"** gains the pauses outside a loop (ADR-013
  §8): a run also pauses, between two steps, when it reaches its cost ceiling (ADR-013 §7) and when
  the conflict judge, an agent that watches each run on the side, asks the person (ADR-014). Each is the same decision, with the same three
  choices, and none fails the run; no machine answers. *(Narrowed 2026-10-13 by ADR-010's addendum
  on locked files: a run also pauses after a step whose commit held locked files, with its own
  choices, Allow, Drop and Pause run.)* *(Changed 2026-10-14 by ADR-014's addendum of that date:
  not after the step but in the one pause at the conflict judge's next moment, which carries every
  concern and is asked again until each is answered or the person ends it.)*
  *(The cost ceiling is parked, 2026-10-13: ADR-013's addendum of that date on the cost
  ceiling.)*
  *(Withdrawn 2026-12-09 by the owner, #859: ADR-013's addendum of that date; no cost ceiling is
  built, so a run does not pause for cost.)*
- **"What a person may set is still a quantity"** gains one kind: a strictness level, picked by
  name from rows fixed in code (ADR-013 §3). A level chooses among shapes fixed in code, one reviewer
  or two and a review at Land or none; a person never writes a level, and never shapes a loop. The
  example above, "how many rounds a review runs before it pauses", is now part of each level.
- **"The person edits which steps a run has and in what order"** (the addendum of 2026-09-14): a
  Check and a Review of the change come only together, as one sealed review block, tests first and
  reviews after,
  which a person places or leaves out but never takes apart or reorders (ADR-013 §1). The loop
  inside it is the tool's, like every loop.

## Addendum, 2026-10-13 — part two is in progress here

Decided by the owner on 2026-10-13. Verification, part two, is no longer a candidate: it is in
progress, and it is built in this repository, in the tool's own code, as each run's loops. The
Check, the review loop and its decisions, the Land loop and the merge button exist today
(ADR-008); the sealed review block, the second reviewer and the conflict judge are decided and
being built (ADR-013, ADR-014, milestone 2 of `IMPLEMENTATION_ORDER.md`).
*(Changed 2026-11-01, #552: milestone 2 is closed. The sealed review block, the second reviewer,
the strictness levels and the conflict judge exist today. The cost ceiling stays parked with all
cost work (#438), and the progress measure was replaced by the person's round limit (ADR-013,
addendum of 2026-10-28).)*
*(Withdrawn 2026-12-09 by the owner, #859: the cost ceiling is withdrawn, not parked; epic #438 is
cost reporting only.)*

- **This narrows** "What is undecided" in part two (it is built here, not moved or called across),
  and "candidates, not a schedule" in the MVP section (part two is scheduled; part three is not).
- **What stays:** verification is still a means, not a goal; the tool still grows no second
  orchestration runtime; and the sibling's pipeline is still where its first answers came from,
  kept as reference.
- **Part three, the analyser, stays parked**, as `CLAUDE.md` says.
