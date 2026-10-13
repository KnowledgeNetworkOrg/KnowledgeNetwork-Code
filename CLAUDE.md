# KnowledgeNetwork-Code

A tool for running coding agents against a GitHub-backed kanban board, and watching them work.
It runs one card in an isolated copy of a repository, streams the agent live, and opens a pull
request. The board is a view of GitHub, never a second board.

## What it is for

Three parts, in full in `docs/VISION.md`: a picture to orchestrate from (a kanban board today),
a gate to verify with, and a picture of what a change reached (the parked analyzers). Only the
first is built. Two agents run today — Claude Code, the default, and opencode — and the agent and
model belong to a step.

Each person runs it on their own machine. It owns no accounts, no server and no shared store:
identity and shared state are the forge's, and each agent and each forge is reached through a
thin connector (ADR-012). It stays small, and breadth is only built as a connector.

## Rules

- The agent edits files and nothing else. Git and GitHub are deterministic code.
- An agent's decision arrives as a button it presses, never as a word in its reply, and a run
  neither inherits the person's own setup nor leaves anything in it (ADR-010).
- A run's steps are a linear list a person authors, from fixed kinds, and no step has a condition;
  a Check and a Review of the change come only together, as one sealed review block (ADR-013 §1).
  Once a run starts, only the tool changes its list (ADR-004, addendum of 2026-09-27).
  A loop lives only inside a stage, and the tool runs it (ADR-008); which loops there are, what
  ends them and who reviews are ADR-013, and the conflict judge that
  watches each run is ADR-014. Each step is pushed as it finishes (once built, a review round's two
  reviewers once both have) and a run is retried in place.
- The Roslyn analyzers in `KnowledgeNetwork.Domains.Code` stay parked; do not delete them.
  Generated files are compilation inputs, never graph nodes.
- Do not reinstate deleted work, and do not start an unbuilt part, without saying so.
- When a card and an ADR disagree, the ADR wins. A card decides only what the ADRs leave open.
  The person writing or reviewing the card corrects it, or changes the ADR first by an addendum.
  An agent in a run never edits an ADR to settle one: a Review or a Fix raises `FLAG: adr`, a
  Check says so in its reply, and any other step names it under its Assumptions.

## Where to look

- `CONTRIBUTING.md` — how code is written; follow it in every change.
- `docs/VISION.md` — the premise and what is undecided.
- `docs/ADR-*.md` — the decisions, one file each.
- `docs/IMPLEMENTATION_ORDER.md` — what each milestone is for, and why they come in this order.
- `docs/RUN_STORE_DESIGN.md` — how runs are stored.
- `docs/STEP_MOVES_SPEC.md` — a step's states and events, the moves allowed, and every way a step
  ends.
- `docs/PROJECT_HISTORY.md` — the pivot, the deletions, superseded rules.
- `docs/LESSONS_FROM_OTHERS.md`, `docs/REVIEW_EXPANSION_RESEARCH.md` — dated reference material.
- `docs/archive/` — finished or abandoned material; do not trust it.

Inside this repo a bare `KnowledgeNetwork` means this repo under its old name, not the sibling.

## Commands

```powershell
.\start.cmd                     # the whole tool: checks the machine, starts both halves, opens the board

dotnet build src/KnowledgeNetwork.sln
dotnet run --project src/backend/KnowledgeNetwork.Api   # http://localhost:5000
dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests
KN_RUN_AGENT_TESTS=1 dotnet test src/tests/KnowledgeNetwork.Orchestration.Tests   # + a real agent

cd src/frontend; npm ci; npm run dev        # Vite; also build (tsc -b && vite build) and lint

cd src/frontend; npm test                   # unit tests (Vitest), src/**/*.test.ts

cd src/frontend; npm run test:browser       # browser tests, Chromium + Firefox; no backend needed
```

## Session start

1. Read `docs/VISION.md` for the frame.
2. Read the board and open issues for current work.
3. Assume everything in `docs/` is stale until checked.
