# KnowledgeNetwork-Code

A tool for running coding agents against a GitHub-backed kanban board, and watching them work.
It runs one card in an isolated copy of a repository, streams the agent live, and opens a pull
request. The board is a view of GitHub, never a second board.

## What it is for

Three parts, in full in `docs/VISION.md`: a picture to orchestrate from (a kanban board today), a
gate to verify with, and a picture of what a change reached (the parked analyzers). The first is
built; the second is in progress, built here as each run's checks, reviews and pauses (ADR-008,
ADR-013, ADR-014). Two agents run today — Claude Code, the default, and opencode — and the agent and
model belong to a step.

Each person runs it on their own machine. It owns no accounts, no server and no shared store:
identity and shared state are the forge's, and each agent and each forge is reached through a
thin connector (ADR-012). It stays small, and breadth is only built as a connector.

## Rules

- The agent edits files and nothing else. Git and GitHub are deterministic code.
- An agent's decision arrives as a button it presses, never as a word in its reply, and a run
  neither inherits the person's own setup nor leaves anything in it (ADR-010). Built for a
  Review's verdict, a Check's answer, each finding and a Fix's answers; the stuck question is
  still a `FLAG:` line in the reply, and what opencode still loads is in ADR-010's "Still open".
- A run's steps are a linear list a person authors, from fixed kinds, and no step has a condition;
  a Check and a Review of the change come only together, as one sealed review block (ADR-013 §1).
  Once a run starts, only the tool changes its list (ADR-004, addendum of 2026-09-27).
  A loop lives only inside a stage, and the tool runs it (ADR-008); which loops there are, what
  ends them and who reviews are ADR-013, and the conflict judge that watches each run is ADR-014.
  Each step is pushed as it finishes (a review round's two reviewers once both have), a step
  holding a locked file included, and a run is retried in place.
- The Roslyn analyzers in `code-analysis/` (outside `src/` and the solution) stay parked; do not delete them.
  Generated files are compilation inputs, never graph nodes.
- Do not reinstate deleted work, and do not start an unbuilt part, without saying so.
- Which document wins: an ADR over a card, and a card decides only what the ADRs leave open. The
  specs (`STEP_MOVES_SPEC.md`, `RUN_STORE_DESIGN.md`) describe the code and lose to it. Anything
  else in `docs/` may be stale, and `docs/archive/` decides nothing.
- The files in `.kncode/locked-files` are locked: an agent in a run changes one only where its
  card names the file, by its path or its name, and asks for that change, and in an ADR only by a
  dated mark or addendum (ADR-010, addendum of 2026-10-22). Otherwise it names the change it would
  make instead: a Review or a Fix raises `FLAG: adr`, a Check says so in its reply, and any other
  step writes it under its Assumptions. A step that changes one, asked or not, is held: it is
  pushed like any other, the run does not stop after it, and each held file is asked in the run's
  next pause; the run does not publish until the person answers, and only their Allow keeps a file
  (ADR-010, addendum of 2026-10-13 on locked files; ADR-014, addendum of 2026-10-14). Files listed
  as named by the card may change only when the card names them.
- A pause carries every concern that falls there, the held files included, and the person answers
  once; the run asks again about whatever the answer left open, until each is answered or the
  person continues without resolution (ADR-014, addendum of 2026-10-14). The tool checks held
  files itself; in a run with a judge, the judge reads each answer of Continue with feedback to a
  pause with questions and says which it left open; with no judge, every question is answered
  (#444).
- A run's reviews reach its pull request as one comment, posted once Land has published: a table
  of the findings ledger with links to each review's words, and a short paragraph from the conflict
  judge (ADR-013, addendum of 2026-10-14 on posting reviews). Once it is posted, the description
  links it instead of quoting the reviews (#748).
- An ADR is never rewritten. A change to one is a dated mark beside the passage (Narrowed,
  Superseded, Amended, Reversed or Changed, with the date and the card or ADR) or a dated addendum
  at the end, and the old text stays; a rename is recorded the same way. A document too marked to
  read is remade: a new one holds the current rule, and the old one is marked superseded and
  retired to `docs/archive/` (`docs/README.md`). A card that disagrees with an ADR is corrected,
  or the ADR is changed first this way, by a person.

## Review rules

The pull request review rules in `AGENTS.md` are a method a person invokes by hand, on a pull
request they choose; an agent a person runs follows them when asked to. Claude Code does not read
that file by itself, so it is loaded here:

@AGENTS.md

## Where to look

- `CONTRIBUTING.md` — how code is written; follow it in every change.
- `docs/README.md` — what each document is, which one wins, and an index of the ADRs.
- `.kncode/locked-files` — the files a run does not keep a change to without the person's Allow.
- `docs/VISION.md` — the premise and what is undecided.
- `docs/ADR-*.md` — the decisions, one file each.
- `docs/IMPLEMENTATION_ORDER.md` — what each milestone is for, and why they come in this order.
- `docs/RUN_STORE_DESIGN.md` — how runs are stored.
- `docs/STEP_MOVES_SPEC.md` — a step's states and events, the moves allowed, and every way a step
  ends.
- `docs/PROJECT_HISTORY.md` — the pivot, the deletions, superseded rules.
- `docs/LESSONS_FROM_OTHERS.md`, `docs/REVIEW_EXPANSION_RESEARCH.md` — dated reference material.
- `docs/archive/` — retired documents, each dated: history, which decides nothing.

Inside this repo a bare `KnowledgeNetwork` means this repo under its old name, not the sibling.

## Commands

```powershell
.\start.cmd                     # the whole tool: checks the machine, starts both halves, opens the board

dotnet build src/KnowledgeNetworkCode.sln
dotnet run --project src/backend/KnowledgeNetworkCode.Api   # http://localhost:5000
dotnet test src/tests/KnowledgeNetworkCode.Orchestration.UnitTests          # unit tests, about a second
dotnet test src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests   # real git, SQLite, programs, runs
KN_RUN_AGENT_TESTS=1 dotnet test src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests   # + a real agent
# A change is checked by both: the unit tests first, then the integration tests on their own.
# No integration test times a run: each waits on its writes and work. A wait for a run to reach a
# state gives up after two minutes. One hang limit, 10 minutes a test (hang-limit.runsettings), is
# the outer net for everything else, including a run's own work in AtRest or Discarded that never
# comes to rest: it stops and names a test that never comes back.

cd src/frontend; npm ci; npm run dev        # Vite; also build (tsc -b && vite build) and lint

cd src/frontend; npm test                   # unit tests (Vitest), src/**/*.test.ts

cd src/frontend; npm run test:browser       # browser tests, Chromium + Firefox; no backend needed
```

## Session start

1. Read `docs/VISION.md` for the frame.
2. Read the board and open issues for current work.
3. Assume everything in `docs/` is stale until checked.
