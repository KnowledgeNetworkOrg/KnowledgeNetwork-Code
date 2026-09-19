# KnowledgeNetwork-Code Orientation

**What this repo is, as of 2026-09-06:** a tool for running coding agents against a
GitHub-backed kanban board, and watching them work.

It reads cards from a GitHub project board, sends a coding agent to do one card inside
an isolated copy of a repository, streams that agent's progress live to a browser, and
opens a pull request when the work lands. The board is a **view of GitHub**, never a
second board that needs reconciling.

## The premise

Stated 2026-09-06. Full version in `docs/VISION.md`. Three parts, and the tool is the
loop they make:

1. **Something visual to orchestrate from.** Agent work is dispatched and watched from
   a picture, not typed into a prompt. Today that picture is a kanban board — kanban is
   the current *instance*, not the destination.
2. **Something gated to verify with.** An agent finishing is not an agent being right.
   The only working version of this today is the sibling `KnowledgeNetwork` repo's
   Python pipeline. Whether it moves here, is rebuilt here, or stays there and is called
   across is **undecided** — do not assume an answer.
3. **Something analytical to see the change with.** The parked Roslyn analyzers, whose
   job is to turn an agent's code changes into a picture of what they reach.

**Work goes out as a picture and comes back as a picture.** The loop closes when the
third part feeds the first.

**Where this is heading, stated 2026-09-11:** local language models on hardware its owner
controls, driven from a picture. That is the differentiation claim and it is a filter on
scope, not a plan; breadth is never a reason to build. The tool runs **two agents today** —
Claude Code, still the default, and opencode — and the **agent and model belong to a step**,
with a run carrying only a default (`docs/ADR-006-agent-identity-is-per-step.md`). A review
gate is explicitly *not* the difference; GitHub's and OpenAI's coding agents already review
their own pull requests. `docs/VISION.md` carries the full statement, including why this is
consistent with "one person, one machine" rather than a softening of it.

Part one — the MVP — is built and finished; its record is archived at
`docs/archive/MVP.md`, and it is no longer the boundary the tool is judged against.
Parts two and three are candidates, not a schedule: do not start work on them without
saying so.

**Settled 2026-09-08 — who it is for, and which parts are the point.** This is a
**personal instrument and it stays small**: one person, one machine, no accounts, no
hosting, no multi-user anything. Breadth is never a reason to build — supporting a
second agent host or another agent CLI has to make *this* person's judgement better,
or it is out.

Of the three parts, **two are the goal and one is a means**. The goals are **seeing
the fleet** (many runs at once as a picture — what is moving, what is stuck, which one
looks unlike the others) and **understanding what changed** (judging an agent's work
without years of training as a developer). Gated verification, part two, matters only
because a check that runs by itself is one fewer thing to judge by eye.

The two goals are one instrument at two distances, not two projects: judgement comes
from comparison, so a board of many runs is already a picture of code change at a wide
zoom. Do not propose splitting them apart. `docs/VISION.md` carries the full statement,
including the recorded caveat that the parked analysers are *a source* for
comprehension and not comprehension itself.

## The pivot, 2026-09-06

Until today this repo was "a graph of C# code derived by Roslyn, aimed at *what did this
change touch*". That work is **deferred, not abandoned, and not judged wrong.**

The reasoning: coding is now agent-driven, so Roslyn should eventually be exposed as
**tools an agent can call** — "what calls this", "what would this change touch" — rather
than as a pre-built graph handed to it. Let the useful shape emerge from what agents
actually ask for instead of designing it up front. Visualizing code shape is a deferred
problem; orchestrating agents is the live one.

Everything that used to sit under "Genuinely open" in this file — stable cross-version
node identity, approximated vs real-build references, member-level vs type-level
nodes — is parked with the analyzers. Do not resume it without saying so.

## Scope now

**Part one — the MVP — is complete.** Its record is archived at `docs/archive/MVP.md`,
and it is no longer the boundary the tool is judged against. What is built today:

- a kanban board synced from a GitHub project, **pull-based first** (poll, cache,
  render); webhooks and events are phase two, and are a change of trigger, not a redesign
- issues pulled from the project; card status written back as agents progress
- **Claude Code and opencode** as agents, Claude Code the default; the **agent and model
  belong to a step**, and a run carries only a default
  (`docs/ADR-006-agent-identity-is-per-step.md`)
- one isolated working copy per task, live streamed output, deterministic commit /
  push / PR

Not started, and deliberately **not scheduled** — `docs/VISION.md` carries the full
statement and the reasons:

- **part two, gated verification** — a means, not a goal; the only working version lives
  in the sibling `KnowledgeNetwork`
- **part three, drawing what changed** — the parked analysers' destination; they stay
  parked
- **a workflow engine** — rejected outright: GitHub is already the durable state machine
- **every other agent CLI** beyond the two above (a third is not scheduled; Codex as a
  reviewer remains the most likely candidate)
- **Claude Design ("design studio") integration** — the design-pull skill may move to user
  level so it is reachable, but this tool stays **isolated** from it: do not wire it in,
  do not design toward it

The two-agent work is live on the board: showing which agent did each step (`#121`),
choosing one (`#122`) and setting an agent up on this machine (`#114`). None of that is
part two — "two agents" is not "gated verification landed".

## The reference implementation

**vibe-kanban** (`BloopAI/vibe-kanban`) solved most of this: a kanban board where each
card runs a coding agent in its own git worktree, with live logs, diff review and PR
creation. Rust backend, React front end, ~28k stars.

**It is sunset.** Last commit 2026-04-24, and the final commits were literally "Add
README sunsetting banner" and "Sunset project routes to export-only page". Nothing since.
No fork has taken it over — every fork pushed after May 2026 is a personal copy with zero
stars. The two commits before shutdown were routine version bumps for the Claude Code and
Codex CLIs, which is exactly the treadmill that has now stopped.

So: **read it, do not depend on it.** It is Apache-2.0, so lifting code is legal with
attribution, and it is a frozen, high-quality answer to the fiddly parts — per-agent CLI
flags, the shape of streamed agent output, worktree cleanup edge cases. There is no
upstream to merge from. Do not plan around updates that will not come.

Its board was local-only with no GitHub issue sync, so its entire storage layer does not
apply here — GitHub holds task state in this design.

## Verified on 2026-09-06

Checked by running the commands, not by reading docs:

- `claude` CLI **2.1.263** at the time (**2.1.269** on 2026-09-11, with every flag below
  still present), supports `--output-format stream-json` (real-time streaming),
  `--resume <session-id>`, `--fork-session`, `--from-pr`, `--bg`. Streaming mode is what
  makes live monitoring possible; the blocking `--output-format json` mode does not.
- `gh` **2.95.0**, logged in as `alwaysmiddle`, token scopes include `project` and `repo`.
- GitHub project **"Knowledge Network - Code"** — project number **2** under user
  `alwaysmiddle`, node id `PVT_kwHOAn99mM4BdoR7`,
  <https://github.com/users/alwaysmiddle/projects/2/views/1> — is readable via GraphQL.
  Its `Status` single-select is already the kanban: **Backlog / Ready / In progress /
  In review / Done**. It also carries Priority (P0–P2), Size (XS–XL),
  Estimate, Start/Target date, and a Linked-pull-requests field. Held 1 item (issue #22).
- Toolchain present: .NET **10.0.204** (was 9.0.317 here; the upgrade landed in #49),
  Node **22.23.1**, npm **10.9.8**, pnpm **10.13.1**, Rust **1.86.0** (unused — the
  rewrite is C#). Every version in this list re-checked by running it on 2026-09-11.

Project boards are **GraphQL-only**; the REST API does not cover them.

## Shape of the build

Talk to GitHub by driving the `gh` CLI, behind an interface so it can be swapped for a
proper library later — it is already authenticated and handles the project-board GraphQL.
A small local database holds **execution** records (which agent ran, when, its log, its
worktree, its PR); it does **not** hold task state, because GitHub does. This was held off
while runs were still being built and is live again as of 2026-09-11 —
`docs/ADR-002-remembering-runs.md` says what it holds and, as deliberately, what it does
not. ~~Building it is issue #55.~~ **Built 2026-09-16:** #68, #69 and #70 finished #55, so runs —
and the working copies they name — survive a restart.

**The agent edits files and nothing else.** Git and GitHub operations are deterministic
code, never agent-decided. This rule was reached independently in the sibling
`KnowledgeNetwork` Python pipeline (`claude_agent.py` hard-blocks `Bash(git *)`,
`Bash(gh *)`, `Bash(docker *)`) and it carries over here.

No workflow-engine dependency. The gated flow — build, verify, review, human approval,
merge — is worth keeping as a *shape*, but GitHub is already the durable state machine
(issue → branch → PR → review → merge), so a second checkpoint store buys complexity,
not safety. **Since 2026-09-14 the steps of a run are a linear list a person edits**, chosen
from fixed kinds (`docs/ADR-004-steps-are-an-editable-list.md`); the line that still makes
this not a workflow engine is that **no step has a condition**. In the same decision, every
step is pushed as it finishes and a run resumes in place from its last checkpoint
(`docs/ADR-003-steps-pushed-and-runs-resumed.md`).

## An independent domain

Two sibling repos share the `KnowledgeNetwork` name: plain **`KnowledgeNetwork`** (a
subject-agnostic knowledge graph fed by many sources) and `KnowledgeNetworkThesisDemo`
(the teaching demo). **They are independent domains.** Nothing is shared — no package,
no build order, no repo feeding another.

One overlap is real and worth naming: the sibling `KnowledgeNetwork` holds a LangGraph
pipeline (`slice_agent.py`) that drives Claude Code and Codex through gated PRs. It is
the same problem space. It is **not** suitable as this tool's engine — it invokes agents
with a blocking capture that returns only when the whole run ends (nothing to watch), it
works in one shared working tree (no per-task isolation), and it runs one slice at a
time. Its *decisions* are worth borrowing; its *runtime* is not. Do not grow both.

That overlap is now named in the premise: the sibling holds the only working version of
**part two, gated verification**. Borrowing from it is intended. Depending on it is not,
and it does not make these repos one system. Where part two eventually lives is
**undecided**; do not write anything that assumes it.

## What is parked

The Roslyn analyzers in `KnowledgeNetwork.Domains.Code` — roughly 99 files and 10k lines
covering control-flow graphs, class relationships and file dependencies. **Keep them. Do
not delete them.** They are the one genuinely hard-to-reproduce asset here.

Their destination is **part three of the premise**: turning an agent's code changes into
a picture of what those changes reach. The route there is analysis reached through
questions asked — a tool server an agent or a reviewer calls — not a graph pipeline
running ahead of the question. A destination is not a schedule: they stay parked.

The analysers still compile. **Their tests were deleted on 2026-09-06** — 58 of them had
been failing since before the pivot, and they covered code nobody is changing, so the suite
reported nothing but its own age. That does not un-park the analysers and does not license
editing them untested: if they wake, they get tests written against whatever they are asked
to do then.

## What was deleted on 2026-09-06

Cleaned out with the pivot, so do not go looking for it and do not reinstate it without
saying why:

- the **file-browser front end** — file tree, code viewer, search, activity feed,
  sidebar, and a landing page whose green "System Status" ticks were hardcoded text
- **Redux**, whose only store held file-tree state; **chokidar** and the **Electron**
  shell that hosted the file watcher; **`@antv/g6`**, declared and imported by nothing
- the API's **source-analysis and graph-store endpoints** — they come back, in a
  different shape, only if the analyzers wake as agent-callable tools
- **`KnowledgeNetwork.Infrastructure`**, a project containing one empty six-line class
  whose name implied it held storage, and three test projects with zero files
- the **whole analyser test suite** — `src/tests/`, one xUnit project of about 6,000 lines,
  plus its shared builders and its entry in `KnowledgeNetwork.sln`. 58 of its tests had
  been failing since before the pivot; all of it covered the parked analysers. The
  interactive harness in `src/tools/` is **not** part of this and still stands

~~There is **no local storage of any kind**.~~ **Superseded 2026-09-11 by
`docs/ADR-002-remembering-runs.md`.** The rule was right when written, and it carried its own
exit condition: watch real runs first, then store the shape that turned out to matter. Real runs
now exist, and a machine shutdown with runs in flight lost which pull request came from which
run, what each step said, and where each working copy was. Runs are now kept locally. GitHub
still owns task state and this tool still owns run state; they never write the same field.

**There is one test project again, added 2026-09-08** —
`src/tests/KnowledgeNetwork.Orchestration.Tests`, covering the orchestration code only. It is
not a reinstatement of what was deleted: that suite tested the parked analysers and had been
failing for months, while this one tests code that is being written right now. It runs in about
two seconds. **Two** tests in it launch a real agent and are off unless asked for, because they
spend allowance — set `KN_RUN_AGENT_TESTS=1` to include them; one proves output arrives while the
agent works, the other takes a card through plan, edit and check end to end. The analysers stay untested and stay
parked.

**The constraint that must survive if the analyzers ever wake:** generated files are
compilation *inputs*, never graph *nodes*. Promoting `GlobalUsings.g.cs` and friends to
nodes is what made every downstream edge junk in `codebase-memory-mcp`.

## Where the knowledge lives

| Source | Holds | Trust |
| --- | --- | --- |
| GitHub issues + the project board | current work | highest |
| this file | the premise, the pivot, and where scope stands | highest |
| `docs/VISION.md` | the three parts, and what is undecided | highest — but it is *intent*, never status |
| `CONTRIBUTING.md` | how code is written: names follow the domain, tests are named `Member_Context_ExpectedResult`, and a test class and its file are named after the class it tests | highest — follow it in every change |
| `AGENTS.md` | points agents other than Claude Code, such as opencode, to `CONTRIBUTING.md` and to this file | high — a pointer; it holds no rules of its own |
| the code and its comments | what the analyzers actually do | high |
| `docs/ADR-001-step-commits.md` | how one step of a run hands work to the next | highest — a decision, with its open parts named |
| `docs/ADR-002-remembering-runs.md` | why runs are stored locally after all, and what is stored | highest — a decision; it supersedes the "no local storage" rule |
| `docs/ADR-003-steps-pushed-and-runs-resumed.md` | every step is pushed as it finishes; a run is a lineage that resumes in place; what a run leaves behind and who reads it; the restart rule keyed on the performer | highest — a decision, 2026-09-14, with its open parts named |
| `docs/ADR-004-steps-are-an-editable-list.md` | a run's steps are a linear list a person edits, from fixed kinds; why that is data and not schema; why Entity Framework stays out and what would bring it in | highest — a decision, 2026-09-14; it reverses the "five fixed steps" and "quantity, never shape" rules |
| `docs/ADR-005-what-a-run-holds-and-when-it-lets-go.md` | what a run holds, and when each way of ending lets go of it: merged or closed pull requests torn down, failed runs released after a set number of days, rows always kept | highest — a decision, 2026-09-16; fills the gap `MODULES_DESIGN.md` left by never naming who calls release |
| `docs/ADR-006-agent-identity-is-per-step.md` | the agent and model belong to a step, so a different agent can review or run a later stage; a run keeps only a default; the deny rule stays fixed; storage grows a JSON field, no migration | highest — a decision, 2026-09-18; it re-reads #115's run-level `Agent` as a default |
| `docs/RUN_STORE_DESIGN.md` | the schema for stored runs: what exists, which things get rows, the three shapes compared, the words, and how the layout grows when the flow changes | high — designed 2026-09-12, built 2026-09-14; the code wins where they disagree |
| `docs/LESSONS_FROM_OTHERS.md` | what Orca, Copilot, Codex, Devin and Claude Code do when an agent does not know what to do, and the mistakes Orca paid for | high — the evidence behind the 2026-09-10 decisions; dated, so re-check before quoting |
| `README.md` | the premise, the layout, how to run it | high |
| `docs/archive/MVP.md`, `MVP_HANDOFF.md`, `MODULES_DESIGN.md` | the completed MVP: its done-test and capabilities, and the bridge and design notes written while building it | low — a finished phase, kept as a record |
| `docs/archive/` | everything else in the folder: the *deferred* graph direction | **very low** — archaeology |

`docs/archive/CURRENT_REALITY.md` presents itself as verified status but is a 2025
snapshot; it was already stale before the pivot and is now two directions out of date.
`docs/archive/README.md` explains what the whole folder is and why it is kept.

Issue **#22** ("Spike 0 — what should the backend API be") is the positioning spike for
the *old* graph direction. Read it as the record of how the pivot was reached, not as a
plan to execute.

**A naming trap that spans the whole repo.** Until 2026-08-01 this project was called
plain `KnowledgeNetwork`, and that name now belongs to a *different* sibling. So a bare
`KnowledgeNetwork` inside this repo — throughout `docs/archive/`, and as the
`KnowledgeNetwork.*` namespace root across `src/`, plus `KnowledgeNetwork.sln` — always means
**this** repo under its old name, never the sibling.

## Commands

```powershell
# The whole tool, one file. Checks the machine, starts both halves, opens the board.
# Deliberately interim: a desktop shell replaces it. Built for #58; part one is
# complete and its record is archived at docs/archive/MVP.md.
.\start.cmd

# Backend
dotnet build src/KnowledgeNetwork.sln
dotnet run --project src/backend/KnowledgeNetwork.Api   # http://localhost:5000
dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests   # ~2s, orchestration only
KN_RUN_AGENT_TESTS=1 dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests  # + a real agent run

# Frontend
cd src/frontend
npm install
npm run dev            # Vite
npm run build          # tsc -b && vite build
npm run lint
```

## Session start

1. Read `docs/VISION.md` first: it holds the premise, which is the frame now that the MVP
   is complete, and what remains undecided. The MVP's own record is archived at
   `docs/archive/MVP.md`.
2. Read the GitHub project board and open issues for current work — the cards are there.
3. Before trusting anything in `docs/`, assume it is stale; several documents describe the
   MVP phase or a direction that is no longer being built.
