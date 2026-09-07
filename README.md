# KnowledgeNetwork-Code

A tool for running coding agents against a GitHub-backed kanban board, and watching
them work.

It reads cards from a GitHub project, sends a coding agent to do one card inside an
isolated copy of a repository, streams that agent's progress live to a browser, and
opens a pull request when the work lands.

## The premise

Three parts, and the tool is the loop they make:

1. **Something visual to orchestrate from** — you dispatch and steer agent work by
   looking at a picture of it. Today that picture is a kanban board.
2. **Something gated to verify with** — an agent's output is not trusted on arrival;
   it passes checks before it counts. The only working version of that today lives in
   the sibling `KnowledgeNetwork` repository.
3. **Something analytical to see the change with** — a code analyser turns what the
   agent changed into a picture of what it touched.

**Work goes out as a picture and comes back as a picture.** The loop closes when the
third part feeds the first.

Only the first part is being built right now. `docs/VISION.md` says what each part
means, what exists, and what is still undecided; `docs/MVP.md` says where the first
part has got to.

## The one idea worth knowing

**GitHub owns the work; this tool owns the running of it.**

The board here is a view of a GitHub project, not a second board kept in step with
one. Every card is an issue, pull request or draft item that already exists on
GitHub. There is no local task table, so there is nothing to reconcile, nothing to
drift, and the state stays correct when this tool is not running.

What is stored locally is *execution* history — which agent ran, when, against
which card, and what came out. That is a different thing from task state, and it is
the only thing here GitHub does not already hold.

Two rules follow from that split, and both are load-bearing:

- **The agent edits files and nothing else.** Committing, branching, pushing and
  opening pull requests are deterministic code we wrote, never decisions the agent
  makes.
- **No workflow engine.** Issue → branch → pull request → review → merge is already
  a durable state machine, and GitHub runs it. A second one buys complexity, not
  safety.

## Where it stands

One of the MVP's four capabilities works today: the board reads from a real GitHub
project and renders. Running an agent, watching it, and landing its result are not
built yet.

`docs/MVP.md` defines what "finished" means and tracks which pieces are done.

## What else is in the tree

Roughly ten thousand lines of Roslyn analysers — control-flow graphs, class
relationships, file dependencies — from what this repository used to be, before it
pivoted on 2026-09-06.

They are **parked, not abandoned, and not judged wrong.** They still build. They are
also the third part of the premise above: their job is to turn an agent's code changes
into a picture of what those changes reach.

Parked is still the right state for them. The reasoning: coding is now agent-driven,
so the analysis should be reached through questions an agent or a reviewer actually
asks — "what calls this", "what would this change touch" — rather than a pre-built
graph handed over in advance. Let the useful shape emerge from the asking.

Everything in `docs/archive/` describes that older direction. Read it as
archaeology, not as a plan.

## Prerequisites

- .NET 9 SDK — `global.json` pins 9.0.304 with `latestMinor` roll-forward
- Node.js 18 or newer
- The GitHub CLI, logged in, with `project` and `repo` scopes. Project boards are
  GraphQL-only, and this drives `gh` rather than holding its own credentials.
- The Claude Code CLI, for the agent work that is not built yet

## Running it

Point it at a project board in `src/backend/KnowledgeNetwork.Api/appsettings.json`:

```json
"Board": { "Owner": "your-github-login", "ProjectNumber": 2 }
```

Then, in two terminals:

```bash
dotnet run --project src/backend/KnowledgeNetwork.Api   # http://localhost:5000
```

```bash
cd src/frontend && npm install && npm run dev           # http://localhost:5173
```

The page calls `/api/board`, proxied to the backend in development. Swagger is at
`/swagger`.

## Tests

**There are none.** The analyser test suite was deleted on 2026-09-06 along with the rest
of the parked direction. It tested code nobody is changing, and 58 of its tests had been
failing since before the pivot, so a red run carried no information about anything anyone
was doing. Tests return with the orchestration code, written against behaviour that
exists.

## Layout

```
src/
  backend/
    KnowledgeNetwork.Orchestration/  # the tool: GitHub board, agents, runs
    KnowledgeNetwork.Api/            # HTTP surface, thin
    KnowledgeNetwork.Domains.Code/   # parked: Roslyn analysers
    KnowledgeNetwork.Core/           # parked: the graph model they emit
  frontend/                          # React + Vite; the board
  tools/                             # parked: an analyser test harness
docs/
  VISION.md                          # the three parts, and what is undecided
  MVP.md                             # what finished means
  MODULES_DESIGN.md                  # the pieces the MVP still needs
  ADR-001-step-commits.md            # how run steps hand off work: git commits
  archive/                           # the previous direction
CLAUDE.md                            # orientation for agents — read first
```

## A naming trap

Two sibling repositories share the `KnowledgeNetwork` name and are **independent
domains** — no shared package, no build order, neither feeding the other.

Until 2026-08-01 this project was called plain `KnowledgeNetwork`, and that name now
belongs to a different sibling. So a bare `KnowledgeNetwork` *inside this
repository* — in `docs/archive/`, and as the namespace root across `src/` — always
means this repository under its old name, never the sibling.

## License

See [LICENSE](LICENSE).
