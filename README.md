# KnowledgeNetwork-Code

Derives a graph from C# source and answers one question about an agent's change:
**what did this change, and what does it touch?**

Roslyn extracts a cross-file structural graph of each version of a codebase; the two
are aligned by stable symbol identity, diffed, and the changed set is radiated outward
along reverse edges to give a blast radius. See issue #22 for the design in full.

Self-contained: this repo owns its model, its analysis, and its rendering. Sibling
repos share a name prefix and nothing else.

## Architecture

- **Backend** — .NET 9, layered as Core / Infrastructure / Domains.Code / Api.
- **Analysis** — direct Roslyn integration: control-flow graphs, class relationships,
  file dependencies. Edge-centric model (`KnowledgeNode` / `KnowledgeEdge`).
- **Frontend** — React 19 + TypeScript + Vite + Tailwind CSS, with an Electron shell.
- **Scope** — code only. Documents, issues, and session artifacts are a different
  domain in a different repo, sharing no code with this one.

## Status

Honest state as of 2026-07-29, from reading the tree:

- ✅ Backend solution builds as a clean-architecture skeleton on .NET 9.
- ✅ Roslyn analyzers are real and are the substantive asset — CFG extraction, class
  relationships, file dependencies, with an HTTP surface over them.
- 🚧 `KnowledgeNetwork.Infrastructure` is a template project containing only
  `Class1.cs`. No persistence, no EF Core.
- 🚧 Frontend is a file tree, code viewer, and filesystem watcher. `@antv/g6` is
  installed but imported nowhere — **there is no graph rendering yet**, which is the
  main gap for a product defined by visualization.
- ⏸️ **Dormant since 2026-08-01** while the thesis is in progress — a scheduling
  decision, not abandonment. Check whether that still holds before starting: see the
  banner atop `CLAUDE.md`, which also records the state it went quiet in (notably, the
  58 failing tests on `main` are pre-existing). #22's second comment has the reasoning
  and the resume point.

`docs/` is mostly 2025-era material from an earlier direction. Read it as archaeology
and check it against the code.

## Prerequisites

- .NET 9 SDK (`global.json` pins 9.0.304, roll-forward latestMinor)
- Node.js 18+

## Quick start

### Backend

```bash
dotnet build src/KnowledgeNetwork.sln
dotnet run --project src/backend/KnowledgeNetwork.Api
```

Listens on `http://localhost:5000` (plus `https://localhost:7030`). Health check:
`GET /api/CodeAnalysis/health`. Swagger at `/swagger`.

### Frontend

```bash
cd src/frontend
npm install
npm run dev
```

Vite's default `http://localhost:5173` — no port override is configured.

For the desktop shell: `npm run electron:dev`.

### Tests

```bash
dotnet test src/KnowledgeNetwork.sln
```

## Project structure

```
KnowledgeNetwork/
├── src/
│   ├── KnowledgeNetwork.sln
│   ├── backend/
│   │   ├── KnowledgeNetwork.Core/            # domain abstractions
│   │   ├── KnowledgeNetwork.Infrastructure/  # placeholder — empty today
│   │   ├── KnowledgeNetwork.Domains.Code/    # Roslyn analysis
│   │   └── KnowledgeNetwork.Api/             # ASP.NET Core API
│   ├── frontend/                             # React + Vite + Electron shell
│   ├── tests/                                # xUnit test projects
│   ├── tools/KnowledgeNetwork.AnalysisTester/
│   └── test-samples/csharp/                  # sample input for the analyzers
├── docs/                                     # historical; verify before trusting
├── global.json
└── CLAUDE.md                                 # orientation for agents — read this first
```

## Adding a language

The backend is shaped for more than C#:

1. Implement `ILanguageAnalyzer<TResult>`.
2. Add a language-specific analysis result.
3. Register it in the orchestration layer.

Visualization is deliberately not part of that list — it consumes the emitted graph and
does not need to know which language produced it.

## License

See [LICENSE](LICENSE).
