# Vision — what this tool is for

Written 2026-09-06. This is **intent, not status.** For what actually works today,
read `MVP.md`.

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

This part is the MVP. See `MVP.md`.

## 2. Verify — gates the work has to pass

An agent finishing is not the same as an agent being right. Between "the agent
stopped" and "this counts", something must build it, test it, review it, and put a
human in front of it. That shaped sequence — build, verify, review, approve, merge —
is the second part.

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

## How the parts relate to the MVP

The MVP is **the first part, working end to end** — see the board, run an agent on a
card, watch it, land the result. Nothing from parts two or three is in it.

That ordering is deliberate. Verification and visualisation are both improvements to a
loop that does not exist yet. There is no point gating output nobody can produce, or
drawing changes nobody has made.

## What this is not

- **Not a portal joining the three KnowledgeNetwork repositories.** They are
  independent domains that share a name and a pool of ideas. Part two borrowing from
  the sibling is borrowing, not integration, and it does not make either repository
  depend on the other.
- **Not a return to the code-graph project.** Part three gives the analysers a
  destination; it does not un-park them or restart the direction this repository
  pivoted away from on 2026-09-06.
- **Not a workflow engine.** See part two.
