# KnowledgeNetwork-Code Orientation

> ## ⏸️ Dormant since 2026-08-01 — check before starting
>
> Work here was set down while the thesis is in progress. That is a scheduling call,
> not abandonment and not a judgement on the design.
>
> **Do not assume that still holds.** Before starting anything here, check whether the
> thesis work in `KnowledgeNetworkThesisDemo` has finished, and confirm with the user
> that this repo is meant to be live again. If the answer is yes, say so and delete
> this banner as part of the first change. If you cannot tell, ask — a wrong guess in
> either direction is cheap to correct and expensive to leave unspoken.
>
> **State when it went quiet** — `main` at `b559565`, which finally carries the whole `docs/`
> tree (it had lived only on an unmerged branch, which is why `main` used to read as a
> project that no longer existed). Build is clean: 0 errors, 88 warnings. **58 tests
> fail, and they are pre-existing** — measured on `origin/main` before the merge
> (58 failed / 76 passed), on the branch tip (58 / 81) and after the merge (58 / 81).
> They cluster in `Unit/Analyzers/Blocks` (CFG) and `Unit/Analyzers/Files/Utilities`.
> A red suite here is the inherited condition, not something a new change broke.
>
> **Where to pick up** — issue #22 and its comments, then "Genuinely open" at the
> bottom of this file. The first real decision is stable cross-version node identity.

This repository is the **coding domain**: a graph derived from source code, aimed at
one question a human asks about an agent's change —

> **What did this change, and what does it touch?**

Its subject is C# code, its raw material is Roslyn, and its core move is extract →
align → radiate (blast radius). Issue #22 holds the design intent in full; read it and
its comments before anything else.

## An independent domain

Two sibling repos share the `KnowledgeNetwork` name: plain **`KnowledgeNetwork`** (a
subject-agnostic knowledge graph fed by many sources — design, roadmap, context,
concepts, research) and `KnowledgeNetworkThesisDemo` (the teaching demo). This repo
carries the `-Code` qualifier because it is the narrow case: a graph of one kind of
source. **They are independent domains with different purposes.** Nothing is
shared — no package, no build order, no repo feeding another. A portal connecting
these functions is a someday idea; do not design toward it.

So: do not import a contract from a sibling, and do not defer a decision here because
a sibling might settle it. This repo owns its own model end to end, including its own
rendering.

Why the split is real rather than administrative — the two graphs are different kinds
of thing:

| Here (code) | Sibling (`KnowledgeNetwork`) |
| --- | --- |
| **derived** — a pure function of source, thrown away and recomputed | **authored** — human judgment is the content, never regenerated |
| needs stable identity across versions, and diff | needs provenance and trust tiers (`made_by`, `sign_off`) |
| large, versioned, machine-produced | small, accumulating, curated |

Holding both in one repo means arguing every model decision twice.

## What is actually here

Inspected 2026-07-29 by reading files; **not** built or run in that pass, so treat the
commands below as documented rather than verified.

- **Backend** — .NET 9 (`global.json` pins SDK 9.0.304), clean-architecture layering
  under `src/backend/`: `Core`, `Infrastructure`, `Domains.Code`, `Api`. Tests under
  `src/tests/`, solution at `src/KnowledgeNetwork.sln`.
- **The real asset is the Roslyn analyzers** in `KnowledgeNetwork.Domains.Code` —
  control-flow graphs, class relationships, file dependencies. This is the part worth
  keeping and the part other plans lean on.
- **`KnowledgeNetwork.Infrastructure` is an empty shell** — it contains only the
  template `Class1.cs`. There is no EF Core anywhere in the solution. Docs that
  describe it as "data access, caching, external services" are describing a project
  file, not code.
- **Frontend** — `src/frontend/`, React 19 + Vite + Tailwind 4 + Redux Toolkit +
  react-router. What it does today is a file tree, a code viewer, and a filesystem
  watcher (`chokidar`). There is an Electron shell (`src/frontend/src/electron/`, via
  `electron-vite` / `electron-builder`).
- **There is no graph visualization yet.** `@antv/g6` is in `package.json` and is
  imported by nothing. For a product whose job is visualization, that gap is the
  headline.

## What is not here

Removed from this file on 2026-07-29 because none of it existed: Tauri (`npm run tauri
dev` and friends), React Flow, .NET 8, an `AGENT-DEV-SERVER-RULES.md`, the process
scripts `process-manager.ps1` / `run-api.bat` / `api-check.bat` / `.current-pid`, and
`dotnet ef` migration commands. If you find a doc still referencing any of them, the
doc is stale, not a spec.

## Commands

```powershell
# Backend
dotnet build src/KnowledgeNetwork.sln
dotnet run --project src/backend/KnowledgeNetwork.Api   # http://localhost:5000
dotnet test src/KnowledgeNetwork.sln

# Frontend
cd src/frontend
npm install
npm run dev            # Vite
npm run build          # tsc -b && vite build
npm run lint
npm run electron:dev   # desktop shell
```

The API's documented health endpoint is `GET /api/CodeAnalysis/health`. Check it before
starting a second instance rather than starting one blind.

## Where the knowledge lives

There is **no single source of truth**, deliberately. Context is assembled from
whichever sources actually hold it:

| Source | Holds | Trust |
| --- | --- | --- |
| GitHub issues on this repo | current positioning and in-flight work | highest — #22 is the positioning spike and its comments carry the conclusions |
| the code and its comments | what the analyzers actually do | high |
| `docs/` | 2025-era design and status material | **low** — largely a snapshot of an earlier direction; read as archaeology |
| `csharp-api-learning-plan.md` | the original learning plan | historical |

`docs/CURRENT_REALITY.md` is the most misleading file in the repo: it presents itself
as verified current status but is a 2025 snapshot that predates the repositioning, and
some of its claims (Infrastructure, in particular) do not hold. It carries a stale
banner for that reason.

## Session start

1. Read the open GitHub issues covering the area, starting with #22 and its comments.
2. Read the files the task names plus their neighbours.
3. Before trusting anything in `docs/`, check it against the code.

## Settled, 2026-07-31

Recorded because each of these was an open question that cost real thinking, and
reopening them by accident is the expensive failure mode:

- **This is a distinct domain**, scoped to code. Not an organ inside a
  document-shaped system.
- **Visualization grows here.** The sibling's console views stay in the sibling. This
  repo builds its own rendering for a code graph, which asks different questions than
  a document graph.
- **There is no shared contract.** `types.ts` in the sibling is that repo's internal
  model, not a package this one consumes.
- **The five category epics (#5–#9) stay on the sibling repo.** None of them describe
  work here.

## Genuinely open

These are the questions waiting at the other end of the park. They are unanswered, not
undecided-by-neglect — each one was reached and left deliberately.

- **The resume point**: stable cross-version node identity — symbol FQN via Roslyn
  (`GetDocumentationCommentId`), never file+line. Everything else in the design depends
  on it, so it is the first thing to settle, not the first thing to code around.
- **References: approximated, or from a real build?** `CreateCompilation` currently
  takes one syntax tree and three references. Approximating is tempting and probably
  wrong.
- **Member-level nodes from day one, or is type-level enough** for a first useful
  picture?

## One constraint that must survive any redesign

**Generated files are compilation *inputs*, never graph *nodes*.** This is what killed
`codebase-memory-mcp` — it promoted `GlobalUsings.g.cs` and friends to nodes and every
downstream edge was junk. The trap is live in this tree: `KnowledgeNetwork.Core/obj/**`
already contains `.GlobalUsings.g.cs` and `.AssemblyInfo.cs` inside the source tree.
