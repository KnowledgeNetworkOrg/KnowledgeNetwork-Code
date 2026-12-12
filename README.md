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
   it passes checks before it counts. It is in progress here, as each run's checks, reviews
   and pauses; the sibling `KnowledgeNetwork` repository's pipeline is reference.
3. **Something analytical to see the change with** — a code analyser turns what the
   agent changed into a picture of what it touched.

**Work goes out as a picture and comes back as a picture.** The loop closes when the
third part feeds the first.

The first part, the MVP, is built and finished; its record is archived at `docs/archive/MVP.md`. The
second is in progress; the third is parked. `docs/VISION.md` says what each part means, what exists,
and what is still undecided.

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
  safety. *(Narrowed 2026-10-04 in `docs/VISION.md`: the tool may have one engine of
  its own, which decides what happens next inside a run by rules in its code. A person
  never programs it, and GitHub still owns the work.)*

## Where it stands

The first part — the MVP — works end to end today. The board reads from a real GitHub
project and renders it. Pressing **Run** on a card makes an isolated copy of the
repository and sends a coding agent through three steps inside it — plan the card,
make the changes, run the repository's own checks — with the tool writing a commit
after each one, and the agent's own words streaming to the browser as it works. A run
that changed something then ends with its branch pushed and a pull request open against
it, linked to the card; and the card itself moves as the run goes, to whichever columns
you chose on the settings page.

The MVP's record — what "finished" meant and which pieces met it — is archived at
`docs/archive/MVP.md`. Current work is tracked on the board this tool itself reads.

## What else is in the tree

Roughly ten thousand lines of Roslyn analysers — control-flow graphs, class
relationships, file dependencies — from what this repository used to be, before it
pivoted on 2026-09-06.

They are **parked, not abandoned, and not judged wrong.** They live in `code-analysis/` at the
top of the repository, outside `src/` and outside the solution the tool builds from; they
still build on their own (`dotnet build code-analysis/KnowledgeNetwork.AnalysisTester`). They are
also the third part of the premise above: their job is to turn an agent's code changes
into a picture of what those changes reach.

Parked is still the right state for them. The reasoning: coding is now agent-driven,
so the analysis should be reached through questions an agent or a reviewer actually
asks — "what calls this", "what would this change touch" — rather than a pre-built
graph handed over in advance. Let the useful shape emerge from the asking.

Everything in `docs/archive/` describes that older direction. Read it as
archaeology, not as a plan.

## Prerequisites

- .NET 10 SDK — `global.json` pins 10.0.100 with `latestMinor` roll-forward
- Node.js 20 or newer — the browser-side dev server asks for 20.19 or 22.12 upwards
- The GitHub CLI, logged in, with `project` and `repo` scopes. Project boards are
  GraphQL-only, and this drives `gh` rather than holding its own credentials.
- The Claude Code CLI — the default agent the tool runs

The first two are checked before anything is built, so a machine without them is told
what is missing in a sentence rather than shown a compiler error. The check runs as
part of `start.cmd`, and on its own:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File check-toolchain.ps1
```

It reports and stops — it installs nothing and changes nothing, because these are large
programs and where they go is your decision rather than a start script's. The GitHub CLI
and the agent are reported by the engine instead, once it is able to run.

## Running it

Settings come in three layers. **The team's** are one set per project, committed in that
project's repository: the board and its column mapping live in `.kncode/settings.json` on
GitHub, read at a branch each computer picks on the Settings page (the repository's default
branch unless another is picked), so two people with the same board share one mapping. A team
changes them by pull request; the tool never writes that file. **This computer's** are in
`~/.kncode/computer.json`: its name, the checkouts it serves, the branch picked for each, and
how many runs it takes at once. **The person's** are in two places: `~/.kncode/settings.json`
holds the silence lengths and the time limits, and the person's own run profiles
(`RunProfiles`), one of them marked as the default (`DefaultRunProfile`); each project's
`.kncode/settings.local.json` in its checkout holds the active profile (`ActiveProfile`). The
project's personal file is never committed.

The Settings page writes this computer's file, the person's `~/.kncode/settings.json`, and, for
the active profile, each project's `.kncode/settings.local.json`; it takes effect without a
restart. `UserFolder` names another folder in place of `~/.kncode/`, from the command line, the
environment or `appsettings.json`.

**Profiles** are how a run goes: the writer, the two reviewers and the judge's agent, model and
effort, the review level and the three loop limits. A project's repository commits them in
`.kncode/profiles/<name>/profile.json`, and names its team's default with `DefaultProfile` in its
shared file. A team changes its profile by pull request; the tool never writes it. A person
keeps run profiles of their own, each with a name they choose, on this computer, and marks one as
their default. A run uses the first profile of these that exists: the one its start names, the
project's active profile, the person's default, the team's default, then the profile the tool
ships; where a person's own profile and the team's share a name, the person's is used. A run
takes each value from the Run choices for that run, else from that profile, else from the profile
the tool ships. The tool reads a team's profile from GitHub at the branch a computer picks, so a
merged change counts on every computer with no pull. The profile a run took, and where each
value came from, are stored on the run and named in its pull request. The Settings page shows each
project's active profile, the profiles GitHub offers and how a run there goes, and switches the
active profile there and in the header.

**Those files do not travel with the repository, and neither do the isolated working
copies runs are given.** On a new machine you need the prerequisites above, a
logged-in GitHub CLI, a checkout of each project, and one visit to the Settings page.
Nothing else is carried outside the tree.

**Everything else the tool keeps on this machine is in one data folder**,
`%LOCALAPPDATA%\KnowledgeNetwork-Code`: the runs database, the logs,
the runs' working copies and the clones they are cut from, opencode's configuration
home, `shared-file-copies.json`, the last copy read from GitHub of each project's
shared file, `mcp-callers.json`, the fingerprints of the secrets outside AI
applications call the MCP server with, and `chats`, one text file for each chat the
tool has held, in a folder per place; they are yours to read, move or delete, and the
tool never deletes one. One copy of the tool runs per data folder; a second start on
the same folder is refused. To keep the tool's data somewhere else, or a separate
tool for a test, give it another, empty folder with `--DataFolder <path>` or the
`DataFolder` environment variable.
A folder that already holds runs cannot be copied or moved: each run names its working
copy by full path, so such a start is refused. Start it where it was, or start empty by
moving `runs.db`, its `runs.db-wal` and `runs.db-shm` side files and `workspaces\runs`
aside together: a start deletes every working copy no run names. `start.cmd`
follows only the plain `DataFolder` environment variable when it tidies the logs. The old
`RunsDatabase`, `SettingsFile`, `Workspaces:Root` and `Opencode:HomeFolder` settings are
refused at start (#538).

The first start after this change moves the old
`%LOCALAPPDATA%\KnowledgeNetwork-Code\settings.json` into the computer and user files once,
and shows its boards on the Settings page for you to commit into their projects. The old
file is left untouched.

The shipped defaults name this team's own board, and are used only when no listed project
gives one. A different team, or a person working on their own, points the tool at their
board by committing `.kncode/settings.json` in the project's repository, on the branch picked
in Settings (the default branch unless another is picked)
(`docs/ADR-012-connectors-not-a-host.md`).

Then **double-click `start.cmd`** in the root of the repository.

It checks that this machine has what it needs before it builds anything — the .NET SDK
and Node come first, so a missing one is named rather than left to surface as a compiler
error. Then it installs the browser-side dependencies if they have never been installed,
compiles the engine, starts both halves, waits until each genuinely answers, and opens
the board in your browser. It prints what it started
and where. If something is missing it says so in a sentence and stops without starting
anything — a GitHub CLI signed in but lacking permission to read project boards is
called out specifically, because that one otherwise fails much later as an empty board.

**One window, two panes.** Where Windows Terminal is present, the engine gets the left
pane and the page server's output the right. They are real terminal panes, so each
scrolls, selects and searches independently — which is why nothing here draws a split
view of its own. The divider between them is the terminal's, not this tool's, which is why
no setting here changes it: hold Alt+Shift and press Left or Right to move it. The right
pane says so at the top of itself, because the keystroke is the part you cannot guess.
Dragging the divider with the mouse works too, but it is a thin target. On a machine
without Windows Terminal it falls back to a single window with the page server's lines
tagged `page |`.

The right pane does not run the page server itself. The engine owns it, so that Windows
can guarantee the two are torn down together, and only its owner can hear what it says.
So the right pane is this same program in its other role: it holds a connection to the
engine open and prints what arrives. Nothing is stored on the way, which is why the pane
shows this session and no other.

**Both halves' output is also kept**, under the data folder's `logs` —
`engine.log` is a copy of everything the engine's pane showed, and `page-server.log` is
everything the page server said, with the colour instructions taken out so it reads
properly in an editor. They are the tool's own health, not a record of your runs; those
are a separate thing with their own decisions. Nothing displays these files while the tool
is running, so they simply accumulate, each capped with one previous file kept and tidied
before a session starts.

Closing the window stops both halves. That is enforced by the operating system rather
than by good manners: the page server is put in a Windows process group marked to be
torn down with the engine, so a hard kill or a closed window cannot leave it behind
holding its address. A page server you started yourself is detected and left alone —
this start only stops what it started.

**`start.cmd` is deliberately interim.** The settled answer for a desktop shell is
Electron, later; this is the honest stopgap until then, and should not quietly become
the plan. Issue #58 carries the reasoning.

Nothing above replaces running the halves separately, which is unchanged and is still
the right thing when working on one of them:

```bash
dotnet run --project src/backend/KnowledgeNetworkCode.Api   # http://localhost:5000
```

```bash
cd src/frontend && npm ci && npm run dev                # http://localhost:5173
```

The page calls `/api/board`, proxied to the backend in development. Swagger is at
`/swagger`.

## Tests

```bash
dotnet test src/tests/KnowledgeNetworkCode.Orchestration.UnitTests          # about a second
dotnet test src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests   # many minutes
```

The tests over the orchestration code are in two projects. The unit tests check one piece at a
time with stand-ins around it. The integration tests check pieces working together for real:
commits in a throwaway repository, a real SQLite file, a stand-in program started, a run walking
its steps. `CONTRIBUTING.md` says which a new test is. A few integration tests launch a real
agent and are skipped unless asked for, because they spend real allowance:

```bash
KN_RUN_AGENT_TESTS=1 dotnet test src/tests/KnowledgeNetworkCode.Orchestration.IntegrationTests
```

The parked analysers have no tests. Their suite was deleted on 2026-09-06: 58 of its
tests had been failing since before the pivot and all of it covered code nobody is
changing, so a red run carried no information about anything anyone was doing. If the
analysers ever wake, they get tests written against whatever they are asked to do then.

## Layout

```
src/
  backend/
    KnowledgeNetworkCode.Orchestration/  # the tool: GitHub board, agents, runs
    KnowledgeNetworkCode.Api/            # HTTP surface, thin
  frontend/                          # React + Vite; the board
  tests/                             # the orchestration suite
code-analysis/                       # parked, outside the build: the Roslyn analysers
  KnowledgeNetwork.Domains.Code/     #   the analysers
  KnowledgeNetwork.Core/             #   the graph model they emit
  KnowledgeNetwork.AnalysisTester/   #   an analyser test harness
  test-samples/                      #   C# files the harness reads
docs/
  VISION.md                          # the three parts, and what is undecided
  ADR-001-step-commits.md            # how run steps hand off work: git commits
  archive/                           # the previous direction, and the completed MVP
CLAUDE.md                            # orientation for agents — read first
.claude/settings.json                # commands agents may run here without asking
```

## A naming trap

Two sibling repositories share the `KnowledgeNetwork` name and are **independent
domains** — no shared package, no build order, neither feeding the other.

Until 2026-08-01 this project was called plain `KnowledgeNetwork`, and that name now
belongs to a different sibling. So a bare `KnowledgeNetwork` *inside this
repository* — in `docs/archive/`, and as the namespace root across `src/` — always
means this repository under its old name, never the sibling.

## License

Copyright (C) 2025–2026 Shizhong Yu

This program is free software: you can redistribute it and/or modify it under
the terms of the GNU General Public License as published by the Free Software
Foundation, either version 3 of the License, or (at your option) any later
version.

This program is distributed in the hope that it will be useful, but WITHOUT ANY
WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
PARTICULAR PURPOSE. See the GNU General Public License for more details.

You should have received a copy of the GNU General Public License along with
this program. See [LICENSE](LICENSE), or <https://www.gnu.org/licenses/>.
